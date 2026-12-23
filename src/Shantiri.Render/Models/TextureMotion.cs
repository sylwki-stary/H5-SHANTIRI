using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Ruch tekstury na materiale, niezależny od animacji modelu.</summary>
internal static class TextureMotion
{
    /// <summary>Cosinus i sinus obrotu wokół środka tekstury, a po nich przesunięcie.</summary>
    // H5-Render: docs/pseudocode/shaders.md §6, VA 00896EB0 (obrót); docs/pseudocode/water-sky.md §7, VA 00897BC0 (przesunięcie chmur)
    public static Vector4 Create(ModelMaterial material, float seconds)
    {
        if (material.Kind is MaterialKind.AnimatedWater or MaterialKind.ReflectingWater)
        {
            // Arkusz 4 na 4 klatki. Na modelu woda animowana nie dostaje w grze zegara, więc stoi na pierwszej klatce.
            // H5-Render: docs/pseudocode/water-sky.md §2 i §3, VA 00897CC0
            var frame = material.Kind == MaterialKind.AnimatedWater ? 0 : (int)(seconds / 0.075f % 16);
            return new(0.25f, 0, frame % 4 * 0.25f, frame / 4 * 0.25f);
        }
        var (sin, cos) = MathF.SinCos(seconds * material.Spin % MathF.Tau);
        return new(cos, sin, (1 + sin - cos) / 2, (1 - sin - cos) / 2 + seconds * material.Scroll % 1);
    }

    /// <summary>
    /// Kołysanie wierzchołków: dwa wektory, które mnożone przez drugą współrzędną tekstury dają przesunięcie wzdłuż osi X i Y świata.
    /// </summary>
    // H5-Render: docs/engine/06-geometry.md §4, VA 00AABDC0 i program VS26 (wiatr); docs/pseudocode/water-sky.md §3, VA 00897CC0 (woda)
    public static Vector4 CreateSway(ModelMaterial material, float seconds)
    {
        if (material.WindSpeed is { } speed)
        {
            var (sin, cos) = MathF.SinCos(seconds * 3 * speed % MathF.Tau);
            return new(2 * (cos - 0.2f * sin), 0, 0, 2 * (sin + 0.2f * cos));
        }
        if (material.Kind is MaterialKind.AnimatedWater or MaterialKind.ReflectingWater)
        {
            var (sin, cos) = MathF.SinCos(material.Kind == MaterialKind.AnimatedWater ? 0 : seconds * 3 % MathF.Tau);
            return new Vector4(cos, -sin, sin, cos) * 0.1f;
        }
        return Vector4.Zero;
    }
}
