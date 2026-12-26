using System.Numerics;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Składa efekt z nagrań i obrazków. Zbiera przy tym to, czego podgląd nie pokaże tak, jak gra.</summary>
// H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B766D0
internal sealed class EffectReader(ResourceLibrary library)
{
    // SEffect bez pola Duration i najkrótszy przebieg, który ma sens na pasku odtwarzania.
    private const float MissingDuration = 2.5f, MinDuration = 0.1f;

    private readonly Dictionary<string, EffectPicture?> _pictures = new(StringComparer.OrdinalIgnoreCase);

    // Efekt często używa jednego modelu kilka razy.
    private readonly Dictionary<string, (ModelContent? Model, ClipContent? Clip, float Speed)> _models = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _problems = [];

    public IEnumerable<string> Problems => _problems;

    /// <param name="field">Pole Effect animacji.</param>
    public EffectContent? Read(ResourceField? field)
    {
        if (!IsSet(field))
            return null;
        if (TryRead(field) is { } effect)
            return Compose(ReadParts(effect));
        _problems.Add("Nie odczytano efektu tej animacji.");
        return null;
    }

    public EffectContent? Read(IReadOnlyList<EffectPart> parts) => parts.Count == 0 ? null : Compose(parts);

    /// <summary>Zbiera w jeden wiele efektów, z których każdy ma swoje miejsce na scenie.</summary>
    public EffectContent ReadPlaced(IReadOnlyList<(ResourceField Effect, Matrix4x4 Place)> effects)
    {
        var parts = new List<EffectPart>();
        foreach (var (field, place) in effects)
            if (TryRead(field) is { } effect)
                parts.AddRange(ReadParts(effect).Select(part => part with { Place = part.Place with { Origin = place, Bone = "" } }));
            else
                _problems.Add($"Nie odczytano efektu: {FileOf(field)}.");
        return Compose(parts);
    }

    /// <summary>Efekt, który ma sam obiekt, a nie jego ruch. Kości gra przy nim pomija.</summary>
    // H5-Render: docs/pseudocode/attachments.md §5, VA 00B19B70
    public EffectContent? ReadPlaced(ResourceField? field) => IsSet(field) ? ReadPlaced([(field!, Matrix4x4.Identity)]) : null;

    /// <summary>Czy obiekt gra sam, bez postaci. Egzemplarz modelu nie, bo pokazuje się go jak zwykły model.</summary>
    public static bool HasStage(ResourceObject source) => source.Type is "Effect" or "ParticleInstance" or "LightInstance";

