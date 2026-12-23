using System.Numerics;
using System.Runtime.InteropServices;
using Shantiri.Core;

namespace Shantiri.Render.Models;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct SpriteVertex(Vector3 Position, Vector2 Texture, uint Color);

/// <summary>Cząsteczki ustawione od najdalszej, każda jako cztery rogi zwrócone do kamery.</summary>
/// <param name="Depths">Odległość wzdłuż patrzenia, według której cząsteczki mieszają się z częściami przezroczystymi.</param>
// H5-Render: docs/engine/13a-effect-functions.md §4, VA 00BF4E80
internal sealed record SpriteQuads(EffectPicture[] Pictures, float[] Depths, SpriteVertex[] Vertices)
{
    // Rogi leżą na różnej głębokości, żeby duże dymy nie przecinały się równą linią. H5-Render: ta sama część badań, tablica F78BD4.
    private static readonly float[] Jitter = [0.02f, -0.05f, 0.07f, -0.12f, 0, 0.03f, 0.08f, -0.04f];

    /// <summary>Zasięg cząsteczki od jej środka, w każdą stronę.</summary>
    public static float GetRadius(ParticleSprite sprite) => (sprite.Size.Length() + Vector2.Abs(sprite.Size * sprite.Pivot).Length()) / 2 + GetJitterSize(sprite) * 0.12f;

    public static SpriteQuads Create(IReadOnlyList<ParticleSprite> sprites, ViewTransform view)
    {
        var (depths, order) = (new float[sprites.Count], new int[sprites.Count]);
        for (var i = 0; i < order.Length; i++)
            (depths[i], order[i]) = (Vector3.Dot(sprites[i].Position, view.Forward) - sprites[i].Priority * 0.01f, i);
        // Przy równej odległości zostaje kolejność z efektu, żeby obraz nie migał.
        Array.Sort(order, (a, b) => depths[b].CompareTo(depths[a]) is var result && result != 0 ? result : a.CompareTo(b));

        var vertices = new SpriteVertex[sprites.Count * 4];
        for (var i = 0; i < order.Length; i++)
            WriteCorners(sprites[order[i]], view, vertices.AsSpan(i * 4, 4));
        return new(Array.ConvertAll(order, index => sprites[index].Picture), Array.ConvertAll(order, index => depths[index]), vertices);
    }

    // Kierunek "do góry" to druga oś kamery (VA 0087FAD0), więc początek obrazka jest na dole. Zgadza się to z polem FlipY: tekstury efektów
    // mają je włączone i leżą w plikach do góry nogami, a tekstury modeli nie.
    private static void WriteCorners(ParticleSprite sprite, ViewTransform view, Span<SpriteVertex> corners)
    {
        var (sin, cos) = MathF.SinCos(sprite.Rotation);
        var half = sprite.Size / 2;
        var middle = -half * sprite.Pivot;
        var image = sprite.Picture.Texture.Levels[0];
        var inset = new Vector2(0.5f / image.Width, 0.5f / image.Height);
        var (seed, step) = (unchecked(sprite.Number * sprite.Number + sprite.Copy), sprite.Number | 1);
        for (var i = 0; i < 4; i++)
        {
            var side = new Vector2(i is 1 or 2 ? 1 : -1, i >= 2 ? 1 : -1);
            var (x, y) = (middle.X + half.X * side.X, middle.Y + half.Y * side.Y);
            var position = sprite.Position + view.Right * (x * cos - y * sin) + view.Up * (x * sin + y * cos)
                + view.Forward * (GetJitterSize(sprite) * Jitter[unchecked(seed + i * step) & 7]);
            corners[i] = new(position, new(side.X < 0 ? inset.X : 1 - inset.X, side.Y < 0 ? inset.Y : 1 - inset.Y), sprite.Color);
        }
    }

    private static float GetJitterSize(ParticleSprite sprite) => (Math.Abs(sprite.Size.X) + Math.Abs(sprite.Size.Y)) / 2;
}
