using System.Numerics;
using Shantiri.Assets.Exchange;

namespace Shantiri.Assets.Kits;

/// <summary>Miejsce na krawędzi cięcia i wszystko, co ma tam model z gry po stronie wyciętej części.</summary>
internal sealed record EdgePoint(Vector3 Position, IReadOnlyList<(Vector3 Normal, GltfInfluence[] Skin)> Vertices);

/// <summary>
/// Krawędź, wzdłuż której wycięto jedno miejsce. Nowa część zamyka się bez szpary i nie rozchodzi w ruchu, gdy ma wierzchołki w tych samych
/// punktach i z tymi samymi wagami kości co część z gry.
/// </summary>
internal sealed class CutEdge
{
    // Dalej od krawędzi nie leży już brzeg części, tylko coś innego, na przykład dół kaptura.
    private const float PullDistance = 0.06f;

    // Tyle gubi zapis w edytorze. Przy takiej różnicy szpary i tak nie widać, ale punkt wraca dokładnie na swoje miejsce.
    private const float SameDistance = 5e-4f;
    private const float SameWeights = 0.05f;
    private const float SameNormal = 0.5f; // cos 60°. Ostrzejsza różnica to zamierzona krawędź, a nie ślad po edytorze.

    private readonly EdgePoint[] _points;
    private readonly (Vector3 From, Vector3 To)[] _lines;
    private readonly PointIndex _index;
    private readonly float _size;

    public CutEdge(ExchangeSource source, KitMesh mesh, byte[] cut, int slot, float size)
    {
        _size = size;
        var (inside, outside) = (new Dictionary<int, HashSet<(int Part, int Vertex)>>(), new HashSet<int>());
        for (var triangle = 0; triangle < mesh.Count; triangle++)
            for (var corner = 0; corner < 3; corner++)
            {
                var place = mesh.Corners[triangle * 3 + corner];
                if (cut[triangle] != slot)
                {
                    outside.Add(place);
                    continue;
                }
                if (!inside.TryGetValue(place, out var vertices))
                    inside.Add(place, vertices = []);
                var part = mesh.PartOf[triangle];
                vertices.Add((part, source.Parts[part].Content.Indices[mesh.GetLocal(triangle) * 3 + corner]));
            }
        _points = [.. inside.Where(entry => outside.Contains(entry.Key)).OrderBy(entry => entry.Key).Select(entry => new EdgePoint(mesh.Places[entry.Key],
            [.. entry.Value.Select(vertex => (source.Parts[vertex.Part].Content, vertex.Vertex)).Select(vertex => (Vector3.Normalize(vertex.Content.Vertices[vertex.Vertex].Normal),
                vertex.Content.Skin.Length == 0 ? [] : ModelExporter.ReadInfluences(vertex.Content.Skin[vertex.Vertex]).ToArray()))]))];
        _index = new([.. _points.Select(point => point.Position)]);
        var (inner, outer) = (FindSides(triangle => cut[triangle] == slot), FindSides(triangle => cut[triangle] != slot));
        _lines = [.. inner.Where(outer.Contains).Select(side => (mesh.Places[side.Item1], mesh.Places[side.Item2]))];

        HashSet<(int, int)> FindSides(Func<int, bool> isWanted) => [.. Enumerable.Range(0, mesh.Count).Where(isWanted).SelectMany(triangle => Enumerable.Range(0, 3)
            .Select(corner => (A: mesh.Corners[triangle * 3 + corner], B: mesh.Corners[triangle * 3 + (corner + 1) % 3]))).Select(side => (Math.Min(side.A, side.B), Math.Max(side.A, side.B)))];
    }

    public int Count => _points.Length;
    public IReadOnlyList<Vector3> Places => [.. _points.Select(point => point.Position)];

    /// <summary>Ile punktów krawędzi ma wierzchołek którejś z tych części.</summary>
    public int CountMatches(IEnumerable<ImportedPart> parts) => FindMatches(parts).Count;

