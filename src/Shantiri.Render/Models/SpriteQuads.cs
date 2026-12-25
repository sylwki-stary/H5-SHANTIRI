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

    public static SpriteQuads Create(IReadOnlyList<ParticleSprite> sprites, ViewTransform view, IReadOnlyList<RainDrop>? drops = null)
    {
        drops ??= [];
        sprites = [.. sprites.Select(sprite => sprite.Area is null ? sprite : sprite with { Position = MoveToCamera(sprite.Position, sprite.Area, view) })];
        var (depths, order) = (new float[sprites.Count + drops.Count], new int[sprites.Count + drops.Count]);
        for (var i = 0; i < order.Length; i++)
            (depths[i], order[i]) = (i < sprites.Count ? Vector3.Dot(sprites[i].Position, view.Forward) - sprites[i].Priority * 0.01f
                : Vector3.Dot(drops[i - sprites.Count].Position, view.Forward), i);
        // Przy równej odległości zostaje kolejność z efektu, żeby obraz nie migał.
        Array.Sort(order, (a, b) => depths[b].CompareTo(depths[a]) is var result && result != 0 ? result : a.CompareTo(b));

        var vertices = new SpriteVertex[order.Length * 4];
        for (var i = 0; i < order.Length; i++)
            if (order[i] < sprites.Count)
                WriteCorners(sprites[order[i]], view, vertices.AsSpan(i * 4, 4));
            else
                drops[order[i] - sprites.Count].WriteCorners(vertices.AsSpan(i * 4, 4));
        return new(Array.ConvertAll(order, index => index < sprites.Count ? sprites[index].Picture : drops[index - sprites.Count].Picture), Array.ConvertAll(order, index => depths[index]), vertices);
    }

    /// <summary>Deszcz i śnieg są nagrane w jednej komórce. Cząsteczka przenosi się o całe komórki w stronę miejsca, na które patrzy kamera, i nigdy go nie mija.</summary>
    // H5-Render: docs/engine/13a-effect-functions.md §4, VA 00BF4E80. Gra bierze punkt, w którym patrzenie przecina poziom zero. W grze kamera
    // zawsze patrzy w dół, a tutaj nie musi. Wtedy środkiem jest miejsce pod kamerą.
    public static Vector3 MoveToCamera(Vector3 position, ParticleArea area, ViewTransform view)
    {
        if (!Matrix4x4.Invert(area.Place, out var inverse))
            return position;
        var center = view.Forward.Z < -0.1f ? view.Eye - view.Forward * (view.Eye.Z / view.Forward.Z) : view.Eye;
        var local = Vector3.Transform(position, inverse);
        return Vector3.Transform(local + new Vector3(Shift(center.X - local.X, area.Size.X), Shift(center.Y - local.Y, area.Size.Y), 0), area.Place);

        static float Shift(float distance, float size) => size > 0 ? MathF.Truncate(distance / size) * size : 0;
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
