using System.Numerics;

namespace Shantiri.Assets.Exchange;

/// <summary>Szybko znajduje punkty leżące blisko podanego miejsca.</summary>
internal sealed class PointIndex
{
    private readonly IReadOnlyList<Vector3> _points;
    private readonly Dictionary<(int, int, int), List<int>> _cells = [];
    private readonly Vector3 _start;
    private readonly float _cell;
    private readonly int _rings;

    public PointIndex(IReadOnlyList<Vector3> points)
    {
        _points = points;
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var point in points)
            (min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
        (_start, var size) = points.Count == 0 ? (default, default) : (min, max - min);
        // Punkty siatki leżą na powierzchni, więc przy tej wielkości na kratkę przypada ich kilka.
        _cell = Math.Max(1e-5f, size.Length() / MathF.Sqrt(Math.Max(1, points.Count)));
        _rings = (int)(Math.Max(size.X, Math.Max(size.Y, size.Z)) / _cell) + 1;
        foreach (var (index, point) in points.Index())
        {
            if (!_cells.TryGetValue(CellOf(point), out var list))
                _cells.Add(CellOf(point), list = []);
            list.Add(index);
        }
    }

    /// <summary>Punkty nie dalej niż podana odległość, bez kolejności.</summary>
    public IEnumerable<int> Find(Vector3 place, float distance)
    {
        var ((x1, y1, z1), (x2, y2, z2)) = (CellOf(place - new Vector3(distance)), CellOf(place + new Vector3(distance)));
        for (var x = Math.Max(0, x1); x <= Math.Min(x2, _rings); x++)
            for (var y = Math.Max(0, y1); y <= Math.Min(y2, _rings); y++)
                for (var z = Math.Max(0, z1); z <= Math.Min(z2, _rings); z++)
                    foreach (var index in _cells.GetValueOrDefault((x, y, z)) ?? [])
                        if (Vector3.DistanceSquared(_points[index], place) <= distance * distance)
                            yield return index;
    }

    /// <summary>Najbliższy punkt albo -1, gdy nie ma żadnego.</summary>
    public int FindNearest(Vector3 place)
    {
        if (_points.Count == 0)
            return -1;
        // Miejsce poza siatką nie ma w pobliżu kratek, więc szukanie zaczyna się przy jej brzegu.
        var center = Vector3.Clamp(place, _start, _start + new Vector3(_rings * _cell));
        var limit = Vector3.Distance(place, center);
        for (var ring = 1; ; ring *= 2)
        {
            // Daleko od siatki albo przy punktach w kilku skupiskach pustych kratek jest więcej niż punktów.
            if (Math.Pow(2 * ring + 1, 3) > Math.Max(1000, _points.Count))
                return Enumerable.Range(0, _points.Count).MinBy(index => Vector3.DistanceSquared(_points[index], place));
            var (found, best) = (-1, float.MaxValue);
            foreach (var index in Find(center, ring * _cell))
                if (Vector3.Distance(_points[index], place) is var distance && distance < best)
                    (found, best) = (index, distance);
            if (found >= 0 && best <= Math.Max(0, ring * _cell - limit))
                return found;
        }
    }

    private (int, int, int) CellOf(Vector3 point)
    {
        var cell = (point - _start) / _cell;
        return ((int)MathF.Floor(cell.X), (int)MathF.Floor(cell.Y), (int)MathF.Floor(cell.Z));
    }
}
