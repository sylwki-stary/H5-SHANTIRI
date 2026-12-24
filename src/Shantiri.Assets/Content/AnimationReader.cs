using Shantiri.Assets.Files;
using Shantiri.Assets.Maps;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Znajduje animacje, które należą do obiektu, i czyta je.</summary>
internal sealed class AnimationReader(ResourceLibrary library)
{
    // Postać wskazuje model, a egzemplarz modelu z mapy jeszcze jeden. Granica chroni przed odwołaniami w kółko.
    private const int MaxDepth = 4;

    // Animację wskazuje zestaw, a jego dopiero postać.
    private const int MaxOwnerDepth = 2;

    // Krótszego ucięcia nie warto zgłaszać: to zwykle puste ostatnie klatki nagrania.
    private const float MaxCut = 0.25f;

    // H5-Render: docs/engine/05-ndb-classes.md (SCharacter, SAnimSet, SModel, SSkeleton, SModelInstance)
    private static readonly (string Field, string Source)[] AnimationSets =
        [("ArenaAnimSet", "Arena"), ("AdvMapAnimSet", "Mapa przygody"), ("AnimSet", "Zestaw animacji")];

    private readonly List<ModelAnimation> _found = [];

    public IReadOnlyList<ModelAnimation> Find(ResourceFile file, ResourceObject source)
    {
        if (EffectReader.HasStage(source))
            return [new(file.ShortName, "Cały przebieg", new("", "", []) { Object = source })];
        if (SceneReader.IsScene(source))
            return [new("Cała scena", file.ShortName, new("", "", []) { Object = source })];
        if (MapReader.IsMap(source))
            return [new("Cała mapa", file.ShortName, new("", "", []) { Object = source })];
        if (ObjectLook.Find(library, source) is { } look)
            return FindForLook(file, look);
        AddFrom(file, source, "");
        if (_found.Count == 0 && source.Type == "Model")
            foreach (var (user, owner) in FindAllOwners(file).TakeWhile(item => _found.Count == 0 || !ObjectLook.IsMapObject(item.File.ObjectType)))
                if (user.ObjectType == "Effect")
                    Add(owner.Find("SkelAnim"), $"Część efektu {user.ShortName}", effect: user);
                else
                    AddFrom(user, owner, $", {user.Name}");
        return _found;
    }

    /// <summary>Ruchy obiektu, każdy razem z efektem, który obiekt ma cały czas. Bez ruchu gra sam efekt.</summary>
    private IReadOnlyList<ModelAnimation> FindForLook(ResourceFile file, ObjectLook look)
    {
        var hasEffect = SceneReader.IsSet(look.Effect);
        if (!look.IsOnlyEffect(library))
        {
            if (look.Character is { } character)
                AddFrom(file, character, "");
            else
            {
                AddFrom(file, new("", default, null, look.Animations is { } set ? [set with { Name = "AnimSet" }] : []), "");
                if (TryRead(() => library.ReadObject(look.Model)) is { } model)
                    AddFrom(file, model, "");
            }
            if (_found.Count > 0)
                return hasEffect ? [.. _found.Select(animation => animation with { ObjectEffect = look.Effect })] : _found;
        }
        return hasEffect && TryRead(() => library.ReadObject(look.Effect)) is { } effect
            ? [new("Efekt obiektu", SceneReader.FileOf(look.Effect), new("", "", []) { Object = effect }) { ObjectEffect = look.Effect }] : [];
    }

    /// <summary>Jak niżej, a na końcu obiekty mapy, bo wiele z nich ma ruch bez żadnej postaci.</summary>
    public IEnumerable<(ResourceFile File, ResourceObject Object)> FindAllOwners(ResourceFile file)
    {
        foreach (var owner in FindOwners(file))
            yield return owner;
        var users = library.GetUsers(file);
        foreach (var user in users.Concat(users.Where(user => user.ObjectType == "AnimSet").SelectMany(library.GetUsers)).Where(user => ObjectLook.IsMapObject(user.ObjectType)).Distinct())
            if (TryRead(() => library.ReadObject(user)) is { } owner)
                yield return (user, owner);
    }

