using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta światło sceny z obiektu AmbientLight.</summary>
internal static class LightReader
{
    // H5-Render: docs/engine/12b-light-details.md, VA 00C7EBD0: dwa czarne kolory gra zamienia po wczytaniu na neutralne.
    // Ta sama funkcja przyciemnia presety bez Whitening, ale baza zawsze to wyłącza argumentem 1 (docs/engine/03-database.md, VA 00C6C450).
    public static SceneLight Read(string name, ResourceObject source)
    {
        if (source.Type != "AmbientLight")
            throw new InvalidDataException("Ten plik nie zawiera światła.");
        return new(name, source.Vector("LightColor"), source.Vector("AmbientColor"), source.Vector("ShadeColor"), source.Vector("IncidentShadowColor"),
            source.Vector("GlossColor"), source.Number("Pitch"), source.Number("Yaw"))
        {
            Particles = NotBlack("ParticlesColor", 0.25f),
            PointLights = NotBlack("DymanicLightsModifications", 1),
        };

        Vector3 NotBlack(string field, float neutral) => source.Vector(field) is var color && color != Vector3.Zero ? color : new(neutral);
    }
}
