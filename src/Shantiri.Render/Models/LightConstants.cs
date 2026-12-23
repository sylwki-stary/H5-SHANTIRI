using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Światło w postaci, której używają wzory gry: kolory są nadwyżką ponad kolor ściany ustawionej bokiem.</summary>
// H5-Render: docs/engine/12-light.md §2, VA 00B77910; kierunek VA 00B72270
internal sealed record LightConstants(Vector3 ToSun, Vector3 Ambient, Vector3 Light, Vector3 Shade, Vector3 IncidentShadow, Vector3 Gloss)
{
    public static LightConstants Create(SceneLight light)
    {
        var (pitchSin, pitchCos) = MathF.SinCos(light.Pitch * MathF.PI / 180);
        var (yawSin, yawCos) = MathF.SinCos(light.Yaw * MathF.PI / 180);
        var direction = new Vector3(pitchSin * yawCos, pitchSin * yawSin, -pitchCos);
        // Preset bez koloru połysku świeci szaro.
        var gloss = light.Gloss.LengthSquared() < 0.0001f ? new(0.25f) : light.Gloss;
        return new(-direction, light.Ambient, light.Light - light.Ambient, light.Shade - light.Ambient, light.IncidentShadow - light.Ambient, gloss);
    }

    /// <summary>Światło na ścianie odwróconej od słońca.</summary>
    // H5-Render: docs/pseudocode/lighting.md §3, VA 00CF92C0
    public Vector3 Back(ModelMaterial material) => material.Translucency == Vector3.Zero ? Shade : Light * material.Translucency;

    /// <summary>Udział odblasku tępego, średniego i ostrego.</summary>
    // H5-Render: docs/pseudocode/shaders.md §4, VA 00897535
    public static Vector3 GlossWeights(float specFactor) => specFactor switch
    {
        <= 8 => Vector3.UnitX,
        < 16 => new(1 - (specFactor - 8) / 8, (specFactor - 8) / 8, 0),
        < 32 => new(0, 1 - (specFactor - 16) / 16, (specFactor - 16) / 16),
        _ => Vector3.UnitZ,
    };
}