    /// <summary>Pusta scena dla efektu otwartego osobno. Jej pudełko mówi kamerze, gdzie patrzeć.</summary>
    public ModelContent ReadStage(ResourceObject source, string name)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var part in ReadBlocks(source, name)?.Parts ?? [])
            if (FindBox(part) is var (center, half))
            {
                // Kości tu nie ma, więc liczy się tylko miejsce klocka.
                var place = part.Place;
                center = Vector3.Transform(center * place.Scale, place.Rotation) + place.Position;
                half = (place.Rotation == Quaternion.Identity ? half : new(half.Length())) * place.Scale;
                (min, max) = (Vector3.Min(min, center - half), Vector3.Max(max, center + half));
            }
        return min.X <= max.X ? new(name, [], min, max, []) : new(name, [], new(-1), new(1), []);
    }

    /// <summary>Cały przebieg efektu otwartego osobno: pusty klip o długości efektu.</summary>
    public AnimationContent ReadAlone(ResourceObject source)
    {
        var parts = ReadBlocks(source, "")?.Parts ?? [];
        // Bez postaci gra pomija kości. H5-Render: docs/pseudocode/attachments.md §5
        if (parts.Any(part => part.Place.Bone.Length > 0))
            _problems.Add("W grze części tego efektu trzymają się kości postaci. Tutaj postaci nie ma, więc są tam, gdzie efekt.");
        if (parts.Count > 0 && parts.All(part => part.Kind == EffectPartKind.Light))
            _problems.Add("To samo światło. Widać je dopiero na modelu, na przykład w projektancie.");
        var effect = Compose(parts);
        var ends = effect.Emitters.Select(item => FindEnd(item.Timing, item.Recording.Duration))
            .Concat(effect.Lights.Select(item => FindEnd(item.Timing, item.Recording.End)))
            .Concat(effect.Models.Select(item => item.Clip is { } clip ? FindEnd(item.Timing, clip.Duration) : 0))
            .Where(end => float.IsFinite(end) && end > 0).ToArray();
        var duration = ends.Length > 0 ? ends.Max() : source.Number("Duration", MissingDuration);
        return new(new("", Math.Max(duration, MinDuration), 0, [], [], []), 1, 0, [.. _problems]) { Effect = effect };

        // Z efektu bez końca wystarczy jeden obieg, bo następne grają dalej razem z zegarem.
        static float FindEnd(EffectTiming timing, float duration) =>
            (timing.IsEndless ? timing with { CycleCount = 1, Offset = 0 } : timing).FindEnd(timing is { IsEndless: true, EndCycle: > 0 } ? timing.EndCycle : duration);
    }

    public EffectBlocks? ReadBlocks(ResourceObject source, string name)
    {
        if (source.Type == "BasicSkelAnim")
        {
            var field = source.Find("Effect");
            if (!IsSet(field))
                return null;
            if (TryRead(field) is not { } effect)
                return new(name, [], [$"Nie odczytano efektu animacji {name}."]);
            (source, name) = (effect, field?.Link?.File?.ShortName ?? name);
        }
        IReadOnlyList<EffectPart>? parts = source.Type switch
        {
            "Effect" => ReadParts(source),
            "ParticleInstance" => [CreatePart(EffectPartKind.Particles, source, name)],
            "LightInstance" => [CreatePart(EffectPartKind.Light, source, name)],
            "ModelInstance" => [CreatePart(EffectPartKind.Model, source, name)],
            _ => null,
        };
        return parts is null ? null : new(name, parts, [.. _problems]);
    }

    /// <summary>Obrazki kropel. Zostają w swoich kolorach bez względu na światło.</summary>
    // H5-Render: docs/pseudocode/rain.md §1 i §2, VA 00B77810 i 004748C0
    public IReadOnlyList<EffectPicture?> ReadRain(ResourceObject source)
    {
        const int count = 4;
        return [.. source.Items("Textures").Take(count).Select(ReadPicture).Select(picture => picture is null ? null : picture with { TakesLightColor = false })];
    }

    private EffectContent Compose(IReadOnlyList<EffectPart> parts)
    {
        return new([.. parts.Where(part => part.Kind == EffectPartKind.Particles).Select(ReadEmitter).OfType<ParticleEmitter>()],
            [.. parts.Where(part => part.Kind == EffectPartKind.Light).Select(ReadLight).OfType<EffectLight>()])
        {
            Models = [.. parts.Where(part => part.Kind == EffectPartKind.Model).Select(ReadModel).OfType<EffectModel>()],
        };
    }

    private IReadOnlyList<EffectPart> ReadParts(ResourceObject effect)
    {
        return [.. Find("Instances", EffectPartKind.Particles, "Cząsteczki"), .. Find("Lights", EffectPartKind.Light, "Światło"), .. Find("Models", EffectPartKind.Model, "Model")];

        IEnumerable<EffectPart> Find(string list, EffectPartKind kind, string unnamed)
        {
            foreach (var (index, field) in effect.Items(list).Index())
            {
                if (!IsSet(field))
                    continue;
                if (TryRead(field) is { } source)
                    yield return CreatePart(kind, source, field.Link?.File?.ShortName ?? $"{unnamed} {index + 1}");
                else
                    _problems.Add($"Nie odczytano części efektu: {FileOf(field)}.");
            }
        }
    }

    private static EffectPart CreatePart(EffectPartKind kind, ResourceObject source, string name)
    {
        // Światło ma tylko numer kości. W pozostałych nazwa wygrywa z numerem.
        var bone = kind == EffectPartKind.Light ? "" : source.Text("GlueToNamedBone");
        return new(kind, name, source, new(source.Vector("Position"), source.Rotation("Rotation"), source.Number("Scale", 1), bone.Length > 0 ? bone : NumberedBone(source)),
            source.Number("Speed", 1));
    }

    private ParticleEmitter? ReadEmitter(EffectPart part)
    {
        var source = part.Source;
        if (!IsSet(source.Find("Particle")))
            return null;
        if (TryRead(source.Find("Particle")) is not { } particle || TryRead(particle, EffectRecordings.ReadParticles) is not { } recording)
        {
            // W grze jest też plik cząsteczek wypełniony samymi zerami.
            _problems.Add(TryRead(source.Find("Particle"))?.ContentFile is { } file && TryRead(() => library.Read(file, bytes => bytes)) is { } content && content.All(value => value == 0)
                ? $"Gra nie ma danych cząsteczek efektu, bo plik ma same zera: {file.Path}." : $"Nie odczytano cząsteczek efektu: {FileOf(source.Find("Particle"))}.");
            return null;
        }
        return new(part.Place, ReadTiming(part), recording, [.. source.Items("Textures").Select(ReadPicture)], source.Pair("Pivot"),
            source.Flag("LeaveParticlesWhereStarted"), source.Number("Priority"))
        {
            WrapSize = particle.Pair("WrapSize"),
            // H5-Render: docs/pseudocode/shadows.md §6, VA 00B72880 i 00B76A23
            Shadow = !source.Flag("DoesCastShadow") ? ParticleShadow.None : source.Text("Static") is "" or "P_STATIC" ? ParticleShadow.Shape : ParticleShadow.Square,
        };
    }

    private EffectLight? ReadLight(EffectPart part)
    {
        var field = part.Source.Find("Light");
        if (!IsSet(field))
            return null;
        if (TryRead(field) is { } light && TryRead(light, EffectRecordings.ReadLight) is { } recording)
            return new(part.Place, ReadTiming(part), recording);
        _problems.Add($"Nie odczytano światła efektu: {FileOf(field)}.");
        return null;
    }

    // H5-Render: docs/pseudocode/render.md §6 i docs/engine/13a-effect-functions.md §1, VA 00B766D0
    private EffectModel? ReadModel(EffectPart part)
    {
        var (source, field, animation) = (part.Source, part.Source.Find("Model"), part.Source.Find("SkelAnim"));
        if (!IsSet(field))
            return null;
        var key = field?.Link is { } link ? $"{link.Path}#{link.ObjectId}|{animation?.Link?.Path}#{animation?.Link?.ObjectId ?? animation?.Object?.Id}" : "";
        if (key.Length == 0 || !_models.TryGetValue(key, out var found))
        {
            found = (TryRead(() => new ModelReader(library).Read(FileOf(field), source, allowsEmpty: true)), null, 1);
            if (found.Model is not { } model)
                _problems.Add($"Nie odczytano modelu efektu: {FileOf(field)}.");
            else
            {
                _problems.UnionWith(model.Problems);
                // H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B77126
                if (model.Skeleton is null && IsSet(animation) && TryRead(field)?.Find("Skeleton") is var skeleton && IsSet(skeleton))
                    _problems.Add($"Model {FileOf(field)} w efekcie ma się ruszać, a nie odczytano jego szkieletu. W grze cały efekt wtedy znika.");
                if (model.Skeleton is not null && IsSet(animation))
                {
                    // Zakładamy, że SpeedFactor przyspiesza klip także tutaj, bo efekt podaje prędkość z obiektu animacji.
                    if (TryRead(animation) is { } motion && TryRead(motion, GrannyReader.ReadClip) is { } clip)
                    {
                        (found.Clip, found.Speed) = (clip, motion.Number("SpeedFactor", 1));
                        // Klip z samym kryciem części kości nie potrzebuje.
                        if (clip is { Tracks.Count: > 0, Numbers.Count: 0 } && !clip.Tracks.Select(track => track.Bone).Intersect(model.Skeleton.Bones.Select(bone => bone.Name)).Any())
                            _problems.Add($"Ruch {FileOf(animation)} nie porusza żadnej kości modelu {FileOf(field)} w efekcie.");
                    }
                    else
                        _problems.Add($"Nie odczytano ruchu modelu efektu: {FileOf(animation)}. Gra może przez to odrzucić cały efekt.");
                }
            }
            if (key.Length > 0)
                _models.Add(key, found);
        }
        return found.Model is null ? null
            : new(part.Place, new(found.Speed, source.Number("Offset"), 0, (int)source.Number("CycleCount")), found.Model, found.Clip);
    }

    /// <summary>Pudełko wokół klocka, żeby kamera pokazała go z bliska. Pojedyncze iskry daleko od reszty się nie liczą.</summary>
    private (Vector3 Center, Vector3 Half)? FindBox(EffectPart part)
    {
        if (part.Kind == EffectPartKind.Model && TryRead(part.Source.Find("Model")) is { } model && TryRead(model.Find("Geometry")) is { } geometry)
            return (geometry.Vector("Center"), geometry.Vector("Size") / 2);
        if (part.Kind != EffectPartKind.Particles || TryRead(part.Source.Find("Particle")) is not { } particle
            || TryRead(particle, EffectRecordings.ReadParticles) is not { Particles.Count: > 0 } recording)
            return null;

        Vector3[] positions = [.. recording.Particles.SelectMany(item => item.Position.Values)];
        float[] sizes = [.. recording.Particles.SelectMany(item => item.Size.Values).Select(size => Math.Max(size.X, size.Y))];
        var (from, to) = (Pick(0.05f), Pick(0.95f));
        return ((from + to) / 2, (to - from) / 2 + new Vector3(At(sizes, 0.5f) / 2));

        Vector3 Pick(float share) => new(At([.. positions.Select(item => item.X)], share), At([.. positions.Select(item => item.Y)], share),
            At([.. positions.Select(item => item.Z)], share));

        static float At(float[] values, float share)
        {
            Array.Sort(values);
            return values[(int)((values.Length - 1) * share)];
        }
    }

    // H5-Render: docs/pseudocode/attachments.md, VA 00895140
    private static string NumberedBone(ResourceObject source) => (int)source.Number("GlueToBone") is var number && number != 0 ? $"Effect{number}" : "";

    internal static EffectTiming ReadTiming(EffectPart part) =>
        new(part.Speed, part.Source.Number("Offset"), part.Source.Number("EndCycle"), (int)part.Source.Number("CycleCount", 1));

    private EffectPicture? ReadPicture(ResourceField field)
    {
        if (!IsSet(field))
            return null;
        var key = field.Link is { } link ? $"{link.Path}#{link.ObjectId}" : "";
        if (key.Length > 0 && _pictures.TryGetValue(key, out var known))
            return known;
        EffectPicture? picture = null;
        if (TryRead(field) is { } source && TryRead(source, file => DdsReader.Read(file, int.MaxValue).Image) is { } image)
        {
            ClearBorder(image);
            picture = new(new([image], false, false), source.Text("ConversionType") == "CONVERT_TRANSPARENT");
        }
        else
            _problems.Add($"Nie odczytano obrazka efektu: {FileOf(field)}.");
        if (key.Length > 0)
            _pictures.Add(key, picture);
        return picture;
    }

    // Gra trzyma obrazki cząsteczek na wspólnej stronie, bez mniejszych poziomów, i zeruje brzeg każdego z nich.
    // H5-Render: docs/pseudocode/texture-sizes.md §3, VA 00C30F20
    private static void ClearBorder(TextureImage image)
    {
        for (var y = 0; y < image.Height; y++)
        {
            var row = image.Pixels.AsSpan(y * image.Width * 4, image.Width * 4);
            if (y == 0 || y == image.Height - 1)
                row.Clear();
            row[..4].Clear();
            row[^4..].Clear();
        }
    }

    private static bool IsSet(ResourceField? field) => field is { Object: not null } or { Link: not null };

    private static string FileOf(ResourceField? field) => field?.Link is { Path: var path } ? path[(path.LastIndexOf('/') + 1)..] : "bez nazwy";

    private ResourceObject? TryRead(ResourceField? field) => TryRead(() => library.ReadObject(field));

    private T? TryRead<T>(ResourceObject source, Func<byte[], T> read) where T : class =>
        source.ContentFile is { } file ? TryRead(() => library.Read(file, read)) : null;

    // Brak i uszkodzenie wyglądają tak samo: zgłasza je ten, kto pyta.
    private static T? TryRead<T>(Func<T?> read) where T : class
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
