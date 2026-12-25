using System.Numerics;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta światło sceny z obiektu AmbientLight.</summary>
internal static class LightReader
{
    // Tyle ma pole ShadowPitch, gdy cienie padają w tę samą stronę co światło.
    private const float NoShadowPitch = 100;

    private static readonly string[] Faces = ["PositiveX", "PositiveY", "PositiveZ", "NegativeX", "NegativeY", "NegativeZ"];

    // H5-Render: docs/engine/12b-light-details.md, VA 00C7EBD0: dwa czarne kolory gra zamienia po wczytaniu na neutralne.
    // Ta sama funkcja przyciemnia presety bez Whitening, ale baza zawsze to wyłącza argumentem 1 (docs/engine/03-database.md, VA 00C6C450).
    public static SceneLight Read(ResourceLibrary library, string name, ResourceObject source)
    {
        if (source.Type != "AmbientLight")
            throw new InvalidDataException("Ten plik nie zawiera światła.");
        var (environment, problem) = ReadEnvironment(library, source.Find("Sky"));
        var shadowPitch = source.Number("ShadowPitch", NoShadowPitch);
        return new(name, source.Vector("LightColor"), source.Vector("AmbientColor"), source.Vector("ShadeColor"), source.Vector("IncidentShadowColor"),
            source.Vector("GlossColor"), source.Number("Pitch"), source.Number("Yaw"))
        {
            Particles = NotBlack("ParticlesColor", 0.25f),
            PointLights = NotBlack("DymanicLightsModifications", 1),
            // H5-Render: docs/pseudocode/lighting.md §1, VA 00B780DC i 00B78352
            ShadowDirection = shadowPitch == NoShadowPitch ? null : (shadowPitch, source.Number("ShadowYaw", NoShadowPitch)),
            MaxShadowHeight = source.Number("MaxShadowHeight") is var height && height != 0 ? height : 20,
            Environment = environment,
            Fog = ReadFog(library, source.Find("DistanceFog")),
            SkyDome = ReadSkyDome(library, source.Find("SkyDome")),
            SunFlares = ReadSunFlares(library, source),
            // CloudSize, CloudDir i CloudSpeed nie zmieniają obrazu: gra bierze wtedy wielkość i ruch chmur ze stałych.
            // H5-Render: index/historical_reports/SHANTIRI_NATIVE_DEEP_04_2026-12-11.md §8, VA 00C46180
            Clouds = source.Find("CloudTex") is { } clouds && SceneReader.IsSet(clouds) ? ModelReader.ReadTexture(library, clouds) : null,
            Rain = ReadRain(library, source.Find("Rain")),
            Problem = problem,
        };

        Vector3 NotBlack(string field, float neutral) => source.Vector(field) is var color && color != Vector3.Zero ? color : new(neutral);
    }

    // H5-Render: docs/engine/05-ndb-classes.md (SDistanceFog); docs/pseudocode/particle-shading.md §3, VA 009ADD40
    private static SceneFog? ReadFog(ResourceLibrary library, ResourceField? field) => TryRead(library, field) is { } fog
        ? new(fog.Find("Color") is null ? new(0.768627f, 0.666667f, 0.368627f) : fog.Vector("Color"),
            fog.Number("MinDist"), fog.Number("MaxDist", 300), fog.Number("MinZDis", -10000), fog.Number("MaxZDis", -10001))
        {
            Panorama = ReadPanorama(library, fog.Find("ColorTexture")),
        }
        : null;

    // Z obrazka w innym formacie gra nie korzysta. H5-Render: docs/pseudocode/particle-shading.md §3, VA 00B732E0
    private static TextureImage? ReadPanorama(ResourceLibrary library, ResourceField? field) =>
        TryRead(library, field) is { } source && source.Text("Format") == "TF_8888" ? ModelReader.ReadTexture(library, field!)?.Levels[0] : null;

    // H5-Render: docs/engine/14b-terrain-helpers.md §5, VA 00B24D50
    private static ModelContent? ReadSkyDome(ResourceLibrary library, ResourceField? field)
    {
        try
        {
            return TryRead(library, field) is { } model && new ModelReader(library).Read("SkyDome", model) is { } dome
                ? dome with { Parts = [.. dome.Parts.Select(part => part with { Material = part.Material with { CastsShadow = false } })] } : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    // H5-Render: docs/pseudocode/glow-flares.md §4, VA 00B78574
    private static SunFlares? ReadSunFlares(ResourceLibrary library, ResourceObject light)
    {
        if (TryRead(library, light.Find("SunFlares")) is not { } source)
            return null;
        return new(light.Number("SunFlarePitch"), light.Number("SunFlareYaw"),
        [
            .. from item in source.Items("Flares")
               let flare = new ResourceObject("Flare", default, null, item.Fields)
               let texture = ReadTexture(flare, "Texture")
               where texture is not null
               select new SunFlare(texture, flare.Number("Distance"), flare.Number("Scale"), flare.Flag("Fade")),
        ], ReadTexture(source, "OverBright"));

        ModelTexture? ReadTexture(ResourceObject owner, string name) =>
            owner.Find(name) is { } field && SceneReader.IsSet(field) ? ModelReader.ReadTexture(library, field) : null;
    }

    // Ze wskazanych cząsteczek deszcz bierze tylko cztery obrazki, ale bez pliku nagrania nie pada.
    // H5-Render: docs/pseudocode/rain.md §1, VA 00B77810
    private static IReadOnlyList<EffectPicture?> ReadRain(ResourceLibrary library, ResourceField? field) =>
        TryRead(library, field) is { } rain && SceneReader.IsSet(rain.Find("Particle")) ? new EffectReader(library).ReadRain(rain) : [];

    private static ResourceObject? TryRead(ResourceLibrary library, ResourceField? field)
    {
        try
        {
            return library.ReadObject(field);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    // Badania nie podają, skąd gra bierze otoczenie lustra. Zakładamy pole Sky, bo to jedyna kostka w opisie światła, a jej ściany leżą w grze
    // w katalogu RefMaps. Wymagamy wszystkich sześciu ścian tej samej wielkości: gra pokazuje bez nich wzór zastępczy.
    // H5-Render: docs/engine/09c-textures-detail.md §3, VA 00A9E360; docs/engine/05-ndb-classes.md (SCubeTexture, SAmbientLight)
    private static (IReadOnlyList<ModelTexture> Faces, string Problem) ReadEnvironment(ResourceLibrary library, ResourceField? field)
    {
        if (field is not { Link: not null } and not { Object: not null })
            return ([], "");
        try
        {
            if (library.ReadObject(field) is { Type: "CubeTexture" } cube)
            {
                var faces = Faces.Select(cube.Find).OfType<ResourceField>().Select(face => ModelReader.ReadTexture(library, face)).OfType<ModelTexture>().ToArray();
                if (faces.Length == Faces.Length && faces[0].Levels[0].Width == faces[0].Levels[0].Height
                    && faces.All(face => face.Levels.Select(level => (level.Width, level.Height)).SequenceEqual(faces[0].Levels.Select(level => (level.Width, level.Height)))))
                    return (faces, "");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Zgłasza to wiersz niżej.
        }
        return ([], "Nie odczytano obrazu otoczenia z tego światła, więc lustra nic nie odbijają.");
    }
}
