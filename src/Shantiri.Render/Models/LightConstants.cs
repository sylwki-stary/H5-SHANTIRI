using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Światło w postaci, której używają wzory gry: kolory są nadwyżką ponad kolor ściany ustawionej bokiem.</summary>
// H5-Render: docs/engine/12-light.md §2, VA 00B77910; kierunek VA 00B72270
internal sealed record LightConstants(Vector3 ToSun, Vector3 Ambient, Vector3 Light, Vector3 Shade, Vector3 IncidentShadow, Vector3 Gloss)
{
    public static LightConstants Create(SceneLight light)
    {
        var direction = FindDirection(light.Pitch, light.Yaw);
        // Preset bez koloru połysku świeci szaro.
        var gloss = light.Gloss.LengthSquared() < 0.0001f ? new(0.25f) : light.Gloss;
        return new(-direction, light.Ambient, light.Light - light.Ambient, light.Shade - light.Ambient, light.IncidentShadow - light.Ambient, gloss);
    }

    /// <summary>Kierunek promieni.</summary>
    // H5-Render: docs/pseudocode/lighting.md §1, VA 00B72270
    public static Vector3 FindDirection(float pitch, float yaw)
    {
        var (pitchSin, pitchCos) = MathF.SinCos(pitch * MathF.PI / 180);
        var (yawSin, yawCos) = MathF.SinCos(yaw * MathF.PI / 180);
        return new(pitchSin * yawCos, pitchSin * yawSin, -pitchCos);
    }

    /// <summary>Światło na ścianie odwróconej od słońca.</summary>
    // H5-Render: docs/pseudocode/lighting.md §3, VA 00CF92C0
    public Vector3 Back(ModelMaterial material) => material.Translucency == Vector3.Zero ? Shade : Light * material.Translucency;

    /// <summary>Położenia świateł efektów, a po nich ich kolory. Niezajęte miejsca są ciemne.</summary>
    /// <param name="factor">Kolor, przez który scena mnoży te światła.</param>
    // H5-Render: docs/pseudocode/lighting.md §2, VA 00CF9060
    public static Vector4[] CreatePoints(IReadOnlyList<PointLight> lights, Vector3 factor)
    {
        var result = new Vector4[EffectContent.MaxLights * 2];
        for (var i = 0; i < lights.Count; i++)
        {
            var color = lights[i].Color * factor;
            result[i] = new(lights[i].Position, 1 / (lights[i].Radius * lights[i].Radius));
            result[EffectContent.MaxLights + i] = new(color * color * color, 0);
        }
        return result;
    }

    /// <summary>Światła, które sięgają części. Gdy jest ich za dużo, zostają najbliższe.</summary>
    /// <param name="hasLightmap">Nieruchome światła sceny są już w gotowym obrazie światła.</param>
    // H5-Render: docs/pseudocode/lighting.md §4 i §9. Granica 16 świateł jest w podglądzie, a nie w grze.
    public static PointLight[] FindLights(IReadOnlyList<PointLight> lights, Vector3 min, Vector3 max, bool hasLightmap)
    {
        if (lights.Count == 0)
            return [];
        return
        [
            .. (from light in lights
                where light.Radius > 0 && !(hasLightmap && light.IsStill)
                let distance = Vector3.Distance(light.Position, Vector3.Clamp(light.Position, min, max)) / light.Radius
                where distance < 1
                orderby distance
                select light).Take(EffectContent.MaxLights),
        ];
    }

    /// <summary>Mgła dla programu karty: czynnik i dodatek dla odległości, a potem dla wysokości.</summary>
    // H5-Render: docs/pseudocode/particle-shading.md §3, VA 009ADD40
    public static Vector4 CreateFog(SceneFog? fog)
    {
        if (fog is null)
            return new(0, 1, 0, 1);
        var (a, b) = (Divide(fog.Far - fog.Near), Divide(fog.FullHeight - fog.ClearHeight));
        return new(-a, a * fog.Far, -b, b * fog.FullHeight);

        static float Divide(float range) => 1 / (range == 0 ? 0.001f : range);
    }

    /// <summary>Światła efektów padają na część ruszaną kośćmi z jednej strony, tak jakby cała była w swoim środku.</summary>
    /// <param name="half">Połowa pudełka wokół części.</param>
    // H5-Render: docs/pseudocode/lighting.md §4, VA 00CF9880. Założenie: promień części to promień kuli wokół jej pudełka.
    public static Vector4 CreateLitPart(Vector3 center, Vector3 half, bool isAnimated) => new(center, isAnimated ? half.LengthSquared() / 4 : -1);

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
