using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Animation.Effects;

/// <summary>
/// Liczy smugi za bronią. Gra dokłada do smugi próbkę w każdej klatce i pamięta poprzednie. Tutaj próbki powstają od nowa, co stały krok
/// wstecz od bieżącej chwili, więc smuga zależy tylko od czasu i animację można przewijać.
/// </summary>
// H5-Render: docs/engine/13a-effect-functions.md §10, VA 00B21710 (próbki), 00B21400 (krzywa), 00B21610 (nazwy kości)
internal static class TrailAnimator
{
    private const string Prefix = "SL_";

    // Tyle próbek na sekundę ma gra przy 60 klatkach.
    private const float Step = 1 / 60f;
    private const int MaxRows = 4096, MaxVertices = 65535;

    /// <param name="now">Sekundy od początku klipu, zwykłym zegarem.</param>
    /// <param name="findBone">Miejsce kości w chwili podanej tym samym zegarem.</param>
    public static IEnumerable<ModelPart> GetTrails(TrailContent trail, SkeletonContent skeleton, float now, Func<string, float, Vector3> findBone)
    {
        foreach (var bones in FindGroups(skeleton))
            if (CreateMesh(bones, trail.FadeSeconds, now, findBone) is { } mesh)
                yield return new(mesh, trail.Material);
    }

    /// <summary>Kolejne kości o tej samej nazwie po numerze tworzą jedną smugę. Pojedyncza kość jej nie tworzy.</summary>
    // H5-Render: docs/pseudocode/animation.md (Smugi broni), VA 00B22640
    internal static IEnumerable<string[]> FindGroups(SkeletonContent skeleton)
    {
        var group = new List<string>();
        var last = "";
        foreach (var name in skeleton.Bones.Select(bone => bone.Name).Append(""))
        {
            var tail = GetTail(name);
            if (tail != last)
            {
                if (group.Count >= 2)
                    yield return [.. group];
                group.Clear();
                last = tail;
            }
            if (tail.Length > 0)
                group.Add(name);
        }
    }

    // "SL_12_ostrze" daje "ostrze".
    private static string GetTail(string name) =>
        name.StartsWith(Prefix, StringComparison.Ordinal) && name.IndexOf('_', Prefix.Length) is var end && end >= 0 ? name[(end + 1)..] : "";

    private static MeshPart? CreateMesh(string[] bones, float fade, float now, Func<string, float, Vector3> findBone)
    {
        // Smuga starsza niż czas znikania jest już niewidoczna, a krzywa potrzebuje jeszcze dwóch próbek przed swoim odcinkiem.
        var count = (int)Math.Min(Math.Ceiling(fade / Step) + 3, now / Step + 1);
        var samples = new Vector3[Math.Max(count, 0)][];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = Array.ConvertAll(bones, bone => findBone(bone, Math.Max(0, GetTime(i))));

        var (points, alphas) = (new List<Vector3>(), new List<byte>());
        var maxRows = Math.Min(MaxRows, MaxVertices / bones.Length);
        for (var i = 3; i < samples.Length; i++)
        {
            var (a, b, c, d) = (samples[i - 3], samples[i - 2], samples[i - 1], samples[i]);
            if (c.AsSpan().SequenceEqual(d))
                continue;
            var length = Math.Max(Vector3.Distance(b[0], c[0]), Vector3.Distance(b[^1], c[^1]));
            var rows = (int)Math.Clamp(MathF.Round(20 * length), 2, maxRows);
            for (var row = 0; row < rows && alphas.Count < maxRows; row++)
            {
                var t = row / (rows - 1f);
                var alpha = (byte)Math.Clamp(MathF.Round((float.Lerp(GetTime(i - 1), GetTime(i), t) - now + fade) * 255 / fade), 0, 255);
                if (alpha == 0)
                    continue;
                alphas.Add(alpha);
                for (var k = 0; k < bones.Length; k++)
                    points.Add(Blend(a[k], b[k], c[k], d[k], t));
            }
        }
        return alphas.Count < 2 ? null : new(CreateVertices(points, alphas, bones.Length), CreateTriangles(alphas.Count, bones.Length), []);

        float GetTime(int index) => now - (samples.Length - 1 - index) * Step;
    }

    // Krzywa beta-spline z bias 1 i tension 0.
    internal static Vector3 Blend(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        var (square, cube, rest) = (t * t, t * t * t, 1 - t);
        return (a * (rest * rest * rest) + b * (3 * cube - 6 * square + 4) + c * (-3 * cube + 3 * square + 3 * t + 1) + d * cube) / 6;
    }

    // Tekstura rozciąga się na całą widoczną smugę, a rząd gaśnie kryciem wierzchołków.
    // Założenie: badania nie podają normalnej, więc jest zerowa i smuga ma kolor ściany ustawionej bokiem do słońca.
    private static MeshVertex[] CreateVertices(List<Vector3> points, List<byte> alphas, int columns)
    {
        var vertices = new MeshVertex[points.Count];
        for (var i = 0; i < vertices.Length; i++)
        {
            var (row, column) = Math.DivRem(i, columns);
            vertices[i] = new(points[i], default, new(row / (alphas.Count - 1f), column / (columns - 1f)), default, (uint)alphas[row] << 24 | 0xFFFFFF);
        }
        return vertices;
    }

    private static ushort[] CreateTriangles(int rows, int columns)
    {
        var result = new List<ushort>();
        for (var row = 1; row < rows; row++)
            for (var column = 0; column + 1 < columns; column++)
            {
                var (a, b) = ((row - 1) * columns + column, row * columns + column);
                result.AddRange([(ushort)a, (ushort)b, (ushort)(a + 1), (ushort)(a + 1), (ushort)(b + 1), (ushort)b]);
            }
        return [.. result];
    }
}
