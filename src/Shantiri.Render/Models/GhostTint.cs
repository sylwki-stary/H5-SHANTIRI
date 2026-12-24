using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Barwi gotowy obraz tak, jak gra w turze ducha: od granatu u góry do błękitu u dołu, z niebieską poświatą.</summary>
// H5-Render: docs/pseudocode/lighting.md §8, VA 00A91900 (kolejność), 008FC170 (rozmycie) i 008FC020 (barwy);
// wzory: index/historical_reports/SHANTIRI_NATIVE_CLOSURE_10_2026-12-13.md §2 i §3.
// Gra nakłada wynik z niepełnym kryciem na poprzednią klatkę. Obraz, który się nie zmienia, dochodzi wtedy do samego wyniku,
// i to on jest tutaj. Brakuje więc tylko smug za tym, co się rusza.
internal static class GhostTint
{
    // Zmienne gfx_dot, gfx_beg, gfx_end i gfx_glow z ich zwykłymi wartościami.
    private static readonly Vector3 Weights = new(0.3f, 0.6f, 0.3f), Top = new(0, 0.2f, 0.5f), Bottom = new(0, 0.7f, 1), Glow = new(0.1f, 0.1f, 1);
    private const int FirstSide = 256, Side = 128;
    private const float Reach = 0.01f;

    public static TextureImage Apply(TextureImage image)
    {
        var glow = Blur(Blur(Shrink(new(image.Width, image.Height, Read(image)), FirstSide, Side)));
        var pixels = new byte[image.Pixels.Length];
        Parallel.For(0, image.Height, y =>
        {
            var v = (y + 0.5f) / image.Height;
            var tint = Vector3.Lerp(Top, Bottom, v);
            for (var x = 0; x < image.Width; x++)
            {
                var at = (y * image.Width + x) * 4;
                // Bajty są w kolejności niebieski, zielony, czerwony, krycie.
                var light = Vector3.Dot(new(image.Pixels[at + 2], image.Pixels[at + 1], image.Pixels[at]), Weights);
                var color = Vector3.Min(light * tint + glow.Sample((x + 0.5f) / image.Width, v) * Glow, new(255)) + new Vector3(0.5f);
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = ((byte)color.Z, (byte)color.Y, (byte)color.X, image.Pixels[at + 3]);
            }
        });
        return new(image.Width, image.Height, pixels);
    }

    private static Picture Shrink(Picture source, params ReadOnlySpan<int> sides)
    {
        foreach (var side in sides)
        {
            var from = source;
            source = Create(side, from.Sample);
        }
        return source;
    }

    private static Picture Blur(Picture source) => Create(Side, (u, v) =>
        (source.Sample(u + Reach, v + Reach) + source.Sample(u + Reach, v - Reach) + source.Sample(u - Reach, v - Reach) + source.Sample(u - Reach, v + Reach)) / 4);

    private static Picture Create(int side, Func<float, float, Vector3> find)
    {
        var colors = new Vector3[side * side];
        for (var i = 0; i < colors.Length; i++)
            colors[i] = find((i % side + 0.5f) / side, (i / side + 0.5f) / side);
        return new(side, side, colors);
    }

    private static Vector3[] Read(TextureImage image)
    {
        var colors = new Vector3[image.Width * image.Height];
        for (var i = 0; i < colors.Length; i++)
            colors[i] = new(image.Pixels[i * 4 + 2], image.Pixels[i * 4 + 1], image.Pixels[i * 4]);
        return colors;
    }

    private sealed class Picture(int width, int height, Vector3[] colors)
    {
        /// <summary>Kolor między czterema najbliższymi punktami. Poza obrazem powtarza się jego krawędź.</summary>
        public Vector3 Sample(float u, float v)
        {
            var (x, y) = (Math.Clamp(u * width - 0.5f, 0, width - 1), Math.Clamp(v * height - 0.5f, 0, height - 1));
            var (left, top) = ((int)x, (int)y);
            var (right, bottom) = (Math.Min(left + 1, width - 1), Math.Min(top + 1, height - 1));
            return Vector3.Lerp(Vector3.Lerp(colors[top * width + left], colors[top * width + right], x - left),
                Vector3.Lerp(colors[bottom * width + left], colors[bottom * width + right], x - left), y - top);
        }
    }
}
