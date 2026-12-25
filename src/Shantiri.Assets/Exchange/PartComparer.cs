using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Porównuje część z edytora z częścią z gry. Edytory zmieniają kolejność wierzchołków i trójkątów, więc liczy się tylko to, co widać.</summary>
/// <param name="original">Bez kości, gdy eksport też ich nie miał.</param>
/// <param name="raw">Wierzchołki tak, jak leżą w pliku gry.</param>
/// <param name="size">Wielkość całego modelu.</param>
internal sealed class PartComparer(MeshPart original, GameVertex[] raw, float size)
{
    // Blender trzyma normalne w 16 bitach, a położenia i wagi przelicza na liczbach zmiennoprzecinkowych.
    private const float SameNormal = 0.9986f; // cos 3°
    private const float SameTexture = 0.35f * GeometryReader.TextureScale;
    private const float SameWeights = 0.03f;

    private readonly PointIndex _places = new([.. original.Vertices.Select(vertex => vertex.Position)]);
    private readonly float _samePlace = Math.Max(1e-5f, size * 5e-5f);

    /// <summary>Trójkąty, których edytor nie przechowa: z dwoma rogami w jednym miejscu.</summary>
    private int CountFlat() => Enumerable.Range(0, original.Indices.Length / 3).Count(IsFlat);

    /// <param name="isExact">Liczy się każdy trójkąt, także niewidoczny.</param>
    /// <param name="triangles">Ile trójkątów z edytora jest takich samych jak w grze.</param>
    /// <param name="vertices">Dla każdego rogu z edytora wierzchołek z gry, który można przepisać bez zmian, albo -1.</param>
    /// <returns>Prawda, gdy część się nie zmieniła.</returns>
    public bool Compare(ImportedPart part, bool isExact, out int triangles, out int[] vertices)
    {
        int[][] same = [.. part.Vertices.Select(vertex => _places.Find(vertex.Position, _samePlace).Where(index => IsSame(vertex, index, part)).ToArray())];
        // Trójkąt zapisany od najmniejszego numeru, bez zmiany kierunku. Ten sam może być w grze kilka razy.
        var known = new Dictionary<(int, int, int), int>();
        for (var i = 0; i < original.Indices.Length; i += 3)
        {
            var key = Sort(original.Indices[i], original.Indices[i + 1], original.Indices[i + 2]);
            known[key] = known.GetValueOrDefault(key) + 1;
        }

        triangles = 0;
        vertices = new int[part.Indices.Length];
        for (var i = 0; i < part.Indices.Length; i += 3)
        {
            var (a, b, c) = (same[part.Indices[i]], same[part.Indices[i + 1]], same[part.Indices[i + 2]]);
            var match = (from x in a from y in b from z in c where known.GetValueOrDefault(Sort(x, y, z)) > 0 select ((int, int, int)?)(x, y, z)).FirstOrDefault();
            if (match is { } corners)
            {
                (vertices[i], vertices[i + 1], vertices[i + 2]) = corners;
                known[Sort(corners.Item1, corners.Item2, corners.Item3)]--;
                triangles++;
                continue;
            }
            for (var corner = 0; corner < 3; corner++)
                vertices[i + corner] = same[part.Indices[i + corner]] is [var first, ..] ? first : -1;
        }
        if (triangles != part.Indices.Length / 3)
            return false;
        // Blender pomija trójkąty, których i tak nie widać, oraz powtórzone. Ich brak nie jest zmianą.
        var count = original.Indices.Length / 3;
        return triangles == count || !isExact && count - triangles <= CountFlat() + CountRepeated();
    }

    private int CountRepeated() => original.Indices.Length / 3 - Enumerable.Range(0, original.Indices.Length / 3)
        .Select(i => string.Join(',', Enumerable.Range(i * 3, 3).Select(corner => original.Indices[corner]).Order())).Distinct().Count();

    private bool IsFlat(int triangle)
    {
        var (a, b, c) = (Place(0), Place(1), Place(2));
        return a == b || b == c || a == c;

        Vector3 Place(int corner) => original.Vertices[original.Indices[triangle * 3 + corner]].Position;
    }

    private bool IsSame(ImportedVertex vertex, int index, ImportedPart part)
    {
        var known = original.Vertices[index];
        if (part.HasNormals && Vector3.Dot(vertex.Normal, Vector3.Normalize(known.Normal)) < SameNormal)
            return false;
        if (!IsClose(vertex.Texture, known.Texture) || part.HasTexture2 && !IsClose(vertex.Texture2, known.Texture2))
            return false;
        if (raw[index].Skin is null || original.Skin.Length == 0)
            return true;
        var difference = 0f;
        GltfInfluence[] wanted = [.. ModelExporter.ReadInfluences(original.Skin[index])];
        foreach (var bone in wanted.Concat(vertex.Skin).Select(influence => influence.Joint).Distinct())
            difference += Math.Abs(Sum(wanted, bone) - Sum(vertex.Skin, bone));
        return difference <= SameWeights;

        static float Sum(GltfInfluence[] skin, int bone) => skin.Where(influence => influence.Joint == bone).Sum(influence => influence.Weight);
    }

    private static bool IsClose(Vector2 a, Vector2 b) => Math.Abs(a.X - b.X) <= SameTexture && Math.Abs(a.Y - b.Y) <= SameTexture;

    private static (int, int, int) Sort(int a, int b, int c) => a <= b && a <= c ? (a, b, c) : b <= a && b <= c ? (b, c, a) : (c, a, b);
}
