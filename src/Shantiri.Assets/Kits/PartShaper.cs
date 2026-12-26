using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Wydłuża, pogrubia, zwęża i wygina część według <see cref="KitShape"/>. To pomoc edytora, a nie zachowanie gry: gra dostaje gotową siatkę.
/// Wagi kości i miejsca na teksturze zostają.
/// </summary>
internal static class PartShaper
{
    // Broń z gry ma mało trójkątów, a zgina się tylko w wierzchołkach. Dłuższe boki dostają więc nowe w środku.
    private const float LongestSide = 1 / 14f;
    private const int MostSplits = 5;

    // Gęsta część ma już dość wierzchołków, a gra przyjmuje najwyżej 65 535.
    private const int EnoughVertices = 30_000;

    /// <summary>Na takim odcinku osi zmiana szerokości narasta, żeby przy nieruchomej rękojeści nie było progu.</summary>
    private const float Ramp = 0.08f;

    /// <summary>Koniec zwężony całkiem do punktu gubiłby normalne.</summary>
    private const float Thinnest = 0.02f;

    /// <summary>Wierzchołek ma w grze najwyżej cztery kości.</summary>
    // H5-Render: docs/pseudocode/skinning.md
    private const int MaxBones = 4;

    /// <param name="edge">Punkty krawędzi cięcia, które zostają na miejscu. Puste, gdy część żadnej nie ma.</param>
    /// <param name="reach">W tej odległości od krawędzi działa już cała zmiana.</param>
    public static ReadyPart Shape(ReadyPart part, KitShape shape, IReadOnlyList<Vector3> edge, float reach)
    {
        if (shape.IsOriginal || part.Meshes.Count == 0)
            return part;
        var index = edge.Count == 0 ? null : new PointIndex(edge);
        var bender = new Bender(shape);
        // Zmiana równa na całej długości nie potrzebuje nowych wierzchołków.
        var isEven = shape.Bend == 0 && shape.Taper == 0 && shape.From == 0 && index is null;
        return part with
        {
            Pivot = PartPlacer.FindCenter(part),
            Meshes = [.. part.Meshes.Select(mesh => isEven ? mesh : Split(mesh, bender, FindShare)).Select(mesh => mesh with
            {
                Vertices = mesh.Vertices.AsParallel().AsOrdered().Select(vertex => FindShare(vertex.Position) is > 0 and var share ? Move(vertex, bender, share, shape.Along.Length() * 1e-4f) : vertex).ToArray(),
            })],
        };

        float FindShare(Vector3 place) => index is null ? 1 : Smooth(Vector3.Distance(place, edge[index.FindNearest(place)]) / Math.Max(1e-6f, reach));
    }

    /// <summary>Kształt z osią dopasowaną do części. Oś przechodzi przez jej środek i ma jej długość.</summary>
    /// <param name="axis">Null oznacza, że program wybiera: długa część zmienia się wzdłuż siebie, a pozostałe od dołu do góry.</param>
    /// <param name="edge">Punkty krawędzi cięcia. Oś zaczyna się po ich stronie, bo tam część trzyma się reszty modelu.</param>
    public static KitShape Fit(ReadyPart part, KitShape shape, KitAxis? axis, IReadOnlyList<Vector3> edge, SkeletonContent? skeleton)
    {
        Vector3[] places = [.. part.Meshes.SelectMany(mesh => mesh.Vertices).Select(vertex => vertex.Position)];
        if (places.Length == 0)
            return shape;
        var longest = EffectPlacer.FindDirection(part, skeleton, out var isLong);
        var chosen = axis ?? (isLong ? KitAxis.Part : KitAxis.Height);
        var way = chosen switch { KitAxis.Part => longest, KitAxis.Side => Vector3.UnitX, KitAxis.Depth => Vector3.UnitY, _ => Vector3.UnitZ };
        var (min, max) = (places.Min(place => Vector3.Dot(place, way)), places.Max(place => Vector3.Dot(place, way)));
        if (edge.Count > 0 && edge.Average(place => Vector3.Dot(place, way)) > (min + max) / 2)
            (way, min, max) = (-way, -max, -min);
        var middle = PartPlacer.FindMiddle(part);
        return shape.WithAxis(chosen, middle + way * (min - Vector3.Dot(middle, way)), way * Math.Max(max - min, 1e-4f));
    }