    /// <summary>
    /// Obiekty z modelem, które używają tego pliku same albo przez zestaw animacji. Z efektu są to egzemplarze modelu, które wskazują ten plik,
    /// bo tylko tam gra zapisuje, jak rusza się model efektu.
    /// </summary>
    public IEnumerable<(ResourceFile File, ResourceObject Object)> FindOwners(ResourceFile file)
    {
        var files = new List<ResourceFile> { file };
        for (var depth = 0; depth < MaxOwnerDepth; depth++)
        {
            files = [.. files.SelectMany(library.GetUsers).Where(user => user.Extension == ".xdb").Distinct()];
            foreach (var user in files.Where(user => user.ObjectType is "Character" or "CharacterView" or "ModelInstance" or "Model" or "Effect"))
                if (TryRead(() => library.ReadObject(user)) is { } owner)
                    foreach (var item in user.ObjectType == "Effect" ? FindInstances(file, owner) : [owner])
                        yield return (user, item);
        }
    }

    private IEnumerable<ResourceObject> FindInstances(ResourceFile file, ResourceObject effect) => effect.Items("Models")
        .Select(item => TryRead(() => library.ReadObject(item))).OfType<ResourceObject>()
        .Where(item => item.Find("Model")?.Link?.File == file || item.Find("SkelAnim")?.Link?.File == file);

    public AnimationContent Read(ModelAnimation animation, IReadOnlyList<EffectPart>? parts = null)
    {
        if (library.ReadObject(animation.Field) is not { } source)
            throw new InvalidDataException("Gra nie ma tej animacji.");
        if (EffectReader.HasStage(source))
            return new EffectReader(library).ReadAlone(source);
        if (SceneReader.IsScene(source))
            return new SceneReader(library).ReadAnimation(source);
        if (MapReader.IsMap(source))
            return MapReader.Animation;
        if (source.ContentFile is not { } file)
            throw new InvalidDataException("Gra nie ma pliku z ruchem tej animacji.");
        var soundProblems = new List<string>();
        var sound = ReadSound(source.Find("Sound"), soundProblems);
        var trailProblems = new List<string>();
        var trail = ReadTrail(source, trailProblems);
        var effects = new EffectReader(library);
        var effect = parts is null ? effects.Read(source.Find("Effect")) : effects.Read(parts);
        var clip = library.Read(file, GrannyReader.ReadClip);
        var speed = source.Number("SpeedFactor", 1);
        // W grze taki efekt gra dalej razem z następną animacją.
        string[] cut = effect is not null && FindEnd(effect) * Math.Max(speed, 0) > clip.Duration + MaxCut
            ? ["Efekt trwa dłużej niż animacja, więc podgląd nie pokazuje jego końca."] : [];
        return new(clip, speed, source.Number("MovementSpeed"),
            [.. effects.Problems, .. cut, .. trailProblems, .. soundProblems])
        {
            Effect = Join(effect, effects.ReadPlaced(animation.ObjectEffect)),
            Trail = trail,
            Sound = sound,
        };
    }

    private static EffectContent? Join(EffectContent? first, EffectContent? second) => first is null ? second : second is null ? first
        : new([.. first.Emitters, .. second.Emitters], [.. first.Lights, .. second.Lights]) { Models = [.. first.Models, .. second.Models] };

