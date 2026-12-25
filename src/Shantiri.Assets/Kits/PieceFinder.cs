using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Znajduje w części kawałek, na który wskazuje kliknięcie. To pomoc edytora, a nie zachowanie gry. Sakiewka albo pasek jest w modelach z gry
/// zwykle osobną bryłą, która tylko styka się z ciałem.
/// </summary>
internal sealed class PieceFinder
{
    // Bryła, która zajmuje więcej części, to jej główna siatka, a nie dodatek. Wtedy decyduje podział na teksturze.
    private const float MainShare = 0.6f;

    // Wierzchołki bliżej siebie, licząc w wielkościach części, leżą w tym samym miejscu. Zapis w edytorze gubi najwyżej tyle.
    private const float SamePlace = 1e-5f;

    // Szwy i guziki są osobnymi bryłami. Znikają razem z tą, na której leżą, więc w całości muszą być tak blisko niej.
    private const float DetailDistance = 0.012f;

    // O tyle wyraźniejsze podobieństwo kości przesądza, na czym leży mała bryła. Poniżej tego decyduje odległość.
    private const float ClearMotion = 0.2f;

    private readonly ReadyPart _part;
    private readonly float _size;
    private readonly List<(int Mesh, int Triangle)> _triangles = [];
    private readonly int[] _numbers;
    private readonly int[] _places;
    private readonly (int, int)[] _textures;
    private readonly Vector3[] _positions;
    private readonly Dictionary<(int, int), List<int>> _edges = [];
    private readonly Dictionary<int, int> _first = [];

    /// <param name="size">Wielkość całego modelu.</param>
    public PieceFinder(ReadyPart part, float size)
    {
        (_part, _size) = (part, size);
        foreach (var (number, mesh) in part.Meshes.Index())
            _triangles.AddRange(Enumerable.Range(0, mesh.Indices.Length / 3).Select(triangle => (number, triangle)));
        _numbers = [.. _triangles.Select(at => part.Meshes[at.Mesh].Numbers[at.Triangle])];
        foreach (var (triangle, number) in _numbers.Index())
            _first.TryAdd(number, triangle);
        ImportedVertex[] corners = [.. _triangles.SelectMany(at => Enumerable.Range(at.Triangle * 3, 3).Select(corner => part.Meshes[at.Mesh].Vertices[part.Meshes[at.Mesh].Indices[corner]]))];
        var known = new Dictionary<(long, long, long), int>();
        _positions = [.. corners.Select(corner => corner.Position)];
        _textures = [.. corners.Select(corner => ((int)MathF.Round(corner.Texture.X * 4096), (int)MathF.Round(corner.Texture.Y * 4096)))];
        _places = [.. _positions.Select(place =>
        {
            var key = (Round(place.X), Round(place.Y), Round(place.Z));
            if (!known.TryGetValue(key, out var number))
                known.Add(key, number = known.Count);
            return number;
        })];
        for (var triangle = 0; triangle < _triangles.Count; triangle++)
            foreach (var (edge, _) in GetEdges(triangle))
                (_edges.TryGetValue(edge, out var users) ? users : _edges[edge] = []).Add(triangle);

        long Round(float value) => (long)MathF.Round(value / (SamePlace * size));
    }

    public int Count => _triangles.Count;

    /// <param name="number">Numer z <see cref="ImportedPart.Numbers"/>.</param>
    /// <param name="radius">Promień pędzla.</param>
    public IReadOnlySet<int> Find(int number, PieceReach reach, float radius)
    {
        if (!_first.TryGetValue(number, out var start))
            return new HashSet<int>();
        IEnumerable<int> found = reach switch
        {
            PieceReach.Material => _triangles.Index().Where(triangle => triangle.Item.Mesh == _triangles[start].Mesh).Select(triangle => triangle.Index),
            PieceReach.Brush => Spread(start, (_, next) => Vector3.Distance(GetCenter(next), GetCenter(start)) <= radius),
            _ => FindPiece(start),
        };
        return found.Select(triangle => _numbers[triangle]).ToHashSet();
    }

    /// <summary>Czy te trójkąty łączą się krawędzią z resztą części.</summary>
    public bool IsJoined(IReadOnlySet<int> numbers) =>
        _edges.Values.Any(users => users.Any(triangle => numbers.Contains(_numbers[triangle])) && users.Any(triangle => !numbers.Contains(_numbers[triangle])));

    private IEnumerable<int> FindPiece(int start)
    {
        var solid = Spread(start, (_, _) => true);
        if (solid.Sum(GetArea) > MainShare * Enumerable.Range(0, _triangles.Count).Sum(GetArea))
            return Spread(start, IsSameOnTexture);
        return [.. solid, .. FindDetails(solid)];
    }

