using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Moves;

/// <summary>
/// Otwiera ruchy jednostki i zapisuje zmienione w modzie. Klip zostaje pod swoją ścieżką z gry albo, gdy zmiana ma dotyczyć jednej jednostki, dostaje
/// kopię razem z całą drogą od postaci. Zmiana zawsze liczy się od oryginału, więc kolejny zapis nie nakłada się na poprzedni.
/// </summary>
/// <param name="shaper">Liczy nowy klip.</param>
public sealed class MoveStudio(IMoveShaper shaper) : IMoveStudio
{
    // Ruchy mają w modzie własny wpis obok modelu tej samej jednostki, więc zapis jednego nie zdejmuje drugiego.
    private const string Entry = "|ruchy";

    private readonly ConditionalWeakTable<ResourceLibrary, ResourceLibrary> _originals = [];
    private readonly ConditionalWeakTable<MoveUnit, ConcurrentDictionary<string, AnimationContent>> _clips = [];
    private readonly ConditionalWeakTable<ResourceLibrary, ConcurrentDictionary<string, MoveUnit>> _donors = [];
    private readonly ConditionalWeakTable<MoveUnit, Composed> _composed = [];

    /// <param name="Data">Plik z klipem.</param>
    /// <param name="Score">Dźwięk i efekt w nowych chwilach.</param>
    private sealed record ChangedClip(ModelAnimation Animation, MoveEdit Edit, ResourceFile Data, AnimationContent Before, AnimationContent After, MoveScore Score)
    {
        /// <summary>Zmienia się też opis animacji, a nie tylko klip.</summary>
        public bool ChangesText => HasOtherSpeed || Score.IsChanged;
        public bool HasOtherSpeed => Math.Abs(After.MovementSpeed - Before.MovementSpeed) > 1e-4f;
        public bool HasOtherClip => !ReferenceEquals(After.Clip, Before.Clip);
    }

    /// <summary>Ostatnio złożony ruch. Suwaki zmieniają go wiele razy, a złożenie zostaje to samo.</summary>
    private sealed record Composed(string Move, MoveMix Mix, MixedMove Result);

