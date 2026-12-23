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

    public EffectContent? Read(ResourceField? field)
    {
        if (!IsSet(field))
            return null;
        if (TryRead(field) is not { } effect)
        {
            _problems.Add("Nie odczytano efektu tej animacji.");
            return null;
        }
        if (effect.Items("Models").Any(IsSet))
            _problems.Add("Podgląd nie pokazuje jeszcze modeli, które są częścią efektu.");
        if (effect.Items("Lights").Count > EffectContent.MaxLights)
            _problems.Add($"Efekt ma więcej niż {EffectContent.MaxLights} świateł, więc części z nich nie widać.");
        return new([.. effect.Items("Instances").Select(ReadEmitter).OfType<ParticleEmitter>()], [.. effect.Items("Lights").Select(ReadLight).OfType<EffectLight>()]);
    }

    private ParticleEmitter? ReadEmitter(ResourceField field)
    {
        if (!IsSet(field))
            return null;
        if (TryRead(field) is not { } source)
        {
            _problems.Add("Nie odczytano części efektu.");
            return null;
        }
        if (!IsSet(source.Find("Particle")))
            return null;
        if (TryRead(source.Find("Particle")) is not { } particle || TryRead(particle, EffectRecordings.ReadParticles) is not { } recording)
        {
            _problems.Add($"Nie odczytano cząsteczek efektu: {NameOf(source.Find("Particle"))}.");
            return null;
        }
        if (particle.Pair("WrapSize").X != 0)
            _problems.Add($"W grze cząsteczki wypełniają całą okolicę kamery, a tu są w jednym miejscu: {NameOf(source.Find("Particle"))}.");

        var bone = source.Text("GlueToNamedBone");
        return new(ReadPlace(source, bone.Length > 0 ? bone : NumberedBone(source)), ReadTiming(source), recording,
            [.. source.Items("Textures").Select(ReadPicture)], source.Pair("Pivot"), source.Flag("LeaveParticlesWhereStarted"), source.Number("Priority"));
    }

    private EffectLight? ReadLight(ResourceField field)
    {
        if (!IsSet(field))
            return null;
        if (TryRead(field) is { } source)
        {
            if (!IsSet(source.Find("Light")))
                return null;
            if (TryRead(source.Find("Light")) is { } light && TryRead(light, EffectRecordings.ReadLight) is { } recording)
                return new(ReadPlace(source, NumberedBone(source)), ReadTiming(source), recording);
        }
        _problems.Add("Nie odczytano światła efektu.");
        return null;
    }

    private static EffectPlace ReadPlace(ResourceObject source, string bone) =>
        new(source.Vector("Position"), source.Rotation("Rotation"), source.Number("Scale", 1), bone);

    // H5-Render: docs/pseudocode/attachments.md, VA 00895140
    private static string NumberedBone(ResourceObject source) => (int)source.Number("GlueToBone") is var number && number != 0 ? $"Effect{number}" : "";

    private static EffectTiming ReadTiming(ResourceObject source) =>
        new(source.Number("Speed", 1), source.Number("Offset"), source.Number("EndCycle"), (int)source.Number("CycleCount", 1));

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
            _problems.Add($"Nie odczytano obrazka efektu: {NameOf(field)}.");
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

    private static string NameOf(ResourceField? field) => field?.Link is { Path: var path } ? path[(path.LastIndexOf('/') + 1)..] : "bez nazwy";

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