    private static ImportedVertex Move(ImportedVertex vertex, Bender bender, float share, float step)
    {
        var side = Vector3.Normalize(Vector3.Cross(vertex.Normal, Math.Abs(vertex.Normal.X) < 0.7f ? Vector3.UnitX : Vector3.UnitY));
        var other = Vector3.Cross(vertex.Normal, side);
        // Normalna to iloczyn dwóch przesuniętych kierunków stycznych.
        var normal = Vector3.Cross(Find(vertex.Position + side * step) - Find(vertex.Position - side * step), Find(vertex.Position + other * step) - Find(vertex.Position - other * step));
        return vertex with { Position = Find(vertex.Position), Normal = normal.LengthSquared() > 0 && float.IsFinite(normal.LengthSquared()) ? Vector3.Normalize(normal) : vertex.Normal };

        Vector3 Find(Vector3 place) => Vector3.Lerp(place, bender.Move(place), share);
    }

    /// <summary>Dzieli boki, które zajmują za duży odcinek osi. Decyduje sam bok, więc sąsiednie trójkąty dzielą go tak samo i nie powstaje szpara.</summary>
    private static ImportedPart Split(ImportedPart mesh, Bender bender, Func<Vector3, float> findShare)
    {
        for (var step = 0; step < MostSplits && mesh.Vertices.Length < EnoughVertices; step++)
        {
            var vertices = mesh.Vertices.ToList();
            var places = vertices.Select(vertex => (At: bender.Measure(vertex.Position), IsFixed: findShare(vertex.Position) == 0)).ToArray();
            var (middles, indices, numbers) = (new Dictionary<(int, int), int>(), new List<int>(), new List<int>());
            for (var triangle = 0; triangle < mesh.Indices.Length / 3; triangle++)
            {
                var (a, b, c) = (mesh.Indices[triangle * 3], mesh.Indices[triangle * 3 + 1], mesh.Indices[triangle * 3 + 2]);
                var (ab, bc, ca) = (Cut(a, b), Cut(b, c), Cut(c, a));
                // Trójkąt obraca się tak, żeby zostały trzy przypadki: jeden, dwa albo trzy podzielone boki.
                for (var turn = 0; turn < 2 && !(ab >= 0 && (bc >= 0 || ca < 0)); turn++)
                    (a, b, c, ab, bc, ca) = (b, c, a, bc, ca, ab);
                if (ab < 0)
                    Add(a, b, c);
                else if (bc < 0)
                {
                    Add(a, ab, c);
                    Add(ab, b, c);
                }
                else if (ca < 0)
                {
                    Add(ab, b, bc);
                    Add(a, ab, bc);
                    Add(a, bc, c);
                }
                else
                {
                    Add(a, ab, ca);
                    Add(ab, b, bc);
                    Add(ca, bc, c);
                    Add(ab, bc, ca);
                }

                void Add(int first, int second, int third)
                {
                    indices.AddRange([first, second, third]);
                    if (mesh.Numbers.Length > 0)
                        numbers.Add(mesh.Numbers[triangle]);
                }
            }
            if (middles.Count == 0)
                break;
            mesh = mesh with { Vertices = [.. vertices], Indices = [.. indices], Numbers = [.. numbers] };

            int Cut(int from, int to)
            {
                if (Math.Abs(places[from].At - places[to].At) <= LongestSide || Math.Max(places[from].At, places[to].At) <= bender.From || places[from].IsFixed && places[to].IsFixed)
                    return -1;
                var key = from < to ? (from, to) : (to, from);
                if (!middles.TryGetValue(key, out var middle))
                {
                    middles.Add(key, middle = vertices.Count);
                    vertices.Add(FindMiddle(mesh.Vertices[key.Item1], mesh.Vertices[key.Item2]));
                }
                return middle;
            }
        }
        return mesh;
    }

