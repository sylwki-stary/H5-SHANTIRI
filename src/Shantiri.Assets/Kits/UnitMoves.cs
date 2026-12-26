using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Efekt części razem z miejscami, w których leży na gotowym modelu.</summary>
internal sealed record PlacedEffect(KitEffect Effect, IReadOnlyList<EffectPlace> Places);

/// <summary>
/// Zmiany w ruchu jednostki: efekty przypięte do części, tempo i ruch innej jednostki. Efekt należy w grze do animacji, więc efekty części dostaje
/// każda animacja jednostki, razem z tym, który już ma.
/// </summary>
// H5-Render: docs/pseudocode/attachments.md §5, VA 00B1A260
/// <param name="game">Spis z powiązaniami.</param>
/// <param name="clean">Spis z <see cref="ModelExchange.FindOriginal"/>. Z niego są pliki przed zmianą.</param>
/// <param name="model">Model z bitwy.</param>
/// <param name="units">Opisy jednostki na mapie przygody.</param>
/// <param name="readFile">Czyta plik z folderu zestawu.</param>
internal sealed partial class UnitMoves(ResourceLibrary game, ResourceLibrary clean, ResourceFile model, SkeletonContent? skeleton, IAnimator animator, UnitFiles units, Func<string, byte[]> readFile)
{
    /// <summary>Mniejsza różnica długości kości to zaokrąglenie.</summary>
    private const float SameLength = 0.02f;

    /// <summary>Krótszy obieg to uszkodzone nagranie.</summary>
    private const float ShortestCycle = 0.05f;

    /// <summary>Taka część efektu może wystawać poza jego wysokość z każdej strony.</summary>
    private const float Stray = 0.05f;

