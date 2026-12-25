using System.Numerics;

namespace Shantiri.Assets.Kits;

/// <summary>Powierzchnia ciała, która umie podać swoje najbliższe miejsce.</summary>
internal sealed class BodySurface
{
    private readonly (Vector3 Position, Vector3 Normal)[] _corners;
    private readonly int[] _order; // Numery trójkątów w kolejności pudełek.
    private readonly List<Box> _boxes = [];

    /// <param name="corners">Po trzy wierzchołki na trójkąt.</param>
    public BodySurface((Vector3 Position, Vector3 Normal)[] corners)
    {
        _corners = corners;
        _order = [.. Enumerable.Range(0, corners.Length / 3)];
        if (_order.Length > 0)
            AddBox(0, _order.Length);
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var (position, _) in corners)
            (min, max) = (Vector3.Min(min, position), Vector3.Max(max, position));
        (Center, Size) = ((min + max) / 2, Math.Max(1e-3f, Vector3.Distance(min, max)));
    }

    /// <summary>Przekątna całego ciała.</summary>
    public float Size { get; }
    public Vector3 Center { get; }

    public Vector3 GetCorner(int corner) => _corners[corner].Position;

    /// <summary>Odległość od powierzchni, zawsze dodatnia. Bez trójkątów to największa liczba.</summary>
    public float GetDistance(Vector3 place)
    {
        var (triangle, share) = FindNearest(place);
        return triangle < 0 ? float.MaxValue
            : Vector3.Distance(GetCorner(triangle * 3) * share.X + GetCorner(triangle * 3 + 1) * share.Y + GetCorner(triangle * 3 + 2) * share.Z, place);
    }

    /// <summary>Trójkąt najbliższego miejsca i udziały jego wierzchołków.</summary>
    public (int Triangle, Vector3 Share) FindNearest(Vector3 place)
    {
        var (best, found) = (float.MaxValue, (Triangle: -1, Share: Vector3.UnitX));
        if (_boxes.Count > 0)
            Search(0);
        return found;

        void Search(int number)
        {
            var box = _boxes[number];
            if (box.Inner == 0)
            {
                foreach (var triangle in _order.AsSpan(box.Start, box.Count))
                {
                    var (a, b, c) = (_corners[triangle * 3].Position, _corners[triangle * 3 + 1].Position, _corners[triangle * 3 + 2].Position);
                    var share = FindNearest(place, a, b, c);
                    var distance = Vector3.Distance(place, a * share.X + b * share.Y + c * share.Z);
                    // Na wspólnej krawędzi wygrywa trójkąt o mniejszym numerze, żeby wynik nie zależał od kolejności szukania.
                    if (distance < best || distance == best && triangle < found.Triangle)
                        (best, found) = (distance, (triangle, share));
                }
                return;
            }
            var (first, second) = (GetDistance(number + 1), GetDistance(box.Inner));
            var (near, far) = first <= second ? (number + 1, box.Inner) : (box.Inner, number + 1);
            if (Math.Min(first, second) <= best)
                Search(near);
            if (Math.Max(first, second) <= best)
                Search(far);
        }

        // Odrobinę mniej niż naprawdę, żeby zaokrąglenie nie odrzuciło pudełka z najbliższym miejscem.
        float GetDistance(int number) => Vector3.Distance(place, Vector3.Clamp(place, _boxes[number].Min, _boxes[number].Max)) * 0.9999f - 1e-5f * Size;
    }

    /// <summary>Układa trójkąty w coraz mniejsze pudełka. Pierwsza połowa pudełka ma następny numer, a druga <see cref="Box.Inner"/>.</summary>
    private void AddBox(int start, int count)
    {
        const int smallest = 8;
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        var triangles = _order.AsSpan(start, count);
        foreach (var triangle in triangles)
            for (var corner = 0; corner < 3; corner++)
                (min, max) = (Vector3.Min(min, GetCorner(triangle * 3 + corner)), Vector3.Max(max, GetCorner(triangle * 3 + corner)));
        var number = _boxes.Count;
        _boxes.Add(new(min, max, start, count, 0));
        if (count <= smallest)
            return;
        var size = max - min;
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        var places = new float[count];
        for (var i = 0; i < count; i++)
            places[i] = GetCorner(triangles[i] * 3)[axis] + GetCorner(triangles[i] * 3 + 1)[axis] + GetCorner(triangles[i] * 3 + 2)[axis];
        places.AsSpan().Sort(triangles);
        AddBox(start, count / 2);
        _boxes[number] = _boxes[number] with { Inner = _boxes.Count };
        AddBox(start + count / 2, count - count / 2);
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

    /// <param name="Inner">Numer drugiej połowy albo 0, gdy pudełko nie jest już podzielone.</param>
    private readonly record struct Box(Vector3 Min, Vector3 Max, int Start, int Count, int Inner);
}