    /// <summary>Mniejsze bryły, które w całości leżą na tej, a nie na sąsiedniej. Szew paska pod sakiewką zostaje na pasku.</summary>
    private IEnumerable<int> FindDetails(List<int> solid)
    {
        var limit = DetailDistance * _size;
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var place in solid.SelectMany(GetCorners))
            (min, max) = (Vector3.Min(min, place - new Vector3(limit)), Vector3.Max(max, place + new Vector3(limit)));
        var (surface, area) = (CreateSurface(solid), solid.Sum(GetArea));
        var seen = solid.ToHashSet();
        var (small, large) = (new List<List<int>>(), new List<int>());
        for (var start = 0; start < _triangles.Count; start++)
        {
            if (seen.Contains(start))
                continue;
            var other = Spread(start, (_, _) => true);
            seen.UnionWith(other);
            if (other.Sum(GetArea) * 2 >= area)
                large.AddRange(other.Where(triangle => GetCorners(triangle).Any(IsInside)));
            else if (other.SelectMany(GetCorners).All(IsInside))
                small.Add(other);
        }
        var rest = large.Count == 0 ? null : CreateSurface(large);
        var (motion, restMotion) = (FindMotion(solid), FindMotion(large));
        return small.Where(other =>
        {
            Vector3[] places = [.. other.SelectMany(GetCorners).Distinct()];
            float[] distances = [.. places.Select(place => Measure(surface, place))];
            if (distances.Any(distance => distance > limit))
                return false;
            // Rzemień sakiewki dotyka też paska, ale rusza się z sakiewką.
            var own = FindMotion(other);
            var closer = Compare(own, motion) - Compare(own, restMotion);
            return rest is null || (Math.Abs(closer) > ClearMotion ? closer > 0 : distances.Average() <= places.Average(place => Measure(rest, place)));
        }).SelectMany(other => other);

        bool IsInside(Vector3 place) => Vector3.Max(place, min) == place && Vector3.Min(place, max) == place;

        BodySurface CreateSurface(List<int> triangles) => new([.. triangles.SelectMany(GetCorners).Select(place => (place, Vector3.UnitZ))]);

        static float Compare(Dictionary<int, float> one, Dictionary<int, float> other) => one.Sum(bone => Math.Min(bone.Value, other.GetValueOrDefault(bone.Key)));

        static float Measure(BodySurface surface, Vector3 place)
        {
            var (triangle, share) = surface.FindNearest(place);
            return Vector3.Distance(surface.GetCorner(triangle * 3) * share.X + surface.GetCorner(triangle * 3 + 1) * share.Y + surface.GetCorner(triangle * 3 + 2) * share.Z, place);
        }
    }

    /// <summary>Kości, które ruszają tymi trójkątami, i ich udziały, razem 1. Puste, gdy część nie ma kości.</summary>
    private Dictionary<int, float> FindMotion(List<int> triangles)
    {
        var bones = new Dictionary<int, float>();
        foreach (var (number, triangle) in triangles.Select(triangle => _triangles[triangle]))
            foreach (var influence in Enumerable.Range(triangle * 3, 3).SelectMany(corner => _part.Meshes[number].Vertices[_part.Meshes[number].Indices[corner]].Skin))
                bones[influence.Joint] = bones.GetValueOrDefault(influence.Joint) + influence.Weight;
        var total = bones.Values.Sum();
        return total <= 0 ? [] : bones.ToDictionary(bone => bone.Key, bone => bone.Value / total);
    }

    /// <summary>Trójkąty, do których można dojść od pierwszego przez wspólne krawędzie.</summary>
    private List<int> Spread(int start, Func<int, int, bool> isAllowed)
    {
        var (found, seen) = (new List<int> { start }, new HashSet<int> { start });
        for (var i = 0; i < found.Count; i++)
            foreach (var next in GetEdges(found[i]).SelectMany(edge => _edges[edge.Places]))
                if (!seen.Contains(next) && isAllowed(found[i], next))
                {
                    seen.Add(next);
                    found.Add(next);
                }
        return found;
    }

    private bool IsSameOnTexture(int a, int b) => _triangles[a].Mesh == _triangles[b].Mesh && GetEdges(a).Any(edge => GetEdges(b).Any(other => other == edge));

    private IEnumerable<((int, int) Places, ((int, int), (int, int)) Textures)> GetEdges(int triangle)
    {
        for (var corner = 0; corner < 3; corner++)
        {
            var (a, b) = (triangle * 3 + corner, triangle * 3 + (corner + 1) % 3);
            if (_places[a] > _places[b])
                (a, b) = (b, a);
            if (_places[a] != _places[b])
                yield return ((_places[a], _places[b]), (_textures[a], _textures[b]));
        }
    }

    private IEnumerable<Vector3> GetCorners(int triangle) => Enumerable.Range(triangle * 3, 3).Select(corner => _positions[corner]);

    private Vector3 GetCenter(int triangle) => (_positions[triangle * 3] + _positions[triangle * 3 + 1] + _positions[triangle * 3 + 2]) / 3;

    private float GetArea(int triangle) => Vector3.Cross(_positions[triangle * 3 + 1] - _positions[triangle * 3], _positions[triangle * 3 + 2] - _positions[triangle * 3]).Length();
}
