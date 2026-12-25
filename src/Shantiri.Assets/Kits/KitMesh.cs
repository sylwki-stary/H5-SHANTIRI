using System.Numerics;
using System.Security.Cryptography;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Trójkąty wszystkich części modelu pod wspólną numeracją, razem z sąsiedztwem. Sąsiadują te, które mają wspólną krawędź w tym samym miejscu,
/// bo na szwach tekstury i ostrych krawędziach plik gry ma w jednym miejscu kilka wierzchołków.
/// </summary>
internal sealed class KitMesh
{
    private readonly IReadOnlyList<SourcePart> _parts;
    private readonly int[] _starts;

    public KitMesh(IReadOnlyList<SourcePart> parts)
    {
        _parts = parts;
        _starts = new int[parts.Count];
        for (var i = 1; i < parts.Count; i++)
            _starts[i] = _starts[i - 1] + parts[i - 1].Content.Indices.Length / 3;
        Count = parts.Sum(part => part.Content.Indices.Length / 3);

        var places = new Dictionary<(int Mesh, Vector3 Place), int>();
        (Corners, PartOf) = (new int[Count * 3], new int[Count]);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (index, part) in parts.Index())
        {
            hash.AppendData(BitConverter.GetBytes(part.Number));
            for (var i = 0; i < part.Content.Indices.Length; i++)
            {
                var place = part.Content.Vertices[part.Content.Indices[i]].Position;
                foreach (var value in new[] { place.X, place.Y, place.Z })
                    hash.AppendData(BitConverter.GetBytes(value));
                if (!places.TryGetValue((part.Mesh, place), out var number))
                    places.Add((part.Mesh, place), number = places.Count);
                Corners[_starts[index] * 3 + i] = number;
                PartOf[_starts[index] + i / 3] = index;
            }
        }
        Places = [.. places.Keys.Select(key => key.Place)];
        Size = Places.Length == 0 ? 0 : Vector3.Distance(Places.Aggregate(Vector3.Min), Places.Aggregate(Vector3.Max));
        Shape = Convert.ToHexString(hash.GetHashAndReset())[..16];

        var edges = new Dictionary<(int, int), List<int>>();
        for (var triangle = 0; triangle < Count; triangle++)
            foreach (var edge in GetEdges(triangle))
                if (edges.TryGetValue(edge, out var users))
                    users.Add(triangle);
                else
                    edges.Add(edge, [triangle]);
        Neighbors = [.. Enumerable.Range(0, Count).Select(triangle => GetEdges(triangle).SelectMany(edge => edges[edge]).Where(other => other != triangle).Distinct().ToArray())];
    }

    public int Count { get; }

    /// <summary>Skrót miejsc wszystkich trójkątów.</summary>
    public string Shape { get; }

    /// <summary>Różne miejsca, w których są wierzchołki.</summary>
    public Vector3[] Places { get; }

    /// <summary>Przekątna całego modelu.</summary>
    public float Size { get; }

    /// <summary>Po trzy numery miejsc na trójkąt.</summary>
    public int[] Corners { get; }

    /// <summary>Numer części modelu, do której należy trójkąt.</summary>
    public int[] PartOf { get; }
    public int[][] Neighbors { get; }

    /// <summary>Numer siatki, do której należy trójkąt. Siatka z kilkoma materiałami ma kilka części.</summary>
    public int GetMesh(int triangle) => _parts[PartOf[triangle]].Mesh;

    /// <summary>Numer trójkąta w jego części.</summary>
    public int GetLocal(int triangle) => triangle - _starts[PartOf[triangle]];

    public int GetGlobal(int part, int triangle) => _starts[part] + triangle;

    public Vector3 GetCenter(int triangle) => (Places[Corners[triangle * 3]] + Places[Corners[triangle * 3 + 1]] + Places[Corners[triangle * 3 + 2]]) / 3;

    public float GetArea(int triangle)
    {
        var (a, b, c) = (Places[Corners[triangle * 3]], Places[Corners[triangle * 3 + 1]], Places[Corners[triangle * 3 + 2]]);
        return Vector3.Cross(b - a, c - a).Length() / 2;
    }

    public IEnumerable<(int Bone, float Weight)> GetWeights(int triangle)
    {
        var part = _parts[PartOf[triangle]].Content;
        if (part.Skin.Length == 0)
            yield break;
        for (var corner = 0; corner < 3; corner++)
            foreach (var (bone, weight) in ModelExporter.ReadInfluences(part.Skin[part.Indices[GetLocal(triangle) * 3 + corner]]))
                yield return (bone, weight);
    }

    /// <summary>Dzieli trójkąty na kawałki, w których można przejść z jednego na drugi przez wspólne krawędzie.</summary>
    /// <param name="isJoined">Czy wolno przejść między tymi dwoma sąsiadami.</param>
    public List<List<int>> FindIslands(Func<int, int, bool> isJoined)
    {
        var (result, seen) = (new List<List<int>>(), new bool[Count]);
        for (var start = 0; start < Count; start++)
        {
            if (seen[start])
                continue;
            var island = new List<int> { start };
            seen[start] = true;
            for (var i = 0; i < island.Count; i++)
                foreach (var next in Neighbors[island[i]])
                    if (!seen[next] && isJoined(island[i], next))
                    {
                        seen[next] = true;
                        island.Add(next);
                    }
            result.Add(island);
        }
        return result;
    }

    private IEnumerable<(int, int)> GetEdges(int triangle)
    {
        for (var corner = 0; corner < 3; corner++)
        {
            var (a, b) = (Corners[triangle * 3 + corner], Corners[triangle * 3 + (corner + 1) % 3]);
            if (a != b)
                yield return a < b ? (a, b) : (b, a);
        }
    }
}