    /// <summary>Dopasowuje brzeg części do krawędzi.</summary>
    /// <param name="isPulled">Przesuwa też to, co leży dalej, a brakujące punkty dokłada.</param>
    /// <param name="open">Ile punktów krawędzi nadal nie ma odpowiednika.</param>
    /// <param name="reweighted">W ilu punktach były inne wagi kości.</param>
    public ImportedPart[] Fit(IReadOnlyList<ImportedPart> parts, bool isPulled, out int open, out int reweighted)
    {
        var meshes = parts.Select(part => new EditedPart(part)).ToArray();
        if (isPulled && FindMatches(parts).Count < _points.Length)
            Pull(meshes);
        var (matched, changed) = (new HashSet<int>(), new HashSet<int>());
        foreach (var mesh in meshes)
            for (var i = 0; i < mesh.Vertices.Count; i++)
                if (FindPoint(mesh.Vertices[i].Position) is >= 0 and var point)
                {
                    matched.Add(point);
                    if (mesh.Vertices[i].Skin.Length > 0 && _points[point].Vertices.Min(vertex => Compare(vertex.Skin, mesh.Vertices[i].Skin)) > SameWeights)
                        changed.Add(point);
                    mesh.Vertices[i] = Snap(mesh.Vertices[i], _points[point]);
                }
        (open, reweighted) = (_points.Length - matched.Count, changed.Count);
        return [.. meshes.Select(mesh => mesh.Write())];
    }

    private HashSet<int> FindMatches(IEnumerable<ImportedPart> parts) =>
        [.. parts.SelectMany(part => part.Vertices).Select(vertex => FindPoint(vertex.Position)).Where(point => point >= 0)];

    /// <summary>Punkt krawędzi w tym miejscu albo -1.</summary>
    // Szuka tylko tuż obok, bo prawie wszystkie wierzchołki gęstej części leżą daleko od krawędzi.
    private int FindPoint(Vector3 place)
    {
        var (found, best) = (-1, float.MaxValue);
        foreach (var point in _index.Find(place, SameDistance * _size))
            if (Vector3.Distance(_points[point].Position, place) is var distance && (distance < best || distance == best && point < found))
                (found, best) = (point, distance);
        return found;
    }

    private static ImportedVertex Snap(ImportedVertex vertex, EdgePoint point)
    {
        var nearest = point.Vertices.MaxBy(known => Vector3.Dot(known.Normal, vertex.Normal));
        return vertex with { Position = point.Position, Skin = nearest.Skin, Normal = Vector3.Dot(nearest.Normal, vertex.Normal) >= SameNormal ? nearest.Normal : vertex.Normal };
    }

    private static float Compare(GltfInfluence[] a, GltfInfluence[] b) => a.Concat(b).Select(influence => influence.Joint).Distinct()
        .Sum(bone => Math.Abs(a.Where(influence => influence.Joint == bone).Sum(influence => influence.Weight) - b.Where(influence => influence.Joint == bone).Sum(influence => influence.Weight)));

