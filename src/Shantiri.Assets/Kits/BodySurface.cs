using System.Numerics;

namespace Shantiri.Assets.Kits;

/// <summary>Powierzchnia ciała, która umie podać swoje najbliższe miejsce.</summary>
internal sealed class BodySurface
{
    private readonly (Vector3 Position, Vector3 Normal)[] _corners;
    private readonly (Vector3 Center, float Radius)[] _bounds;

    /// <param name="corners">Po trzy wierzchołki na trójkąt.</param>
    public BodySurface((Vector3 Position, Vector3 Normal)[] corners)
    {
        _corners = corners;
        _bounds = [.. Enumerable.Range(0, corners.Length / 3).Select(triangle =>
        {
            var (a, b, c) = (corners[triangle * 3].Position, corners[triangle * 3 + 1].Position, corners[triangle * 3 + 2].Position);
            var center = (a + b + c) / 3;
            return (center, MathF.Sqrt(Math.Max((a - center).LengthSquared(), Math.Max((b - center).LengthSquared(), (c - center).LengthSquared()))));
        })];
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var (position, _) in corners)
            (min, max) = (Vector3.Min(min, position), Vector3.Max(max, position));
        (Center, Size) = ((min + max) / 2, Math.Max(1e-3f, Vector3.Distance(min, max)));
    }

    /// <summary>Przekątna całego ciała.</summary>
    public float Size { get; }
    public Vector3 Center { get; }

    public Vector3 GetCorner(int corner) => _corners[corner].Position;

    /// <summary>Trójkąt najbliższego miejsca i udziały jego wierzchołków.</summary>
    public (int Triangle, Vector3 Share) FindNearest(Vector3 place)
    {
        var (best, found) = (float.MaxValue, (Triangle: -1, Share: Vector3.UnitX));
        for (var triangle = 0; triangle < _bounds.Length; triangle++)
        {
            // Koło opisane na trójkącie wystarczy, żeby odrzucić prawie wszystkie.
            var limit = best + _bounds[triangle].Radius;
            if (Vector3.DistanceSquared(place, _bounds[triangle].Center) >= limit * limit)
                continue;
            var (a, b, c) = (_corners[triangle * 3].Position, _corners[triangle * 3 + 1].Position, _corners[triangle * 3 + 2].Position);
            var share = FindNearest(place, a, b, c);
            var distance = Vector3.Distance(place, a * share.X + b * share.Y + c * share.Z);
            if (distance < best)
                (best, found) = (distance, (triangle, share));
        }
        return found;
    }

    /// <param name="direction">Od powierzchni do tego miejsca, długości jeden. Wewnątrz ciała wskazuje na zewnątrz.</param>
    /// <returns>Odległość od ciała. Ujemna, gdy miejsce jest w jego wnętrzu.</returns>
    public float Measure(Vector3 place, out Vector3 direction)
    {
        var (triangle, share) = FindNearest(place);
        if (triangle < 0)
        {
            direction = Vector3.UnitZ;
            return float.MaxValue;
        }
        var (a, b, c) = (_corners[triangle * 3], _corners[triangle * 3 + 1], _corners[triangle * 3 + 2]);
        var nearest = a.Position * share.X + b.Position * share.Y + c.Position * share.Z;
        var normal = a.Normal * share.X + b.Normal * share.Y + c.Normal * share.Z;
        var best = Vector3.Distance(place, nearest);
        normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitZ;
        var isInside = Vector3.Dot(place - nearest, normal) < 0;
        direction = best > 1e-6f ? (place - nearest) / (isInside ? -best : best) : normal;
        return isInside ? -best : best;
    }

    /// <summary>Udziały wierzchołków w najbliższym miejscu trójkąta.</summary>
    private static Vector3 FindNearest(Vector3 place, Vector3 a, Vector3 b, Vector3 c)
    {
        var (ab, ac, ap) = (b - a, c - a, place - a);
        var (d1, d2) = (Vector3.Dot(ab, ap), Vector3.Dot(ac, ap));
        if (d1 <= 0 && d2 <= 0)
            return Vector3.UnitX;
        var bp = place - b;
        var (d3, d4) = (Vector3.Dot(ab, bp), Vector3.Dot(ac, bp));
        if (d3 >= 0 && d4 <= d3)
            return Vector3.UnitY;
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
            return Share(d1, d1 - d3) is var v ? new(1 - v, v, 0) : default;
        var cp = place - c;
        var (d5, d6) = (Vector3.Dot(ab, cp), Vector3.Dot(ac, cp));
        if (d6 >= 0 && d5 <= d6)
            return Vector3.UnitZ;
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
            return Share(d2, d2 - d6) is var w ? new(1 - w, 0, w) : default;
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            return Share(d4 - d3, d4 - d3 + (d5 - d6)) is var u ? new(0, 1 - u, u) : default;
        var all = va + vb + vc;
        return all > 0 ? new(va / all, vb / all, vc / all) : Vector3.UnitX;

        static float Share(float part, float all) => all > 0 ? part / all : 0;
    }
}
