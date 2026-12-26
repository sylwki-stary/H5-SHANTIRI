using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Siatka do uproszczenia.</summary>
/// <param name="Skins">Kości i wagi, po jednym zestawie na wierzchołek.</param>
internal sealed record DenseMesh(Vector3[] Places, Vector2[] Textures, IReadOnlyList<GltfInfluence[]> Skins, int[] Indices);

/// <summary>Siatka po uproszczeniu.</summary>
/// <param name="Vertices">Numery wierzchołków, które zostały.</param>
/// <param name="Indices">Trójkąty z numerami miejsc na liście <paramref name="Vertices"/>.</param>
internal sealed record SimpleMesh(int[] Vertices, int[] Indices);

/// <summary>
/// Zmniejsza liczbę trójkątów. Ściąga krótsze krawędzie do jednego z ich końców, od tych, po których kształt zmienia się najmniej. Nowe wierzchołki
/// nie powstają, więc każdy, który zostaje, ma z gry te same kości, normalną i miejsce na teksturze.
/// </summary>
// To pomoc edytora, a nie zachowanie gry. Miara błędu to suma kwadratów odległości od płaszczyzn trójkątów (Garland i Heckbert, 1997).
internal sealed class MeshSimplifier
{
    // Ściana nie może się przy ściąganiu odwrócić ani prawie odwrócić.
    private const double LeastTurn = 0.2;

    // Brzeg siatki i szew tekstury trzymają się swojej linii mocniej niż środek powierzchni.
    private const double BorderWeight = 4, SeamWeight = 0.5;

    // Różne kości na końcach krawędzi: im bliżej jedynki, tym ważniejsze jest zginanie przy sztywnym kształcie.
    private const double SkinWeight = 0.3;

    private readonly Vector3[] _places;
    private readonly GltfInfluence[][] _skins;
    private readonly int[] _placeOf; // Miejsce każdego wierzchołka.
    private readonly int[] _partOf;
    private readonly Vector2[] _textures;
    private readonly double[] _scales; // Ile jednostek modelu ma jednostka tekstury w tej części.
    private readonly int[] _corners;
    private readonly bool[] _isGone;
    private readonly List<int>[] _triangles; // Trójkąty przy każdym miejscu.
    private readonly Quadric[] _errors;
    private readonly double[] _areas;
    private readonly int[] _versions;
    private readonly PriorityQueue<(int From, int To, int FromVersion, int ToVersion), double> _waiting = new();
    private int _count;
    private bool _isStrict = true;

    /// <summary>Zostawia we wszystkich częściach razem najwyżej tyle trójkątów. Kolejność części się nie zmienia, a drobna część może zniknąć.</summary>
    public static SimpleMesh[] Simplify(IReadOnlyList<(GameVertex[] Vertices, int[] Indices)> parts, int limit) =>
        Simplify([.. parts.Select(part => new DenseMesh([.. part.Vertices.Select(vertex => vertex.Position)], [.. part.Vertices.Select(vertex => new Vector2(vertex.Packed.U1, vertex.Packed.V1) * GeometryReader.TextureScale)],
            [.. part.Vertices.Select(vertex => vertex.Skin is { } skin ? ModelExporter.ReadInfluences(new(skin.Position, skin.Normal, skin.Bones)).ToArray() : [])], part.Indices))], limit);

    /// <inheritdoc cref="Simplify(IReadOnlyList{ValueTuple{GameVertex[], int[]}}, int)"/>
    public static SimpleMesh[] Simplify(IReadOnlyList<DenseMesh> parts, int limit, CancellationToken cancellation = default)
    {
        var mesh = new MeshSimplifier(parts);
        mesh.Reduce(limit, cancellation);
        return mesh.Read(parts);
    }