    /// <summary>
    /// Zamyka szpary: najpierw przesuwa najbliższe wierzchołki brzegu, potem dokłada punkty, dla których ich zabrakło, a na końcu ściąga na krawędź
    /// wierzchołki, które na tym samym brzegu zostały luzem.
    /// </summary>
    private void Pull(EditedPart[] meshes)
    {
        var limit = PullDistance * _size;
        var rim = FindRim(meshes);
        // Przesunięcia i podziały zostają w tych miejscach, więc dalej wystarczy patrzeć na trójkąty, które mają w nich krawędź.
        var near = rim.SelectMany(edge => new[] { edge.From, edge.To }).Concat(Places).ToHashSet();
        foreach (var mesh in meshes)
            mesh.Watch(near);
        var loose = rim.SelectMany(edge => new[] { edge.From, edge.To }).Distinct().Where(place => FindPoint(place) < 0).ToHashSet();
        var taken = FindMatches(meshes.Select(mesh => mesh.Write()));
        var pulled = new HashSet<Vector3>(taken.Select(point => _points[point].Position));
        foreach (var (point, place) in Enumerable.Range(0, _points.Length).Where(point => !taken.Contains(point))
            .SelectMany(point => loose.Where(place => Vector3.Distance(place, _points[point].Position) <= limit).Select(place => (Point: point, Place: place)))
            .OrderBy(pair => Vector3.Distance(pair.Place, _points[pair.Point].Position)).ThenBy(pair => pair.Point).ToArray())
            if (!taken.Contains(point) && loose.Remove(place))
            {
                taken.Add(point);
                pulled.Add(_points[point].Position);
                foreach (var mesh in meshes)
                    mesh.Move(place, _points[point].Position);
            }

        foreach (var point in Enumerable.Range(0, _points.Length).Where(point => !taken.Contains(point)))
        {
            var place = _points[point].Position;
            var nearest = FindRim(meshes, near).Select(edge => (Edge: edge, Distance: GetDistance(place, edge.From, edge.To))).OrderBy(edge => edge.Distance).FirstOrDefault();
            if (nearest.Edge.Mesh is null || nearest.Distance > limit)
                continue;
            nearest.Edge.Mesh.Split(nearest.Edge.Triangle, nearest.Edge.Corner, place);
            pulled.Add(place);
        }

        // Inny otwór tej samej części, na przykład dół rękawa, zostaje: liczy się tylko brzeg, który już styka się z krawędzią.
        for (var isChanged = true; isChanged;)
        {
            isChanged = false;
            foreach (var edge in FindRim(meshes, near))
            {
                var place = pulled.Contains(edge.From) && !pulled.Contains(edge.To) ? edge.To : pulled.Contains(edge.To) && !pulled.Contains(edge.From) ? edge.From : (Vector3?)null;
                if (place is not { } free || FindPoint(free) >= 0 || !_lines.Any(line => GetDistance(free, line.From, line.To) <= limit))
                    continue;
                var target = _points.MinBy(point => Vector3.Distance(point.Position, free))!;
                foreach (var mesh in meshes)
                    mesh.Move(free, target.Position);
                isChanged = true;
                break;
            }
        }
    }

    private static float GetDistance(Vector3 place, Vector3 from, Vector3 to)
    {
        var along = to - from;
        var part = along.LengthSquared() > 0 ? Math.Clamp(Vector3.Dot(place - from, along) / along.LengthSquared(), 0, 1) : 0;
        return Vector3.Distance(place, from + along * part);
    }

    /// <summary>Krawędzie, które mają trójkąt tylko z jednej strony.</summary>
    /// <param name="near">Miejsca z <see cref="EditedPart.Watch"/>. Krawędzie, które nie leżą między nimi, się nie liczą.</param>
    private static List<RimEdge> FindRim(EditedPart[] meshes, HashSet<Vector3>? near = null)
    {
        var edges = new Dictionary<(Vector3, Vector3), (RimEdge Edge, int Count)>();
        foreach (var mesh in meshes)
            foreach (var i in mesh.Watched)
            {
                var (from, to) = (mesh.GetPlace(i), mesh.GetPlace(i / 3 * 3 + (i + 1) % 3));
                if (from == to || near is not null && !(near.Contains(from) && near.Contains(to)))
                    continue;
                var key = edges.ContainsKey((to, from)) ? (to, from) : (from, to);
                edges[key] = edges.TryGetValue(key, out var known) ? (known.Edge, known.Count + 1) : (new(mesh, i / 3, i % 3, from, to), 1);
            }
        return [.. edges.Values.Where(edge => edge.Count == 1).Select(edge => edge.Edge)];
    }

    private readonly record struct RimEdge(EditedPart Mesh, int Triangle, int Corner, Vector3 From, Vector3 To);