    private readonly ConcurrentDictionary<string, (IReadOnlyList<OpenEffect> Parts, IReadOnlyList<string> Problems)> _effects = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (Vector3 Center, float Height)> _shapes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Clip, KitLoan? Loan), AnimationContent> _clips = [];
    private readonly ConcurrentDictionary<(string Clip, KitMove Move), (GameSound? Sound, IReadOnlyList<string> Problems)> _sounds = [];

    /// <summary>Klocek efektu z gry razem z nagraniem.</summary>
    /// <param name="Duration">Czas nagrania w sekundach.</param>
    private sealed record OpenEffect(EffectPart Part, EffectContent Content, float Duration);

    /// <summary>Animacje jednostki z gry, bez zmian z moda. Model może mieć kilka postaci z tym samym zestawem.</summary>
    public IReadOnlyList<ModelAnimation> Animations => field ??= clean.GetFile(model.Path) is { } file ? [.. clean.FindAnimations(file, clean.ReadObject(file)).DistinctBy(animation => (animation.Name, animation.Key))] : [];

    /// <summary>Gra zna animacje, które można zmienić.</summary>
    public bool CanChange => skeleton is not null && Animations.Any(IsUsable);

    // Ruch modelu w efekcie gra bierze skądinąd, a obiekt bez identyfikatora nie leży w żadnym pliku.
    private static bool IsUsable(ModelAnimation animation) => animation is { IsEffect: false, Effect: null, Field: { Link.File: not null } or { Object.Id: not null } };

    /// <summary>Liczy miejsca efektów. Punktem odniesienia jest pierwsza klatka postawy, w której jednostka czeka.</summary>
    public EffectPlacer Placer => field ??= new(skeleton ?? throw new InvalidDataException("Model nie ma szkieletu, więc nie ma do czego przypiąć efektu."), Standing);

    /// <summary>Ruch kości z pozy, w której zapisano siatkę, do pierwszej klatki postawy. Pusty, gdy nie ma postawy.</summary>
    public Matrix4x4[] Standing => field ??= skeleton is null ? [] : FindStanding();

    private Matrix4x4[] FindStanding()
    {
        if (Animations.FirstOrDefault(animation => IsUsable(animation) && IsLooped(animation.Name)) is not { } idle)
            return [];
        try
        {
            var clip = Open(idle, null) with { Effect = null, Trail = null, Sound = null };
            return animator.GetPose(new("", [], default, default, []) { Skeleton = skeleton }, clip, 0).Bones;
        }
        catch (InvalidDataException)
        {
            return []; // Wtedy efekt stoi pionowo w pozie z siatki.
        }
    }

    /// <summary>Animacje, które gra powtarza, dopóki jednostka czeka albo idzie. Pozostałe gra raz.</summary>
    // H5-Render: docs/pseudocode/animation.md (kolejka klipów)
    private static bool IsLooped(string names) => names.Split(", ").Any(name => name.StartsWith("idle", StringComparison.OrdinalIgnoreCase) || name.StartsWith("move", StringComparison.OrdinalIgnoreCase));

    // Efekty

    public KitEffectFacts Check(string file)
    {
        var (parts, problems) = (OpenBlocks(file, out var found), new List<string>(found));
        return new(parts.Count(part => part.Part.Kind != EffectPartKind.Light), parts.Count(part => part.Part.Kind == EffectPartKind.Light), problems);
    }

    /// <summary>Środek i wysokość tego, co widać w efekcie, w jego własnej wielkości. Wysokość zero oznacza, że nic nie widać.</summary>
    // Nagranie bywa daleko od początku układu, na przykład ogień z tawerny stoi tam, gdzie w tawernie jest palenisko. Założenie: środkiem efektu jest
    // średnia cząsteczek ważona ich wielkością i kryciem, bo gra nie zapisuje, w którym miejscu efekt ma się czegoś trzymać.
    public (Vector3 Center, float Height) FindShape(string file)
    {
        if (_shapes.TryGetValue(file, out var known))
            return known;
        var seen = new List<(Vector3 Position, float Half, float Weight)>();
        foreach (var part in OpenBlocks(file, out _))
        {
            var place = part.Part.Place;
            foreach (var particle in part.Content.Emitters.SelectMany(emitter => emitter.Recording.Particles))
                foreach (var frame in (int[])[particle.Birth, (particle.Birth + particle.Death) / 2, Math.Max(particle.Birth, particle.Death - 1)])
                {
                    var (size, color) = (Vector2.Abs(Read(particle.Size, frame)), Read(particle.Color, frame));
                    Add(Read(particle.Position, frame), Math.Max(size.X, size.Y) / 2, size.X * size.Y * (color >> 24));
                }
            foreach (var model in part.Content.Models.Select(item => item.Model))
                Add((model.Min + model.Max) / 2, (model.Max.Z - model.Min.Z) / 2, Math.Max(1, (model.Max - model.Min).LengthSquared() * byte.MaxValue));

            void Add(Vector3 position, float half, float weight)
            {
                position = Vector3.Transform(position * place.Scale, place.Rotation) + place.Position;
                if (weight > 0 && float.IsFinite(weight + half + position.X + position.Y + position.Z))
                    seen.Add((position, half * place.Scale, weight));
            }
        }
        var total = seen.Sum(one => one.Weight);
        if (seen.Count == 0 || !float.IsFinite(total))
            return _shapes[file] = default;
        var center = seen.Aggregate(Vector3.Zero, (sum, one) => sum + one.Position * (one.Weight / total));
        return _shapes[file] = (center, FindEdge(seen.Select(one => (one.Position.Z + one.Half, one.Weight)).OrderByDescending(one => one.Item1)) - FindEdge(seen.Select(one => (one.Position.Z - one.Half, one.Weight)).OrderBy(one => one.Item1)));

        // Pojedyncze iskry odlatują daleko i nie mówią nic o wielkości ognia.
        float FindEdge(IEnumerable<(float At, float Weight)> sorted)
        {
            var rest = total * Stray;
            return sorted.First(one => (rest -= one.Weight) <= 0).At;
        }

        static T Read<T>(KeyTrack<T> track, int frame) => track.Values[Math.Max(0, Array.FindLastIndex(track.Frames, key => key <= frame))];
    }

    private IReadOnlyList<OpenEffect> OpenBlocks(string file, out IReadOnlyList<string> problems)
    {
        if (_effects.TryGetValue(file, out var known))
        {
            problems = known.Problems;
            return known.Parts;
        }
        if (clean.GetFile(file) is not { } source)
        {
            problems = [$"Gra nie ma już efektu {file}."];
            return [];
        }
        var reader = new EffectReader(clean);
        var opened = new List<OpenEffect>();
        foreach (var part in reader.ReadBlocks(clean.ReadObject(source), source.ShortName)?.Parts ?? [])
            if (part.Kind == EffectPartKind.Light)
                opened.Add(new(part, new([], []), 0));
            else if (reader.Read([part]) is { } content && content.Emitters.Count + content.Models.Count > 0)
                opened.Add(new(part, content, content.Emitters.Select(emitter => emitter.Recording.Duration).Concat(content.Models.Select(item => item.Clip?.Duration ?? 0)).Max()));
        problems = [.. reader.Problems];
        _effects[file] = (opened, problems);
        return opened;
    }

    private IEnumerable<string> FindProblems(IReadOnlyList<PlacedEffect> effects)
    {
        foreach (var file in effects.Select(effect => effect.Effect.File).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            _ = OpenBlocks(file, out var problems);
            foreach (var problem in problems)
                yield return problem;
        }
    }

    /// <summary>Klocki efektów części dla jednej animacji.</summary>
    /// <param name="seconds">Ile trwa animacja w grze.</param>
    private IEnumerable<(EffectPart Part, OpenEffect Source)> CreateParts(IEnumerable<PlacedEffect> effects, bool isLooped, float seconds)
    {
        foreach (var (effect, places) in effects)
            foreach (var (spot, place) in places.Index())
                foreach (var source in OpenBlocks(effect.File, out _).Where(source => source.Part.Kind != EffectPartKind.Light))
                    yield return (SetTime(source, effect.Speed, isLooped, seconds, (float)spot / places.Count) with { Place = Join(source.Part.Place, place, FindShape(effect.File).Center) }, source);
    }

    /// <summary>Miejsce klocka w efekcie, który sam ma już miejsce przy kości.</summary>
    /// <param name="center">Punkt efektu, który trafia w to miejsce.</param>
    private static EffectPlace Join(EffectPlace part, EffectPlace effect, Vector3 center) => new(Vector3.Transform((part.Position - center) * effect.Scale, effect.Rotation) + effect.Position,
        Quaternion.Normalize(effect.Rotation * (part.Rotation.LengthSquared() > 0 ? Quaternion.Normalize(part.Rotation) : Quaternion.Identity)), part.Scale * effect.Scale, effect.Bone);

    /// <summary>
    /// Efekt części ma trwać cały czas, także przy zmianie animacji. Dlatego nagranie zaczyna się od środka i powtarza. Animacja, którą gra odtwarza
    /// raz, dostaje tyle powtórzeń, ile trwa, bo efekt bez końca grałby dalej razem z efektem następnej.
    /// </summary>
    // H5-Render: docs/engine/13a-effect-functions.md §2, VA 00B10030
    /// <param name="shift">Od 0 do 1. Przesuwa nagranie, żeby sąsiednie płomienie nie ruszały się tak samo.</param>
    private static EffectPart SetTime(OpenEffect effect, float faster, bool isLooped, float seconds, float shift)
    {
        var (part, duration) = (effect.Part, effect.Duration);
        if (part.Kind == EffectPartKind.Model)
            // Model nie ma pola z tempem, a jego powtórzenia idą jedno po drugim.
            return duration <= 0 ? part : Set(part, [("Offset", 0), ("CycleCount", isLooped ? 0 : MathF.Ceiling(seconds / duration))]);
        var speed = part.Speed * faster;
        part = part with { Speed = speed };
        var (cycle, count) = (part.Source.Number("EndCycle"), part.Source.Number("CycleCount", 1));
        if (cycle <= 0 && count == 0 || duration < ShortestCycle || speed <= 0)
            return part; // Nieruchoma pierwsza klatka.
        if (cycle < ShortestCycle)
            cycle = duration;
        var start = duration + cycle * shift;
        return Set(part, [("Offset", -start / speed), ("EndCycle", cycle), ("CycleCount", isLooped ? 0 : MathF.Ceiling((start + seconds * speed) / cycle))]);
    }

    private static EffectPart Set(EffectPart part, (string Name, float Value)[] values) => part with
    {
        Source = part.Source with
        {
            Fields = [.. part.Source.Fields.Where(field => values.All(value => value.Name != field.Name)), .. values.Select(value => new ResourceField(value.Name, Format(value.Value), []))],
        },
    };

    private static string Format(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    // Podgląd

    /// <summary>Animacja z tymi samymi zmianami, które trafią do gry.</summary>
    public AnimationContent Show(ModelAnimation animation, KitMove move, IReadOnlyList<PlacedEffect> effects)
    {
        var content = Open(animation, move.Loan);
        content = content with { SpeedFactor = content.SpeedFactor * move.Speed };
        if (move.Sound is not null && IsUsable(animation))
        {
            var (sound, problems) = _sounds.GetOrAdd((animation.Key, new(move.Clip) { Loan = move.Loan, Sound = move.Sound }), _ => OpenSound(animation, move));
            content = content with { Sound = sound, Problems = [.. content.Problems, .. problems] };
        }
        if (effects.Count == 0 || !IsUsable(animation))
            return content;
        // Ta sama animacja może mieć kilka nazw, a w pliku jest jedna.
        var added = CreateParts(effects, Animations.Any(known => known.Key == animation.Key && IsLooped(known.Name)), FindSeconds(content)).ToArray();
        return content with
        {
            Problems = [.. content.Problems, .. FindProblems(effects)],
            Effect = new([.. content.Effect?.Emitters ?? [], .. added.SelectMany(item => item.Source.Content.Emitters.Select(emitter => emitter with { Place = item.Part.Place, Timing = EffectReader.ReadTiming(item.Part) }))],
                content.Effect?.Lights ?? [])
            {
                Models = [.. content.Effect?.Models ?? [], .. added.SelectMany(item => item.Source.Content.Models.Select(known => known with
                {
                    Place = item.Part.Place, Timing = known.Timing with { Offset = item.Part.Source.Number("Offset"), CycleCount = (int)item.Part.Source.Number("CycleCount") },
                }))],
            },
        };
    }

    private static float FindSeconds(AnimationContent content) => content.Clip.Duration / (content.SpeedFactor > 0 ? content.SpeedFactor : 1);

    private AnimationContent Open(ModelAnimation animation, KitLoan? loan)
    {
        if (_clips.TryGetValue((animation.Key, loan), out var known))
            return known;
        var reader = new AnimationReader(clean);
        if (loan is null)
            return _clips[(animation.Key, loan)] = reader.Read(animation);
        var source = clean.ReadObject(FindLoan(loan));
        var parts = FindEffectParts(source, isLoaned: true);
        var content = reader.Read(new(loan.Name, "", new("", loan.File, []) { Object = source }), parts.Count == 0 ? [] : parts);
        var (clip, scale) = Fit(content.Clip, loan);
        var missing = skeleton!.Bones.Select(bone => bone.Name).Except(clip.Tracks.Select(track => track.Bone)).ToArray();
        // Kość łokcia albo kolana, której nie ma w tamtym szkielecie, stoi względem nadrzędnej tak jak w pozie spoczynkowej, i to zwykle wystarcza.
        string[] note = missing.Length == 0 ? [] : [$"Pożyczony ruch nie zna kości: {string.Join(", ", missing.Take(6))}{(missing.Length > 6 ? " i innych" : "")}. Zostaną w pozie spoczynkowej względem reszty ciała."];
        return _clips[(animation.Key, loan)] = content with { Clip = clip, MovementSpeed = content.MovementSpeed * scale, Problems = [.. content.Problems, .. note] };
    }

    private ResourceFile FindLoan(KitLoan loan) => clean.GetFile(loan.File) ?? throw new InvalidDataException($"Gra nie ma już ruchu {loan.File}, który pożyczyła ta jednostka.");

    /// <summary>Klocki efektu, który animacja ma w grze. Z pożyczonej zostają te, które mają się czego trzymać.</summary>
    private IReadOnlyList<EffectPart> FindEffectParts(ResourceObject source, bool isLoaned) =>
        [.. (new EffectReader(clean).ReadBlocks(source, "")?.Parts ?? []).Where(part => !isLoaned || !part.MissesBone(skeleton))];

    // Dźwięk

    /// <summary>Obiekt animacji: własny albo pożyczony.</summary>
    private ResourceObject? FindSource(ModelAnimation animation, KitLoan? loan) => loan is null ? clean.ReadObject(animation.Field) : clean.ReadObject(FindLoan(loan));

    public KitSound? FindSound(ModelAnimation animation, KitLoan? loan)
    {
        if (FindSource(animation, loan)?.Find("Sound") is not { } field || field is { Link: null, Object: null })
            return null;
        var source = SceneReader.TryRead(() => clean.ReadObject(field));
        return new(field.Link?.File?.ShortName ?? "zapisany w animacji", field.Link?.File?.Path ?? "") { Volume = Math.Clamp(source?.Number("VolumeBase", 1) ?? 1, 0, 1) };
    }

    /// <summary>Dźwięk z tych samych plików, które trafią do moda.</summary>
    private (GameSound?, IReadOnlyList<string>) OpenSound(ModelAnimation animation, KitMove move)
    {
        if (move.Sound!.IsSilent)
            return (null, []);
        var (files, problems) = (new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase), new List<string>());
        var path = CreateSound(move.Sound, FindSource(animation, move.Loan), "podglad", files);
        var library = clean.WithFiles(files);
        var sound = library.GetFile(path) is { } file ? new AnimationReader(library).ReadSound(new("Sound", "", []) { Link = new(path, file, null, false) }, problems) : null;
        return (sound, sound is null && problems.Count == 0 ? [$"Gra nie ma dźwięku: {move.Sound.Name}"] : problems);
    }

    /// <summary>Opis dźwięku, do którego ma prowadzić animacja. Dźwięk z gry bez zmian zostaje w swoim pliku.</summary>
    // H5-Render: docs/pseudocode/sound.md §1 i §3. Nagranie leży w bin/Sounds pod identyfikatorem z pola uid, a format gra poznaje po jego początku.
    /// <param name="source">Animacja, z której bierze się zasięg i powtarzanie, gdy nagranie jest własne.</param>
    /// <param name="added">Dostaje nowe pliki.</param>
    /// <returns>Ścieżka obiektu Sound.</returns>
    private string CreateSound(KitSound sound, ResourceObject? source, string name, Dictionary<string, byte[]> added)
    {
        if (sound.Path.Length > 0 && sound.Volume is null)
            return sound.Path;
        var target = $"{ModelEdits.FolderOf(model.Path)}/{name}.(Sound).xdb";
        // Własne nagranie zachowuje się jak dźwięk, który zastępuje: tak samo słychać je z daleka. Cicha animacja bierze wzór z innej tej jednostki.
        var pattern = sound.Path.Length > 0 ? clean.GetFile(sound.Path) ?? throw new InvalidDataException($"Gra nie ma już dźwięku {sound.Path}.")
            : source?.Find("Sound")?.Link?.File ?? Animations.Where(IsUsable).Select(animation => SceneReader.TryRead(() => clean.ReadObject(animation.Field))?.Find("Sound")?.Link?.File).FirstOrDefault(file => file is not null);
        // Założenie: gdy cała jednostka jest cicha, nagranie słychać jednakowo z każdej odległości.
        var text = pattern is null ? new XdbText(new(target, ResourceKind.Other, []), "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Sound>\r\n\t<Loop>false</Loop>\r\n\t<Is3D>false</Is3D>\r\n\t<VolumeBase>1</VolumeBase>\r\n</Sound>\r\n"u8.ToArray())
            : new XdbText(new(target, ResourceKind.Other, []), new XdbText(pattern, clean.Read(pattern, bytes => bytes)).Write(keepsFolder: false));
        if (text.Root.Name != "Sound")
            throw new InvalidDataException($"To nie jest dźwięk: {pattern!.Path}");
        var written = new ObjectText(text, text.Root);
        if (sound.File.Length > 0)
        {
            var (id, content) = (ModelEdits.CreateId(target), readFile(sound.File));
            added[$"bin/Sounds/{id}"] = content;
            FileImporter.SetRecording(written, id);
        }
        if (sound.Volume is { } volume)
            written.SetValue("VolumeBase", Format(volume));
        added[target] = text.Write(keepsFolder: true);
        return target;
    }

    // Pożyczony ruch

    public IReadOnlyList<KitLoan> FindLoans(string path)
    {
        if (clean.GetFile(path) is not { } file)
            return [];
        return [.. ObjectDesign.FindClips(clean.FindAnimations(file, clean.ReadObject(file)).Where(animation => animation is { IsEffect: false, Effect: null, Field.Link: { File: not null, ObjectId: null } }))
            .Select(animation => new KitLoan(animation.Name, animation.Field.Link!.Path, path))];
    }

    /// <summary>
    /// Klip pasuje do kości po nazwach, a obroty są zapisane względem kości nadrzędnej, więc w pasującym szkielecie działają wprost. Inna długość kości
    /// zmienia tylko ich położenia.
    /// </summary>
    // H5-Render: docs/pseudocode/granny-sampling.md §5
    private (ClipContent Clip, float Scale) Fit(ClipContent clip, KitLoan loan)
    {
        if (SceneReader.TryRead(() => clean.ReadObject(clean.ReadObject(clean.GetFile(loan.Model)!).Find("Skeleton"))?.ContentFile) is not { } file)
            return (clip, 1);
        var from = clean.Read(file, GrannyReader.ReadSkeleton).Bones.DistinctBy(bone => bone.Name).ToDictionary(bone => bone.Name);
        var ratios = new Dictionary<string, float>();
        foreach (var bone in skeleton!.Bones)
            if (from.TryGetValue(bone.Name, out var other) && other.Rest.Position.Length() is > 1e-3f and var length && bone.Rest.Position.Length() / length is > 0 and var ratio && Math.Abs(ratio - 1) > SameLength)
                ratios[bone.Name] = ratio;
        var scale = new BoneMatch(new("", [.. from.Values]), skeleton).Scale;
        return ratios.Count == 0 ? (clip, 1) : (clip with
        {
            Tracks = [.. clip.Tracks.Select(track => ratios.TryGetValue(track.Bone, out var ratio) ? track with { Position = track.Position with { Points = [.. track.Position.Points.Select(value => value * ratio)] } } : track)],
        }, Math.Abs(scale - 1) > SameLength ? scale : 1);
    }

    // Zapis

    /// <summary>Animacje, które zmieni ten wygląd. Jedna animacja może mieć w grze kilka nazw.</summary>
    private IReadOnlyList<ModelAnimation> FindChanged(IReadOnlyList<ModelAnimation> animations, KitLook look, bool hasEffects) =>
        [.. ObjectDesign.FindClips(animations).Where(animation => IsUsable(animation) && (hasEffects || !look.FindMove(animation.Key).IsOriginal))];

    /// <summary>Animacje jednostki na mapie, gdy ma tam model z tym samym szkieletem.</summary>
    private IEnumerable<(ResourceFile File, IReadOnlyList<ModelAnimation> Animations)> FindMapAnimations() => units.Found.Maps.Where(map => map.Fit != KitMapFit.OtherBones)
        .Select(map => clean.GetFile(map.File.Path)!).Select(file => (file, clean.FindAnimations(file, clean.ReadObject(file))));

    /// <summary>Pliki innych jednostek, które mają te same animacje.</summary>
    public IReadOnlyList<string> FindSharers(ModelKit kit, KitLook look, bool hasEffects)
    {
        var changed = FindChanged(Animations, look, hasEffects).Concat(kit.IsOnMap ? FindMapAnimations().SelectMany(map => FindChanged(map.Animations, look, hasEffects)) : []);
        var (done, result) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new SortedSet<string>(StringComparer.OrdinalIgnoreCase));
        var waiting = new Queue<ResourceFile>(changed.Select(animation => animation.Field.Link?.File).OfType<ResourceFile>());
        while (waiting.TryDequeue(out var file))
            if (done.Add(file.Path))
                foreach (var user in game.GetFile(file.Path) is { } known ? game.GetUsers(known) : [])
                    if (user.ObjectType == "AnimSet")
                        waiting.Enqueue(user);
                    else if (!IsOwn(user))
                        result.Add(user.Path);
        return [.. result];
    }

    private bool IsOwn(ResourceFile file) => file.Path.StartsWith(ModelEdits.ProgramFolder, StringComparison.OrdinalIgnoreCase) || units.IsOwn(file.Path)
        || SceneReader.TryRead(() => clean.GetFile(file.Path) is { } known ? clean.ReadObject(known) : null) is { } source
            && (source.Type is "Character" or "CharacterView" ? source.Find("Model") : ObjectLook.Find(clean, source)?.Model)?.Link?.File is { } shown && shown.Path.Equals(model.Path, StringComparison.OrdinalIgnoreCase);

    /// <summary>Dokłada do modelu zmienione animacje.</summary>
    public ModelImport AddTo(ModelImport import, ModelKit kit, KitLook look, IReadOnlyList<PlacedEffect> effects)
    {
        if (effects.Count == 0 && look.Moves.Count == 0 || skeleton is null)
            return import;
        var sharers = FindSharers(kit, look, effects.Count > 0);
        var library = clean.WithFiles(import.Files);
        var added = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var old = ModelExchange.FindAdded(game);
        var edits = new ModelEdits(library, model);
        AddAll(model, Animations);
        if (kit.IsOnMap)
            foreach (var (file, animations) in FindMapAnimations())
                AddAll(file, animations);
        foreach (var (path, content) in edits.Write())
            added[path] = content;
        ImportNote[] notes = [.. import.Notes, .. FindProblems(effects).Select(text => new ImportNote(text, false))];
        if (added.Count == 0)
            return import with { Notes = notes };
        var files = import.Files.Concat(added.Where(file => !import.Files.ContainsKey(file.Key))).ToDictionary(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, content) in added)
            files[path] = content;
        return import with
        {
            Library = ((ResourceLibrary)import.Library).WithFiles(added),
            Files = files,
            Notes = notes,
            Users = kit.Reach != KitReach.Everywhere ? import.Users : [.. import.Users.Concat(sharers).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
            IsInGame = files.All(file => ModelExchange.IsSame(game, file.Key, file.Value)),
        };

        void AddAll(ResourceFile owner, IReadOnlyList<ModelAnimation> animations)
        {
            var changes = new Dictionary<string, ClipChange>(StringComparer.OrdinalIgnoreCase);
            foreach (var animation in FindChanged(animations, look, effects.Count > 0))
            {
                var fields = CreateFields(animation, look.FindMove(animation.Key), effects, added, names);
                if (sharers.Count > 0 && kit.Reach != KitReach.Everywhere)
                    changes[animation.Key] = new(animation.Name, (text, node) => Write(new(text, node), fields));
                else if (done.Add(animation.Key)) // Mapa i bitwa mogą mieć wspólny zestaw.
                    Write(edits.Find(animation.Field), fields);
            }
            if (changes.Count == 0)
                return;
            // Opis z mapy mógł już dostać nowy model, a postać jest wspólna dla bitwy i mapy.
            var copier = new ObjectCopier(library.WithFiles(added), changes, old);
            copier.Copy(library.GetFile(owner.Path)!);
            foreach (var (path, content) in copier.Files)
                added[path] = content;
        }
    }

    private static void Write(ObjectText clip, IReadOnlyDictionary<string, string> fields)
    {
        foreach (var (name, element) in fields)
            if (element.Length > 0 || clip.Find(name) is not null)
                clip.Set(name, element);
    }

    /// <summary>Nowe pola obiektu BasicSkelAnim. Puste oznacza pole, którego ma nie być.</summary>
    /// <param name="added">Dostaje pliki, do których prowadzą te pola.</param>
    private Dictionary<string, string> CreateFields(ModelAnimation animation, KitMove move, IReadOnlyList<PlacedEffect> effects, Dictionary<string, byte[]> added, HashSet<string> names)
    {
        var fields = new Dictionary<string, string>();
        var source = clean.ReadObject(animation.Field) ?? throw new InvalidDataException($"Gra nie ma animacji {animation.Name}.");
        var name = FindFreeName(ModelEdits.Clean(animation.Name.Split(',')[0]), names);
        var content = Open(animation, move.Loan);
        if (move.Loan is { } loan)
        {
            foreach (var field in source.Fields)
                fields[field.Name] = "";
            var file = FindLoan(loan);
            var text = new XdbText(file, new XdbText(file, clean.Read(file, bytes => bytes)).Write(keepsFolder: false));
            foreach (var child in text.Root.Children)
                // Gra szuka obiektu zapisanego w środku po identyfikatorze, więc kopia musi mieć własny.
                fields[child.Name] = InlineId().Replace(text.Copy(child), match => $"id=\"item_{ModelEdits.CreateId($"{model.Path}|{name}|{match.Groups[1].Value}")}\"");
            source = clean.ReadObject(file);
            var original = Open(loan).Clip;
            var (fitted, scale) = Fit(original, loan);
            // Ruch, który pasuje bez zmian, zostaje w pliku gry.
            if (!ReferenceEquals(fitted, original))
            {
                var id = ModelEdits.CreateId($"{model.Path}|Animations|{name}");
                added[$"bin/Animations/{id}"] = GrannyWriter.WriteClip(clean.Read(source.ContentFile!, bytes => bytes), fitted, skeleton!.Bones[0].Name);
                fields["uid"] = $"<uid>{id}</uid>";
                if (scale != 1 && content.MovementSpeed != 0)
                    fields["MovementSpeed"] = $"<MovementSpeed>{Format(content.MovementSpeed)}</MovementSpeed>";
            }
        }
        if (move.Sound is { } sound)
            fields["Sound"] = sound.IsSilent ? "<Sound/>" : ObjectText.CreateLink("Sound", CreateSound(sound, source, name, added), "Sound");
        if (move.Speed != 1)
            fields["SpeedFactor"] = $"<SpeedFactor>{Format(content.SpeedFactor * move.Speed)}</SpeedFactor>";
        var own = FindEffectParts(source, move.Loan is not null);
        var parts = CreateParts(effects, IsLooped(animation.Name), content.Clip.Duration / Math.Max(1e-3f, content.SpeedFactor * move.Speed)).Select(item => item.Part).ToArray();
        // Bez nowych klocków animacja zostaje przy swoim efekcie, chyba że pożyczony trzyma się kości, której tu nie ma.
        if (parts.Length > 0 || move.Loan is not null && own.Count != FindEffectParts(source, isLoaned: false).Count)
        {
            var path = $"{ModelEdits.FolderOf(model.Path)}/{name}.(Effect).xdb";
            if (own.Count + parts.Length > 0)
                added[path] = new EffectWriter(clean, path).Write([.. own, .. parts], SceneReader.TryRead(() => clean.ReadObject(source.Find("Effect"))));
            fields["Effect"] = own.Count + parts.Length == 0 ? "<Effect/>" : ObjectText.CreateLink("Effect", path, "Effect");
        }
        return fields;
    }

    private AnimationContent Open(KitLoan loan) => new AnimationReader(clean).Read(new(loan.Name, "", new("", loan.File, []) { Object = clean.ReadObject(FindLoan(loan)) }), []);

    private static string FindFreeName(string name, HashSet<string> used)
    {
        var free = name;
        for (var number = 2; !used.Add(free); number++)
            free = $"{name}_{number}";
        return free;
    }

    [GeneratedRegex("\\bid=\"([^\"]*)\"")]
    private static partial Regex InlineId();
}