    private MeshSimplifier(IReadOnlyList<DenseMesh> parts)
    {
        _partOf = [.. parts.Index().SelectMany(part => Enumerable.Repeat(part.Index, part.Item.Places.Length))];
        _textures = [.. parts.SelectMany(part => part.Textures)];
        var numbers = new Dictionary<Vector3, int>();
        _placeOf = new int[_partOf.Length];
        var skins = new List<GltfInfluence[]>();
        var index = 0;
        foreach (var part in parts)
            foreach (var (vertex, position) in part.Places.Index())
            {
                if (!numbers.TryGetValue(position, out var place))
                {
                    numbers.Add(position, place = numbers.Count);
                    skins.Add(part.Skins[vertex]);
                }
                _placeOf[index++] = place;
            }
        (_places, _skins) = ([.. numbers.Keys], [.. skins]);
        var start = 0;
        var corners = new List<int>();
        foreach (var part in parts)
        {
            var indices = part.Indices;
            for (var i = 0; i < indices.Length; i += 3)
                if (_placeOf[start + indices[i]] is var a && _placeOf[start + indices[i + 1]] is var b && _placeOf[start + indices[i + 2]] is var c && a != b && b != c && c != a)
                    corners.AddRange([start + indices[i], start + indices[i + 1], start + indices[i + 2]]);
            start += part.Places.Length;
        }
        _corners = [.. corners];
        _count = _corners.Length / 3;
        _isGone = new bool[_count];
        _triangles = [.. _places.Select(_ => new List<int>())];
        (_errors, _areas, _versions) = (new Quadric[_places.Length], new double[_places.Length], new int[_places.Length]);
        var (shapes, textures) = (new double[parts.Count], new double[parts.Count]);
        for (var triangle = 0; triangle < _count; triangle++)
        {
            var normal = Vector3.Cross(Place(triangle, 1) - Place(triangle, 0), Place(triangle, 2) - Place(triangle, 0));
            var area = normal.Length() / 2.0;
            var own = _partOf[_corners[triangle * 3]];
            var (a, b, c) = (_textures[_corners[triangle * 3]], _textures[_corners[triangle * 3 + 1]], _textures[_corners[triangle * 3 + 2]]);
            shapes[own] += area;
            textures[own] += Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) / 2.0;
            for (var corner = 0; corner < 3; corner++)
            {
                var place = _placeOf[_corners[triangle * 3 + corner]];
                _triangles[place].Add(triangle);
                _areas[place] += area / 3;
                if (area > 0)
                    _errors[place].Add(Vector3.Normalize(normal), Place(triangle, 0), area / 3);
            }
        }
        _scales = [.. shapes.Zip(textures, (shape, texture) => texture > 0 ? Math.Sqrt(shape / texture) : 0)];
        AddBorders();
    }

    private Vector3 Place(int triangle, int corner) => _places[_placeOf[_corners[triangle * 3 + corner]]];

    /// <summary>Krawędź z jednym trójkątem to brzeg, a taka, na której sąsiednie trójkąty mają różne wierzchołki, to szew.</summary>
    private void AddBorders()
    {
        var edges = new Dictionary<(int, int), (int Triangle, int A, int B, int Count, bool IsSeam)>();
        for (var triangle = 0; triangle < _count; triangle++)
            for (var corner = 0; corner < 3; corner++)
            {
                var (a, b) = (_corners[triangle * 3 + corner], _corners[triangle * 3 + (corner + 1) % 3]);
                if (_placeOf[a] > _placeOf[b])
                    (a, b) = (b, a);
                edges[(_placeOf[a], _placeOf[b])] = edges.TryGetValue((_placeOf[a], _placeOf[b]), out var known)
                    ? known with { Count = known.Count + 1, IsSeam = known.IsSeam || _partOf[a] != _partOf[known.A] || _textures[a] != _textures[known.A] || _textures[b] != _textures[known.B] } : (triangle, a, b, 1, false);
            }
        foreach (var ((from, to), (triangle, _, _, count, isSeam)) in edges)
        {
            if (count > 1 && !isSeam)
                continue;
            var edge = _places[to] - _places[from];
            var side = Vector3.Cross(edge, Vector3.Cross(Place(triangle, 1) - Place(triangle, 0), Place(triangle, 2) - Place(triangle, 0)));
            if (side.LengthSquared() <= 0 || !float.IsFinite(side.LengthSquared()))
                continue;
            var weight = edge.LengthSquared() * (count == 1 ? BorderWeight : SeamWeight);
            _errors[from].Add(Vector3.Normalize(side), _places[from], weight);
            _errors[to].Add(Vector3.Normalize(side), _places[from], weight);
        }
    }

    private void Reduce(int limit, CancellationToken cancellation)
    {
        if (_count <= limit)
            return;
        // Najpierw bez odwracania ścian. Bryłka z kilku trójkątów inaczej by nie zniknęła, więc gdy to nie wystarczy, druga próba już na to pozwala.
        foreach (var isStrict in new[] { true, false })
        {
            _isStrict = isStrict;
            _waiting.Clear();
            // Na początku nic się nie zmienia, więc wszystkie krawędzie można zmierzyć naraz. Listy muszą być do tego uporządkowane.
            for (var place = 0; place < _places.Length; place++)
                OpenTriangles(place);
            var planned = new ((int, int, int, int), double Cost)[_places.Length][];
            Parallel.For(0, _places.Length, new() { CancellationToken = cancellation }, place =>
                planned[place] = [.. FindNeighbors(place).Where(other => other > place).Select(other => Choose(place, other)).Where(edge => double.IsFinite(edge.Cost))]);
            _waiting.EnqueueRange(planned.SelectMany(edges => edges));
            for (var step = 0; _count > limit && _waiting.TryDequeue(out var edge, out var expected); step++)
            {
                if (step % 1024 == 0)
                    cancellation.ThrowIfCancellationRequested();
                if (_versions[edge.From] != edge.FromVersion || _versions[edge.To] != edge.ToVersion)
                    continue;
                // Sąsiedzi mogli się od tamtej pory zmienić.
                var cost = Measure(edge.From, edge.To);
                if (cost > expected * 1.001 + 1e-15)
                    Plan(edge.From, edge.To);
                else
                    Collapse(edge.From, edge.To);
            }
            if (_count <= limit)
                return;
        }
    }

    private void Plan(int one, int other)
    {
        var (edge, cost) = Choose(one, other);
        if (double.IsFinite(cost))
            _waiting.Enqueue(edge, cost);
    }

    /// <summary>Krawędź można ściągnąć w dwie strony, a liczy się ta, po której kształt zmienia się mniej.</summary>
    private ((int From, int To, int FromVersion, int ToVersion) Edge, double Cost) Choose(int one, int other)
    {
        var (there, back) = (Measure(one, other), Measure(other, one));
        return there <= back ? ((one, other, _versions[one], _versions[other]), there) : ((other, one, _versions[other], _versions[one]), back);
    }

    private List<int> FindNeighbors(int place)
    {
        var found = new List<int>(8);
        foreach (var triangle in OpenTriangles(place))
            for (var corner = triangle * 3; corner < triangle * 3 + 3; corner++)
                if (_placeOf[_corners[corner]] is var other && other != place && !found.Contains(other))
                    found.Add(other);
        return found;
    }

    private List<int> OpenTriangles(int place)
    {
        var triangles = _triangles[place];
        var left = 0;
        for (var i = 0; i < triangles.Count; i++)
            if (!_isGone[triangles[i]])
            {
                if (left < i)
                    triangles[left] = triangles[i];
                left++;
            }
        if (left < triangles.Count)
            triangles.RemoveRange(left, triangles.Count - left);
        return triangles;
    }

    private bool Has(int triangle, int place) => _placeOf[_corners[triangle * 3]] == place || _placeOf[_corners[triangle * 3 + 1]] == place || _placeOf[_corners[triangle * 3 + 2]] == place;

    /// <summary>O ile zepsuje się kształt, gdy wszystko z jednego miejsca przejdzie do drugiego. Nieskończoność oznacza, że nie wolno.</summary>
    private double Measure(int from, int to)
    {
        var (start, end) = (_places[from], _places[to]);
        double length = Vector3.DistanceSquared(start, end);
        // Na płaskim nic się nie psuje, więc najpierw idą krótkie krawędzie.
        var cost = _errors[from].Measure(end) + _errors[to].Measure(end) + length * _areas[from] * (1e-5 + SkinWeight * FindSkinChange(from, to));
        var triangles = OpenTriangles(from);
        // Wierzchołki, które łączy wspólny trójkąt. Prawie zawsze są jeden albo dwa, a pyta o nie każdy trójkąt po kolei.
        const int most = 8;
        Span<(int Own, int Other)> joined = stackalloc (int, int)[most];
        var count = 0;
        foreach (var triangle in triangles)
            if (count < most && Has(triangle, to))
                joined[count++] = (_corners[triangle * 3 + FindCorner(triangle, from)], _corners[triangle * 3 + FindCorner(triangle, to)]);
        foreach (var triangle in triangles)
        {
            if (Has(triangle, to))
                continue;
            var corner = FindCorner(triangle, from);
            var (b, c) = (Place(triangle, corner == 2 ? 0 : corner + 1), Place(triangle, corner == 0 ? 2 : corner - 1));
            var (before, after) = (Vector3.Cross(b - start, c - start), Vector3.Cross(b - end, c - end));
            if (_isStrict && Vector3.Dot(before, after) <= LeastTurn * before.Length() * after.Length())
                return double.PositiveInfinity;
            var vertex = _corners[triangle * 3 + corner];
            var isKnown = false;
            foreach (var pair in joined[..count])
                isKnown |= pair.Own == vertex;
            if (isKnown)
                continue;
            if (FindPair(vertex, from, to, out var isJoined) is not { } nearest)
                return double.PositiveInfinity;
            if (!isJoined)
                cost += before.Length() / 2.0 * (length + Vector2.DistanceSquared(_textures[vertex], _textures[nearest]) * _scales[_partOf[vertex]] * _scales[_partOf[vertex]]);
        }
        return Math.Max(0, cost);
    }

    private double FindSkinChange(int from, int to)
    {
        var (a, b) = (_skins[from], _skins[to]);
        var shared = 0.0;
        foreach (var one in a)
            foreach (var other in b)
                if (one.Joint == other.Joint)
                    shared += Math.Min(one.Weight, other.Weight);
        return a.Length == 0 && b.Length == 0 ? 0 : Math.Clamp(1 - shared, 0, 1);
    }

    private int FindCorner(int triangle, int place) => _placeOf[_corners[triangle * 3]] == place ? 0 : _placeOf[_corners[triangle * 3 + 1]] == place ? 1 : 2;

    /// <summary>Wierzchołek w nowym miejscu, który zastąpi ten. Najlepszy leży po tej samej stronie szwu tekstury, czyli łączy je wspólny trójkąt.</summary>
    private int? FindPair(int vertex, int from, int to, out bool isJoined)
    {
        isJoined = true;
        foreach (var triangle in _triangles[from])
            if (!_isGone[triangle] && Has(triangle, to) && _corners[triangle * 3 + FindCorner(triangle, from)] == vertex)
                return _corners[triangle * 3 + FindCorner(triangle, to)];
        isJoined = false;
        var (best, distance) = ((int?)null, float.MaxValue);
        foreach (var triangle in OpenTriangles(to))
            if (_corners[triangle * 3 + FindCorner(triangle, to)] is var other && _partOf[other] == _partOf[vertex] && Vector2.DistanceSquared(_textures[other], _textures[vertex]) is var away && away < distance)
                (best, distance) = (other, away);
        return best;
    }

    private void Collapse(int from, int to)
    {
        var pairs = new Dictionary<int, int>();
        int[] moved = [.. OpenTriangles(from).Where(triangle => !Has(triangle, to))];
        foreach (var triangle in moved)
            if (_corners[triangle * 3 + FindCorner(triangle, from)] is var vertex && !pairs.ContainsKey(vertex))
                pairs.Add(vertex, FindPair(vertex, from, to, out _)!.Value);
        foreach (var triangle in _triangles[from])
            if (Has(triangle, to))
            {
                _isGone[triangle] = true;
                _count--;
            }
        foreach (var triangle in moved)
        {
            ref var corner = ref _corners[triangle * 3 + FindCorner(triangle, from)];
            corner = pairs[corner];
        }
        _triangles[to].AddRange(moved);
        _triangles[from] = [];
        _errors[to].Add(_errors[from]);
        _areas[to] += _areas[from];
        _versions[from]++;
        _versions[to]++;
        foreach (var other in FindNeighbors(to))
            Plan(to, other);
    }

    private SimpleMesh[] Read(IReadOnlyList<DenseMesh> parts)
    {
        var result = new SimpleMesh[parts.Count];
        var corners = _isGone.Index().Where(triangle => !triangle.Item).SelectMany(triangle => Enumerable.Range(triangle.Index * 3, 3)).Select(corner => _corners[corner]).ToLookup(vertex => _partOf[vertex]);
        var start = 0;
        for (var part = 0; part < parts.Count; part++)
        {
            var (numbers, used, indices) = (new Dictionary<int, int>(), new List<int>(), new List<int>());
            foreach (var vertex in corners[part])
            {
                if (!numbers.TryGetValue(vertex, out var number))
                {
                    numbers.Add(vertex, number = used.Count);
                    used.Add(vertex - start);
                }
                indices.Add(number);
            }
            result[part] = new([.. used], [.. indices]);
            start += parts[part].Places.Length;
        }
        return result;
    }

    /// <summary>Suma kwadratów odległości od płaszczyzn, z wagami.</summary>
    private struct Quadric
    {
        private double _xx, _xy, _xz, _xw, _yy, _yz, _yw, _zz, _zw, _ww;

        public void Add(Vector3 normal, Vector3 point, double weight)
        {
            var (x, y, z) = ((double)normal.X, (double)normal.Y, (double)normal.Z);
            var w = -(x * point.X + y * point.Y + z * point.Z);
            (_xx, _xy, _xz, _xw) = (_xx + weight * x * x, _xy + weight * x * y, _xz + weight * x * z, _xw + weight * x * w);
            (_yy, _yz, _yw) = (_yy + weight * y * y, _yz + weight * y * z, _yw + weight * y * w);
            (_zz, _zw, _ww) = (_zz + weight * z * z, _zw + weight * z * w, _ww + weight * w * w);
        }

        public void Add(Quadric other)
        {
            (_xx, _xy, _xz, _xw) = (_xx + other._xx, _xy + other._xy, _xz + other._xz, _xw + other._xw);
            (_yy, _yz, _yw) = (_yy + other._yy, _yz + other._yz, _yw + other._yw);
            (_zz, _zw, _ww) = (_zz + other._zz, _zw + other._zw, _ww + other._ww);
        }

        public readonly double Measure(Vector3 at)
        {
            var (x, y, z) = ((double)at.X, (double)at.Y, (double)at.Z);
            return Math.Max(0, _xx * x * x + _yy * y * y + _zz * z * z + 2 * (_xy * x * y + _xz * x * z + _yz * y * z + _xw * x + _yw * y + _zw * z) + _ww);
        }
    }
}
