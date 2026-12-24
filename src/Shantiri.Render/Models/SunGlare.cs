using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Odblaski słońca na ekranie. Pamięta, jak mocno świecą, bo zasłonięte gasną stopniowo.</summary>
// H5-Render: docs/pseudocode/glow-flares.md §5 i §6, VA 00A8E720
internal sealed class SunGlare
{
    // Ekran, w którym gra liczy odblaski, bez względu na prawdziwy.
    private static readonly Vector2 HalfScreen = new(512, 384);

    private const float SunDistance = 1000, FadePerSecond = 2;

    private float _strength, _seconds = float.NaN;

    /// <param name="parts">Części, które mogą zasłonić słońce.</param>
    /// <param name="seconds">Zegar sceny. Gdy stoi, odblaski od razu mają docelową siłę, bo nie miałyby kiedy jej osiągnąć.</param>
    /// <returns>Null, gdy nic nie widać.</returns>
    public SpriteQuads? Update(SunFlares flares, ViewTransform view, IEnumerable<PlacedPart> parts, float seconds)
    {
        var toSun = -LightConstants.FindDirection(flares.Pitch, flares.Yaw);
        if (FindOnScreen(view, toSun) is not { } sun)
        {
            _strength = 0;
            return null;
        }
        var target = parts.Any(part => part.Content.Material.CastsShadow && part.Opacity > 0 && Hides(part, view.Eye, toSun)) ? 0 : 1;
        var step = (seconds - _seconds) * FadePerSecond;
        _strength = step > 0 ? Math.Clamp(target, _strength - step, _strength + step) : target;
        _seconds = seconds;
        return _strength > 0.001f ? CreateQuads(flares, sun, _strength) : null;
    }

    /// <summary>Miejsce słońca na ekranie, od -1 do 1, albo null, gdy jest poza nim.</summary>
    public static Vector2? FindOnScreen(ViewTransform view, Vector3 toSun)
    {
        var direction = new Vector4(toSun, 0);
        var depth = Vector4.Dot(view.Rows[3], direction);
        if (depth <= 0)
            return null;
        var place = new Vector2(Vector4.Dot(view.Rows[0], direction), Vector4.Dot(view.Rows[1], direction)) / depth;
        return MathF.Abs(place.X) > 1 || MathF.Abs(place.Y) > 1 ? null : place;
    }

    /// <summary>Czy część zasłania słońce. Liczą się tylko trójkąty zwrócone do niego przodem.</summary>
    public static bool Hides(PlacedPart part, Vector3 eye, Vector3 toSun)
    {
        if (!CrossesBox(part.Min, part.Max, eye, toSun) || !Matrix4x4.Invert(part.Place, out var inverse))
            return false;
        var (start, direction) = (Vector3.Transform(eye, inverse), Vector3.TransformNormal(toSun, inverse));
        var (vertices, indices) = (part.Buffers.Moved, part.Buffers.Mesh.Indices);
        for (var i = 0; i + 2 < indices.Length; i += 3)
            if (Hits(vertices[indices[i]].Position, vertices[indices[i + 1]].Position, vertices[indices[i + 2]].Position, start, direction))
                return true;
        return false;
    }

    private static bool CrossesBox(Vector3 min, Vector3 max, Vector3 eye, Vector3 toSun)
    {
        var (near, far) = (0f, SunDistance);
        for (var axis = 0; axis < 3; axis++)
            if (MathF.Abs(toSun[axis]) < 1e-6f)
            {
                if (eye[axis] < min[axis] || eye[axis] > max[axis])
                    return false;
            }
            else
            {
                var (a, b) = ((min[axis] - eye[axis]) / toSun[axis], (max[axis] - eye[axis]) / toSun[axis]);
                (near, far) = (Math.Max(near, Math.Min(a, b)), Math.Min(far, Math.Max(a, b)));
            }
        return near <= far;
    }

    private static bool Hits(Vector3 a, Vector3 b, Vector3 c, Vector3 start, Vector3 direction)
    {
        var (ab, ac) = (b - a, c - a);
        var facing = Vector3.Dot(Vector3.Cross(ab, ac), direction);
        if (facing <= 0)
            return false;
        var turned = Vector3.Cross(start - a, direction);
        var (u, v) = (-Vector3.Dot(ac, turned), Vector3.Dot(ab, turned));
        return u >= 0 && v >= 0 && u + v <= facing && -Vector3.Dot(start - a, Vector3.Cross(ab, ac)) / facing is >= 0 and <= SunDistance;
    }

    /// <summary>Prostokąty odblasków w układzie obrazu, od -1 do 1.</summary>
    /// <param name="sun">Miejsce słońca na ekranie.</param>
    /// <param name="strength">Siła od 0 do 1. Zmienia też wielkość.</param>
    public static SpriteQuads CreateQuads(SunFlares flares, Vector2 sun, float strength)
    {
        var pictures = new List<EffectPicture>();
        var vertices = new List<SpriteVertex>();
        var place = sun * HalfScreen * new Vector2(1, -1); // na tym ekranie Y rośnie w dół
        var axis = place == Vector2.Zero ? Vector2.UnitX : Vector2.Normalize(place);
        var level = MathF.Truncate(255 * strength);
        foreach (var flare in flares.Flares)
        {
            var center = place * flare.Distance;
            var image = flare.Texture.Levels[0];
            Add(flare.Texture, center, new Vector2(image.Width, image.Height) / 2 * ((1 + flare.Scale * Fall(center)) * strength), axis,
                corner => flare.Fades ? MathF.Truncate(level * Fall(corner)) : level);
        }
        if (flares.OverBright is { } bright && Fall(place) is var size)
            Add(bright, default, HalfScreen * size, Vector2.UnitX, _ => MathF.Truncate(255 * size * strength));
        return new([.. pictures], new float[pictures.Count], [.. vertices]);

        void Add(ModelTexture texture, Vector2 center, Vector2 half, Vector2 axis, Func<Vector2, float> findLevel)
        {
            pictures.Add(new(texture, false));
            for (var i = 0; i < 4; i++)
            {
                var side = new Vector2(i is 1 or 2 ? 1 : 0, i >= 2 ? 1 : 0);
                var reach = (side * 2 - Vector2.One) * half;
                var corner = center + axis * reach.X + new Vector2(-axis.Y, axis.X) * reach.Y;
                vertices.Add(new(new(corner / HalfScreen * new Vector2(1, -1), 0), side, (uint)findLevel(corner) << 24 | 0xFFFFFF));
            }
        }
    }

    // Jeden w środku ekranu, zero w jego rogu.
    private static float Fall(Vector2 place) => 1 - Math.Min(1, place.Length() / HalfScreen.Length());
}
