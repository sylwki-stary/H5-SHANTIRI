using System.Numerics;
using System.Runtime.InteropServices;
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
            hash.AppendData(MemoryMarshal.AsBytes<Vector3>([.. part.Content.Indices.Select(vertex => part.Content.Vertices[vertex].Position)]));
            for (var i = 0; i < part.Content.Indices.Length; i++)
            {
                var place = part.Content.Vertices[part.Content.Indices[i]].Position;
                if (!places.TryGetValue((part.Mesh, place), out var number))
                    places.Add((part.Mesh, place), number = places.Count);
                Corners[_starts[index] * 3 + i] = number;
                PartOf[_starts[index] + i / 3] = index;
            }
        }
        Places = [.. places.Keys.Select(key => key.Place)];
        Size = Places.Length == 0 ? 0 : Vector3.Distance(Places.Aggregate(Vector3.Min), Places.Aggregate(Vector3.Max));
        Shape = Convert.ToHexString(hash.GetHashAndReset())[..16];

        Neighbors = FindNeighbors();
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

    private int[][] FindNeighbors()
    {
        // Każda krawędź ma numer, a jej trójkąty leżą obok siebie w jednej tablicy. Osobna lista na krawędź to przy gęstym modelu milion list.
        var numbers = new Dictionary<(int, int), int>(Count * 3 / 2);
        var (edges, starts) = (new int[Count * 3], new List<int> { 0 });
        for (var corner = 0; corner < edges.Length; corner++)
        {
            edges[corner] = -1;
            if (FindEdge(corner) is not { } edge)
                continue;
            if (!numbers.TryGetValue(edge, out var number))
            {
                numbers.Add(edge, number = numbers.Count);
                starts.Add(0);
            }
            edges[corner] = number;
            starts[number + 1]++;
        }
        for (var number = 1; number < starts.Count; number++)
            starts[number] += starts[number - 1];
        var (users, used) = (new int[starts[^1]], new int[numbers.Count]);
        for (var corner = 0; corner < edges.Length; corner++)
            if (edges[corner] is >= 0 and var number)
                users[starts[number] + used[number]++] = corner / 3;

        var neighbors = new int[Count][];
        Parallel.For(0, Count, triangle =>
        {
            var found = new List<int>(3);
            for (var corner = triangle * 3; corner < triangle * 3 + 3; corner++)
                if (edges[corner] is >= 0 and var number)
                    for (var user = starts[number]; user < starts[number + 1]; user++)
                        if (users[user] != triangle && !found.Contains(users[user]))
                            found.Add(users[user]);
            neighbors[triangle] = [.. found];
        });
        return neighbors;
    }

    /// <summary>Krawędź, która zaczyna się w tym rogu, albo null, gdy oba jej końce są w tym samym miejscu.</summary>
    private (int, int)? FindEdge(int corner)
    {
        var (a, b) = (Corners[corner], Corners[corner / 3 * 3 + (corner + 1) % 3]);
        return a == b ? null : a < b ? (a, b) : (b, a);
    }
}
