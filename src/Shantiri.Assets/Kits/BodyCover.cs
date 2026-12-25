using System.Numerics;
using Shantiri.Assets.Exchange;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Szuka trójkątów ciała, których pod dodatkiem w ogóle nie widać. Bez nich ciało nie przebije ubrania w ruchu. Trójkąt znika tylko wtedy, gdy
/// część zasłania go w każdym sprawdzonym miejscu i z każdej strony, więc przy brzegu ubrania ciało zostaje. To pomoc edytora, a nie zachowanie gry.
/// </summary>
/// <param name="size">Wielkość ciała.</param>
internal sealed class BodyCover(IReadOnlyList<SourcePart> parts, KitMesh mesh, float size)
{
    // Tak daleko od ciała część jeszcze je zasłania. Dalsza, na przykład rondo kapelusza, tylko rzuca cień.
    private const float Reach = 0.08f;

    // Promień zaczyna się trochę pod skórą, bo właśnie tam, gdzie ciało już wystaje, trzeba je ukryć.
    private const float Depth = 0.015f;
    private const int Sides = 6;
    private const float Tilt = 30 * MathF.PI / 180;

    private static readonly Vector3[] Samples = [new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new(0.5f, 0.5f, 0), new(0, 0.5f, 0.5f), new(0.5f, 0, 0.5f), new Vector3(1) / 3];

    /// <returns>Numery trójkątów modelu.</returns>
    public HashSet<int> FindHidden(ReadyPart part)
    {
        (Vector3 A, Vector3 B, Vector3 C, Vector3 Center, float Radius)[] cover = [.. part.Meshes.SelectMany(item => item.Indices.Select(index => item.Vertices[index].Position).Chunk(3)).Select(corners =>
        {
            var center = (corners[0] + corners[1] + corners[2]) / 3;
            return (corners[0], corners[1], corners[2], center, corners.Max(corner => Vector3.Distance(corner, center)));
        })];
        var hidden = new bool[mesh.Count];
        var (reach, depth) = (Reach * size, Depth * size);
        Parallel.For(0, mesh.Count, triangle =>
        {
            var content = parts[mesh.PartOf[triangle]].Content;
            var first = mesh.GetLocal(triangle) * 3;
            var (a, b, c) = (content.Vertices[content.Indices[first]], content.Vertices[content.Indices[first + 1]], content.Vertices[content.Indices[first + 2]]);
            var middle = (a.Position + b.Position + c.Position) / 3;
            var radius = Math.Max(Vector3.Distance(a.Position, middle), Math.Max(Vector3.Distance(b.Position, middle), Vector3.Distance(c.Position, middle)));
            var near = cover.Where(item => Vector3.Distance(item.Center, middle) < item.Radius + radius + reach + depth).ToArray();
            hidden[triangle] = near.Length > 0 && Samples.All(share =>
            {
                var normal = a.Normal * share.X + b.Normal * share.Y + c.Normal * share.Z;
                if (normal.LengthSquared() < 1e-6f)
                    return false;
                normal = Vector3.Normalize(normal);
                var start = a.Position * share.X + b.Position * share.Y + c.Position * share.Z - normal * depth;
                var side = Vector3.Normalize(Vector3.Cross(normal, MathF.Abs(normal.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
                var other = Vector3.Cross(normal, side);
                return IsCovered(normal) && Enumerable.Range(0, Sides).All(number =>
                {
                    var (sin, cos) = MathF.SinCos(number * MathF.Tau / Sides);
                    return IsCovered(normal * MathF.Cos(Tilt) + (side * cos + other * sin) * MathF.Sin(Tilt));
                });

                bool IsCovered(Vector3 direction) => near.Any(item => Hits(start, direction, reach + depth, item.A, item.B, item.C));
            });
        });
        return [.. hidden.Index().Where(triangle => triangle.Item).Select(triangle => triangle.Index)];
    }

    private static bool Hits(Vector3 start, Vector3 direction, float length, Vector3 a, Vector3 b, Vector3 c)
    {
        var (ab, ac) = (b - a, c - a);
        var cross = Vector3.Cross(direction, ac);
        var scale = Vector3.Dot(ab, cross);
        if (MathF.Abs(scale) < 1e-12f)
            return false;
        var from = start - a;
        var u = Vector3.Dot(from, cross) / scale;
        if (u is < 0 or > 1)
            return false;
        var turned = Vector3.Cross(from, ab);
        var v = Vector3.Dot(direction, turned) / scale;
        return v >= 0 && u + v <= 1 && Vector3.Dot(ac, turned) / scale is var distance && distance >= 0 && distance <= length;
    }
}