    private sealed class EditedPart(ImportedPart part)
    {
        public List<ImportedVertex> Vertices { get; } = [.. part.Vertices];
        public List<int> Indices { get; } = [.. part.Indices];
        private readonly List<int> _numbers = [.. part.Numbers];

        /// <summary>Rogi trójkątów, na które patrzy szukanie brzegu.</summary>
        public List<int> Watched { get; private set; } = [.. Enumerable.Range(0, part.Indices.Length)];

        /// <summary>Zostawia trójkąty, które mają krawędź między tymi miejscami. Wierzchołki spoza nich nie mogą się już przesunąć.</summary>
        public void Watch(HashSet<Vector3> places) => Watched = [.. Watched.Where(corner =>
        {
            var first = corner / 3 * 3;
            return Enumerable.Range(first, 3).Count(other => places.Contains(GetPlace(other))) > 1;
        })];

        public Vector3 GetPlace(int corner) => Vertices[Indices[corner]].Position;

        public void Move(Vector3 from, Vector3 to)
        {
            if (from == to || !Places.Remove(from, out var moved))
                return;
            foreach (var i in moved)
                Vertices[i] = Vertices[i] with { Position = to };
            if (Places.TryGetValue(to, out var known))
                known.AddRange(moved);
            else
                Places.Add(to, moved);
        }

        /// <summary>Wierzchołki w każdym miejscu.</summary>
        private Dictionary<Vector3, List<int>> Places
        {
            get
            {
                if (field is not null)
                    return field;
                var places = new Dictionary<Vector3, List<int>>();
                for (var i = 0; i < Vertices.Count; i++)
                    AddPlace(places, i);
                return field = places;
            }
        }

        private void AddPlace(Dictionary<Vector3, List<int>> places, int vertex)
        {
            if (!places.TryGetValue(Vertices[vertex].Position, out var known))
                places.Add(Vertices[vertex].Position, known = []);
            known.Add(vertex);
        }

        /// <summary>Dzieli trójkąt na dwa nowym punktem na jego krawędzi.</summary>
        public void Split(int triangle, int corner, Vector3 place)
        {
            var (a, b, c) = (Indices[triangle * 3 + corner], Indices[triangle * 3 + (corner + 1) % 3], Indices[triangle * 3 + (corner + 2) % 3]);
            var (from, to) = (Vertices[a], Vertices[b]);
            var along = to.Position - from.Position;
            var part = Math.Clamp(Vector3.Dot(place - from.Position, along) / along.LengthSquared(), 0, 1);
            var normal = Vector3.Lerp(from.Normal, to.Normal, part);
            var places = Places;
            Vertices.Add(new(place, normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : from.Normal, Vector2.Lerp(from.Texture, to.Texture, part), Vector2.Lerp(from.Texture2, to.Texture2, part), from.Skin));
            var middle = Vertices.Count - 1;
            AddPlace(places, middle);
            (Indices[triangle * 3], Indices[triangle * 3 + 1], Indices[triangle * 3 + 2]) = (a, middle, c);
            Indices.AddRange([middle, b, c]);
            if (_numbers.Count > 0)
                _numbers.Add(_numbers[triangle]); // Obie połowy znikają i wracają razem.
            Watched.AddRange([Indices.Count - 3, Indices.Count - 2, Indices.Count - 1]);
        }

        public ImportedPart Write()
        {
            var (indices, numbers) = (new List<int>(Indices.Count), new List<int>(_numbers.Count));
            for (var i = 0; i < Indices.Count; i += 3)
            {
                if (GetPlace(i) == GetPlace(i + 1) || GetPlace(i + 1) == GetPlace(i + 2) || GetPlace(i) == GetPlace(i + 2))
                    continue;
                indices.AddRange([Indices[i], Indices[i + 1], Indices[i + 2]]);
                if (_numbers.Count > 0)
                    numbers.Add(_numbers[i / 3]);
            }
            return part with { Vertices = [.. Vertices], Indices = [.. indices], Numbers = [.. numbers] };
        }
    }
}