    // H5-Render: docs/pseudocode/sound.md §11, VA 00B1A260
    internal GameSound? ReadSound(ResourceField? field, List<string> problems)
    {
        if (field is not ({ Link: not null } or { Object: not null }))
            return null;
        var name = field.Link is { } link ? link.Path[(link.Path.LastIndexOf('/') + 1)..] : "zapisanego w animacji";
        try
        {
            if (library.ReadObject(field) is { } source)
                return new SoundReader(library).Read(field.Link?.File ?? source.ContentFile!, source);
            problems.Add($"Gra nie ma dźwięku: {name}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Bez dźwięku animacja dalej się nadaje do pokazania.
            problems.Add(e.Message.StartsWith("Gra nie ma", StringComparison.Ordinal) ? $"Gra nie ma dźwięku: {name}" : $"Nie odczytano dźwięku {name}. {e.Message}");
        }
        return null;
    }

    // H5-Render: docs/pseudocode/animation.md (Smugi broni), VA 00B22640; wartość początkowa 250 ms: research/reports/RN-02P-S.md
    private TrailContent? ReadTrail(ResourceObject source, List<string> problems) =>
        source.Find("SpeedLineMaterial") is ({ Link: not null } or { Object: not null }) and var field && source.Number("SpeedLineFallTime", 250) is var time and > 0
            ? new(new ModelReader(library).ReadTrailMaterial(field, problems), time / 1000) : null;

    private static float FindEnd(EffectContent effect) =>
        effect.Emitters.Select(item => (item.Timing, item.Recording.Duration)).Concat(effect.Lights.Select(item => (item.Timing, Duration: item.Recording.End)))
            .Concat(effect.Models.Select(item => (item.Timing, Duration: (item.Clip?.Duration ?? 0) * item.Timing.CycleCount)))
            .Where(item => !item.Timing.IsEndless)
            .Select(item => item.Timing.FindEnd(item.Duration))
            .DefaultIfEmpty(0).Max();

    private void AddFrom(ResourceFile file, ResourceObject source, string suffix)
    {
        for (var step = 0; step < MaxDepth; step++)
        {
            if (source.Type == "BasicSkelAnim")
                Add(Path.GetFileNameWithoutExtension(file.Name), "Animacja", new("", "", []) { Object = source });
            if (source.Type == "AnimSet")
                AddSet(source, "Zestaw animacji", file);
            foreach (var (field, name) in AnimationSets)
                if (source.Find(field) is { } link && TryRead(() => library.ReadObject(link)) is { } set)
                    AddSet(set, name, link.Link?.File);
            Add("", "Egzemplarz modelu", source.Find("SkelAnim"));
            AddList(source, "Model");
            if (TryRead(() => library.ReadObject(source.Find("Skeleton"))) is { } skeleton)
                AddList(skeleton, "Szkielet");
            if (source.Find("Model") is not { } model || TryRead(() => library.ReadObject(model)) is not { } next)
                return;
            source = next;
        }

        void AddSet(ResourceObject set, string name, ResourceFile? place)
        {
            foreach (var item in set.Items("animations"))
                this.Add(item.Fields.FirstOrDefault(field => field.Name == "Anim"), name + suffix, item.Fields.FirstOrDefault(field => field.Name == "Kind")?.Text ?? "", set: place);
        }

        void AddList(ResourceObject owner, string name)
        {
            foreach (var item in owner.Items("Animations"))
                Add("", name, item);
        }

        void Add(string name, string from, ResourceField? field) => this.Add(field, from + suffix, name);
    }

    private void Add(ResourceField? field, string from, string name = "", ResourceFile? effect = null, ResourceFile? set = null)
    {
        if (field is not { Object: not null } and not { Link: not null })
            return;
        if (name.Length == 0)
            name = field.Link is { } link ? Path.GetFileNameWithoutExtension(link.Path) : "bez nazwy";
        var added = new ModelAnimation(name, from, field) { Effect = effect, Set = set };
        // Efekt często używa jednego modelu kilka razy.
        if (effect is null || !_found.Any(known => (known.Source, known.Key) == (added.Source, added.Key)))
            _found.Add(added);
    }

    // Uszkodzony plik po drodze nie ukrywa animacji, które da się znaleźć. Jego problem pokazuje drzewo powiązań.
    private static ResourceObject? TryRead(Func<ResourceObject?> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