    private static ImportedVertex FindMiddle(ImportedVertex a, ImportedVertex b)
    {
        var normal = a.Normal + b.Normal;
        return new((a.Position + b.Position) / 2, normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : a.Normal, (a.Texture + b.Texture) / 2, (a.Texture2 + b.Texture2) / 2, FindSkin(a.Skin, b.Skin));
    }

    private static GltfInfluence[] FindSkin(GltfInfluence[] a, GltfInfluence[] b)
    {
        if (a.Length == 0 || b.Length == 0 || a.AsSpan().SequenceEqual(b))
            return a.Length == 0 ? b : a;
        var found = a.Concat(b).GroupBy(influence => influence.Joint, influence => influence.Weight).Select(bone => new GltfInfluence(bone.Key, bone.Sum())).OrderByDescending(influence => influence.Weight).Take(MaxBones).ToArray();
        var sum = found.Sum(influence => influence.Weight);
        return [.. found.Select(influence => influence with { Weight = influence.Weight / sum })];
    }

    private static float Smooth(float value) => Math.Clamp(value, 0, 1) is var x ? x * x * (3 - 2 * x) : 0;

    /// <summary>Liczy, dokąd trafia punkt.</summary>
    private sealed class Bender
    {
        private readonly KitShape _shape;
        private readonly Vector3 _axis, _side, _across;
        private readonly float _size, _curve;

        public Bender(KitShape shape)
        {
            _shape = shape;
            (_size, From) = (shape.Along.Length(), Math.Clamp(shape.From, 0, KitShape.MostFrom));
            _axis = shape.Along / _size;
            // Miecz i kapelusz wyginają się najpierw do przodu, czyli tam, gdzie patrzy model, a potem dookoła osi.
            var front = -Vector3.UnitY - _axis * Vector3.Dot(-Vector3.UnitY, _axis);
            if (front.LengthSquared() < 0.01f)
                front = Vector3.UnitZ - _axis * _axis.Z;
            _side = Vector3.TransformNormal(Vector3.Normalize(front), Matrix4x4.CreateFromAxisAngle(_axis, shape.Turn * MathF.PI / 180));
            _across = Vector3.Cross(_axis, _side);
            _curve = shape.Bend * MathF.PI / 180 / ((1 - From) * _size * shape.Length);
        }

        public float From { get; }

        /// <summary>Miejsce na osi: 0 to jej początek, a 1 koniec.</summary>
        public float Measure(Vector3 place) => Vector3.Dot(place - _shape.Start, _axis) / _size;

        public Vector3 Move(Vector3 place)
        {
            var at = Measure(place);
            var changed = at - From;
            // Przy zmianie całej części liczy się też to, co wystaje przed początek osi.
            var width = From <= 0 ? 1 : Smooth(changed / Ramp);
            if (width <= 0)
                return place;
            var away = place - _shape.Start - _axis * (at * _size);
            away *= (1 + (_shape.Width - 1) * width) * Math.Max(Thinnest, 1 + _shape.Taper * Math.Clamp(changed / (1 - From), 0, 1));
            var root = _shape.Start + _axis * (From * _size);
            var along = changed * _size * _shape.Length;
            if (Math.Abs(_curve) < 1e-9f || along <= 0)
                return root + _axis * along + away;
            var angle = along * _curve;
            var (sin, cos) = MathF.SinCos(angle);
            // Oś idzie po łuku, a przekrój obraca się razem z nią.
            var center = root + _axis * (sin / _curve) + _side * ((1 - cos) / _curve);
            var (lean, rest) = (Vector3.Dot(away, _side), Vector3.Dot(away, _across));
            return center + (_side * cos - _axis * sin) * lean + _across * rest;
        }
    }
}