    public MoveUnit Open(IResourceLibrary library, ResourceFile file)
    {
        var game = (ResourceLibrary)library;
        var clean = FindOriginal(game);
        if (game.ReadModel(file, game.ReadObject(file)) is not { Skeleton.Bones.Count: > 0 } model)
            throw new InvalidDataException("Ten obiekt nie ma modelu ze szkieletem, więc nie ma w nim ruchu do zmiany.");
        var animations = Find(clean);
        if (animations.Count == 0)
            throw new InvalidDataException(game.HasLinks ? "Ten obiekt nie ma animacji." : "Nie znaleziono jeszcze animacji tego obiektu. Trwa odczyt powiązań między plikami.");
        var known = animations.SelectMany(animation => animation.Name.Split(", ")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(file, model, animations, [.. Find(game).SelectMany(animation => animation.Name.Split(", ")).Where(name => !known.Contains(name)).Distinct()], shaper.Check(model), shaper.FindPoseBones(model));

        IReadOnlyList<ModelAnimation> Find(ResourceLibrary source) => source.GetFile(file.Path) is not { } known ? []
            : ObjectDesign.FindClips(source.FindAnimations(known, source.ReadObject(known)).Where(animation => animation is { IsEffect: false, Effect: null, Field: { Link.File: not null } or { Object.Id: not null } }));
    }

    public MoveUnit OpenDonor(IResourceLibrary library, MoveUnit unit, string path)
    {
        var donor = OpenDonor(FindOriginal((ResourceLibrary)library), path);
        // Zbyt różna budowa wychodzi dopiero przy przenoszeniu, więc jeden ruch przechodzi od razu.
        ReadBorrowed((ResourceLibrary)library, unit, new(path, donor.Animations[0].Key));
        return donor;
    }

    public ShownMove Show(IResourceLibrary library, MoveUnit unit, ModelAnimation animation, MoveEdit edit)
    {
        var (source, content, _) = Create((ResourceLibrary)library, unit, animation, edit);
        return new(source.Content, content) { Base = source.Base };
    }

    /// <summary>Składa ruch, zmienia go i układa na nowo dźwięk i efekt.</summary>
    private (MixedMove Source, AnimationContent Content, MoveScore Score) Create(ResourceLibrary game, MoveUnit unit, ModelAnimation animation, MoveEdit edit)
    {
        if (!_composed.TryGetValue(unit, out var composed) || composed.Move != animation.Key || composed.Mix != edit.Mix)
        {
            composed = new(animation.Key, edit.Mix, shaper.Compose(unit.Model, animation, ReadOriginal(game, unit, animation), edit.Mix, key => Find(key) is var found ? (found.Animation.Name, found.Content) : default));
            _composed.AddOrUpdate(unit, composed);
        }
        var source = composed.Result;
        var score = new MoveScore(FindOriginal(game), source, edit, Find);
        return (source, score.Put(shaper.Shape(unit.Model, animation.Name, source.Content, edit)), score);

        (ModelAnimation Animation, AnimationContent Content) Find(string key)
        {
            if (BorrowedMove.Parse(key) is { } borrowed)
                return ReadBorrowed(game, unit, borrowed);
            var known = unit.Animations.FirstOrDefault(other => other.Key == key) ?? throw new InvalidDataException($"{animation.Name}: jednostka nie ma już ruchu, z którego jest złożony.");
            return (known, ReadOriginal(game, unit, known));
        }
    }

    public MoveCheck Check(IResourceLibrary library, MoveUnit unit, UnitMoveEdits edits)
    {
        var game = (ResourceLibrary)library;
        var root = unit.File.Path + Entry;
        var mods = ModelExchange.FindMods(game).Select(mod => mod.Archive).ToArray();
        var changes = Shape(game, unit, edits);
        var isSaved = mods.Any(mod => mod.GetModelFiles(root).Count > 0);
        var blocked = new List<string>();
        var isOnlyHere = edits.Reach == KitReach.OnlyHere;
        // Własne kopie klipu mogą się różnić, a jeden wspólny plik nie.
        foreach (var same in isOnlyHere ? [] : changes.GroupBy(change => change.Data.Path, StringComparer.OrdinalIgnoreCase).Where(same => same.Select(change => change.Edit).Distinct().Count() > 1))
            blocked.Add($"{string.Join(" i ", same.Select(change => change.Animation.Name))}: w grze to ten sam klip, więc nie mogą mieć różnych zmian.");
        if (isOnlyHere && changes.SelectMany(change => new[] { unit.File.Path, change.Animation.Set?.Path, FindText(change) }).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(IsTaken) is { } taken)
            blocked.Add($"Plik {taken[(taken.LastIndexOf('/') + 1)..]} zmienił już w modzie projektant modeli albo import z pliku .glb. Osobna kopia ruchów zgubiłaby tamte zmiany, więc wybierz zapis dla wszystkich.");
        foreach (var change in changes.Where(change => !isOnlyHere && change.ChangesText))
            if (FindText(change) is { } text && IsTaken(text))
                blocked.Add($"{change.Animation.Name}: ten sam opis animacji zmienił już w modzie projektant modeli albo import z pliku .glb. Tempo i dźwięk tego ruchu ustaw tam, a tu zostaw je bez zmian.");
        if (blocked.Count > 0)
            return new(FindSharers(game, unit, changes), [], blocked, false, isSaved);
        var files = CreateFiles(game, unit, changes, edits.Reach);
        return new(FindSharers(game, unit, changes), [.. changes.Where(change => !isOnlyHere && IsTaken(change.Data.Path)).Select(change => change.Animation.Name)], blocked,
            files.Count > 0 && files.All(file => ModelExchange.IsSame(game, file.Key, file.Value)), isSaved);

        bool IsTaken(string path) => mods.Any(mod => mod.FindOwners(path).Any(owner => owner != root));
    }

    public IReadOnlyList<string> Save(IResourceLibrary library, MoveUnit unit, UnitMoveEdits edits, string modPath)
    {
        var game = (ResourceLibrary)library;
        var check = Check(game, unit, edits);
        if (check.Blocked.Count > 0)
            throw new InvalidDataException(string.Join(' ', check.Blocked));
        if (edits.Reach == KitReach.Ask && check.Sharers.Count > 0)
            throw new InvalidDataException("Tych samych ruchów używają inne jednostki. Najpierw wybierz, kogo ma dotyczyć zmiana.");
        var files = CreateFiles(game, unit, Shape(game, unit, edits), edits.Reach);
        if (files.Count == 0)
            throw new InvalidDataException("Nie ma zmian do zapisania.");
        var root = unit.File.Path + Entry;
        var archive = new ModArchive(modPath);
        archive.SetModel(root, files, (_, _) => false);
        // Gotowe klipy muszą dać się odczytać, zanim mod się zmieni.
        foreach (var (path, content) in files.Where(file => file.Key.StartsWith("bin/animations/", StringComparison.OrdinalIgnoreCase)))
            if (GrannyReader.ReadClip(content).Tracks.Count == 0)
                throw new InvalidDataException($"Program sprawdził gotowy klip {path} i nie ma w nim ruchu. Mod się nie zmienił.");
        archive.Write(game);
        ModelExchange.CheckSaved(modPath, files);
        // Starszy zapis w innym modzie trzymałby ruchy, które wróciły do oryginału.
        foreach (var (path, other) in ModelExchange.FindMods(game).Where(mod => !Path.GetFullPath(mod.Path).Equals(Path.GetFullPath(modPath), StringComparison.OrdinalIgnoreCase)))
            Remove(game, root, other);
        return [.. files.Keys.Order(StringComparer.OrdinalIgnoreCase)];
    }

    public IReadOnlyList<string> Restore(IResourceLibrary library, MoveUnit unit)
    {
        var game = (ResourceLibrary)library;
        return [.. ModelExchange.FindMods(game).ToArray().Where(mod => Remove(game, unit.File.Path + Entry, mod.Archive)).Select(mod => mod.Path)];
    }

    private static bool Remove(ResourceLibrary game, string root, ModArchive archive)
    {
        if (archive.GetModelFiles(root).Count == 0)
            return false;
        archive.RemoveModel(root, new HashSet<string>());
        archive.Write(game);
        return true;
    }

    private ResourceLibrary FindOriginal(ResourceLibrary game) => _originals.GetValue(game, ModelExchange.FindOriginal);

    private AnimationContent ReadOriginal(ResourceLibrary game, MoveUnit unit, ModelAnimation animation) =>
        _clips.GetOrCreateValue(unit).GetOrAdd(animation.Key, _ => new AnimationReader(FindOriginal(game)).Read(animation));

    /// <summary>Ruch innej jednostki, już na szkielecie tej. Dźwięk idzie razem z nim, a efekt nie, bo trzyma się kości tamtej jednostki.</summary>
    private (ModelAnimation Animation, AnimationContent Content) ReadBorrowed(ResourceLibrary game, MoveUnit unit, BorrowedMove borrowed)
    {
        var donor = OpenDonor(FindOriginal(game), borrowed.Unit);
        var animation = donor.Animations.FirstOrDefault(known => known.Key == borrowed.Key) ?? throw new InvalidDataException($"{donor.File.ShortName} nie ma już ruchu, który tu pożyczono.");
        return (animation, _clips.GetOrCreateValue(unit).GetOrAdd(borrowed.ToString(), _ =>
            shaper.Transfer(unit.Model, ReadStance(game, unit), donor.Model, ReadStance(game, donor), animation.Name, ReadOriginal(game, donor, animation)) with { Effect = null }));
    }

    private MoveUnit OpenDonor(ResourceLibrary clean, string path) => _donors.GetOrCreateValue(clean)
        .GetOrAdd(path, _ => Open(clean, clean.GetFile(path) ?? throw new InvalidDataException($"Gra nie ma pliku {path}, od którego pochodzi pożyczony ruch.")));

    /// <summary>Ruch, w którym jednostka czeka na polu bitwy. Bez niego musi wystarczyć pierwszy.</summary>
    private AnimationContent ReadStance(ResourceLibrary game, MoveUnit unit) =>
        ReadOriginal(game, unit, unit.Animations.FirstOrDefault(animation => animation.Name.Split(", ").Any(name => name.StartsWith("idle", StringComparison.OrdinalIgnoreCase))) ?? unit.Animations[0]);

    private List<ChangedClip> Shape(ResourceLibrary game, MoveUnit unit, UnitMoveEdits edits)
    {
        var clean = FindOriginal(game);
        var result = new List<ChangedClip>();
        foreach (var animation in unit.Animations)
            if (edits.Find(animation.Key) is { IsOriginal: false } edit)
            {
                var data = clean.ReadObject(animation.Field)?.ContentFile ?? throw new InvalidDataException($"Gra nie ma klipu animacji {animation.Name}.");
                var (_, after, score) = Create(game, unit, animation, edit);
                result.Add(new(animation, edit, data, ReadOriginal(game, unit, animation), after, score));
            }
        return result;
    }

    private Dictionary<string, byte[]> CreateFiles(ResourceLibrary game, MoveUnit unit, IReadOnlyList<ChangedClip> changes, KitReach reach)
    {
        var clean = FindOriginal(game);
        if (reach == KitReach.OnlyHere && changes.Count > 0)
            return CreateCopies(game, clean, unit, changes);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in changes.Where(change => change.HasOtherClip))
            files[change.Data.Path] = GrannyWriter.WriteClip(clean.Read(change.Data, bytes => bytes), change.After.Clip, "");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in changes.Where(change => change.ChangesText).GroupBy(change => FindText(change), StringComparer.OrdinalIgnoreCase))
        {
            var edits = new ModelEdits(clean, clean.GetFile(file.Key!)!);
            foreach (var change in file)
                SetFields(edits.Find(change.Animation.Field), unit, change, names, files);
            foreach (var (path, content) in edits.Write())
                files[path] = content;
        }
        return files;
    }

    /// <summary>
    /// Kopie całej drogi od postaci do klipu: zestawu, opisu animacji i samego klipu. Pod starą ścieżką zostaje tylko plik postaci, bo po niej gra
    /// poznaje jednostkę.
    /// </summary>
    private static Dictionary<string, byte[]> CreateCopies(ResourceLibrary game, ResourceLibrary clean, MoveUnit unit, IReadOnlyList<ChangedClip> changes)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var links = new Dictionary<string, ClipChange>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in changes)
        {
            var id = ModelEdits.CreateId($"{unit.File.Path}{Entry}|{change.Animation.Key}");
            if (change.HasOtherClip)
                files[$"bin/Animations/{id}"] = GrannyWriter.WriteClip(clean.Read(change.Data, bytes => bytes), change.After.Clip, "");
            links[change.Animation.Key] = new(change.Animation.Name, (text, node) =>
            {
                var clip = new ObjectText(text, node);
                if (change.HasOtherClip)
                    clip.Set("uid", $"<uid>{id}</uid>");
                SetFields(clip, unit, change, names, files);
            });
        }
        var copier = new ObjectCopier(clean, links, ModelExchange.FindAdded(game));
        copier.Copy(clean.GetFile(unit.File.Path)!);
        foreach (var (path, content) in copier.Files)
            files[path] = content;
        return files;
    }

    /// <summary>Zmienia w opisie animacji to, co nie jest zapisane w klipie: prędkość marszu, dźwięk i efekt.</summary>
    private static void SetFields(ObjectText clip, MoveUnit unit, ChangedClip change, HashSet<string> names, Dictionary<string, byte[]> files)
    {
        // Gra przesuwa jednostkę według tego pola. Bez zmiany stopy ślizgałyby się po ziemi. H5-Render: docs/pseudocode/animation.md, VA 00892080
        if (change.HasOtherSpeed)
            clip.Set("MovementSpeed", $"<MovementSpeed>{change.After.MovementSpeed.ToString("G6", CultureInfo.InvariantCulture)}</MovementSpeed>");
        if (!change.Score.IsChanged)
            return;
        // Arena i mapa przygody mają często animacje o tej samej nazwie.
        var (name, number) = (ModelEdits.Clean(change.Animation.Name.Split(',')[0]), 1);
        while (!names.Add(number == 1 ? name : $"{name}_{number}"))
            number++;
        foreach (var (field, element) in change.Score.Write($"{ModelEdits.FolderOf(unit.File.Path)}/Ruchy/{(number == 1 ? name : $"{name}_{number}")}", files))
            clip.Set(field, element);
    }

    /// <summary>Plik z obiektem BasicSkelAnim.</summary>
    private static string? FindText(ChangedClip change) => change.Animation.Field.Link?.File?.Path ?? change.Animation.Set?.Path;

    /// <summary>Inne postacie i inne animacje tej samej, które grają te same klipy.</summary>
    private static IReadOnlyList<string> FindSharers(ResourceLibrary game, MoveUnit unit, IReadOnlyList<ChangedClip> changes)
    {
        var (done, result) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase));
        var waiting = new Queue<ResourceFile>(changes.Select(change => game.GetFile(change.Data.Path)).OfType<ResourceFile>());
        while (waiting.TryDequeue(out var file))
            if (done.Add(file.Path))
                foreach (var user in game.GetUsers(file))
                    if (user.ObjectType is "BasicSkelAnim" or "AnimSet")
                        waiting.Enqueue(user);
                    else if (!user.Path.Equals(unit.File.Path, StringComparison.OrdinalIgnoreCase) && !ObjectCopier.IsCopy(user.Path))
                        result.Add(user.ShortName);
        return [.. result];
    }
}
