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
        var (sin, cos) = MathF.SinCos(seconds * material.Spin % MathF.Tau);
        return new(cos, sin, (1 + sin - cos) / 2, (1 - sin - cos) / 2 + seconds * material.Scroll % 1);
    }
}
