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
            Problem = problem,
        };

        Vector3 NotBlack(string field, float neutral) => source.Vector(field) is var color && color != Vector3.Zero ? color : new(neutral);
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
