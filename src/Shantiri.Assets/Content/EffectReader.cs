using System.Numerics;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Składa efekt z nagrań i obrazków. Zbiera przy tym to, czego podgląd nie pokaże tak, jak gra.</summary>
// H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B766D0
internal sealed class EffectReader(ResourceLibrary library)
{
    private readonly Dictionary<string, EffectPicture?> _pictures = new(StringComparer.OrdinalIgnoreCase);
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

    private EffectContent Compose(IReadOnlyList<EffectPart> parts)
    {
        if (parts.Any(part => part.Kind == EffectPartKind.Model))
            _problems.Add("Podgląd nie pokazuje jeszcze modeli, które są częścią efektu.");
        if (parts.Count(part => part.Kind == EffectPartKind.Light) > EffectContent.MaxLights)
            _problems.Add($"Efekt ma więcej niż {EffectContent.MaxLights} świateł, więc części z nich nie widać.");
        return new([.. parts.Where(part => part.Kind == EffectPartKind.Particles).Select(ReadEmitter).OfType<ParticleEmitter>()],
            [.. parts.Where(part => part.Kind == EffectPartKind.Light).Select(ReadLight).OfType<EffectLight>()]);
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
            _problems.Add($"Nie odczytano cząsteczek efektu: {FileOf(source.Find("Particle"))}.");
            return null;
        }
        if (particle.Pair("WrapSize").X != 0)
            _problems.Add($"W grze cząsteczki wypełniają całą okolicę kamery, a tu są w jednym miejscu: {FileOf(source.Find("Particle"))}.");

        return new(part.Place, ReadTiming(part), recording, [.. source.Items("Textures").Select(ReadPicture)], source.Pair("Pivot"),
            source.Flag("LeaveParticlesWhereStarted"), source.Number("Priority"));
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

    // H5-Render: docs/pseudocode/attachments.md, VA 00895140
    private static string NumberedBone(ResourceObject source) => (int)source.Number("GlueToBone") is var number && number != 0 ? $"Effect{number}" : "";

    private static EffectTiming ReadTiming(EffectPart part) =>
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
