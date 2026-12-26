using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Kits;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Uproszczony model dla mapy przygody.</summary>
public sealed class MeshSimplifierTests
{
    private const int Size = 40;

    [Fact]
    public void Ball_keeps_its_shape_with_a_tenth_of_triangles()
    {
        var ball = CreateGrid((u, v) => new(MathF.Sin(v * MathF.PI) * MathF.Cos(u * MathF.Tau), MathF.Sin(v * MathF.PI) * MathF.Sin(u * MathF.Tau), MathF.Cos(v * MathF.PI)));
        var simple = Assert.Single(MeshSimplifier.Simplify([ball], ball.Indices.Length / 30));
        Assert.InRange(simple.Indices.Length / 3, 100, ball.Indices.Length / 30);
        for (var i = 0; i < simple.Indices.Length; i += 3)
        {
            var (a, b, c) = (Find(i), Find(i + 1), Find(i + 2));
            Assert.InRange(((a + b + c) / 3).Length(), 0.9f, 1.0001f);
            // Każda ściana nadal patrzy w tę samą stronę co w kuli.
            Assert.Equal(Vector3.Dot(Vector3.Cross(ball.Vertices[ball.Indices[4]].Position - ball.Vertices[ball.Indices[3]].Position, ball.Vertices[ball.Indices[5]].Position - ball.Vertices[ball.Indices[3]].Position), ball.Vertices[ball.Indices[3]].Position) > 0,
                Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) > 0);
        }

        Vector3 Find(int corner) => ball.Vertices[simple.Vertices[simple.Indices[corner]]].Position;
    }

    [Fact]
    public void Flat_sheet_keeps_its_outline_and_the_line_between_materials()
    {
        var (left, right) = (CreateGrid((u, v) => new(u, v, 0)), CreateGrid((u, v) => new(u + 1, v, 0)));
        var simple = MeshSimplifier.Simplify([left, right], 40);
        Assert.InRange(simple.Sum(mesh => mesh.Indices.Length / 3), 4, 40);
        foreach (var (mesh, from) in new[] { (left, simple[0]), (right, simple[1]) })
        {
            var area = 0f;
            for (var i = 0; i < from.Indices.Length; i += 3)
                area += Vector3.Cross(Find(i + 1) - Find(i), Find(i + 2) - Find(i)).Z / 2;
            Assert.Equal(1, Math.Abs(area), 1e-3f);

            Vector3 Find(int corner) => mesh.Vertices[from.Vertices[from.Indices[corner]]].Position;
        }
    }

    [Fact]
    public void Small_pieces_go_first_and_enough_stays_untouched()
    {
        var big = CreateGrid((u, v) => new(u * 10, v * 10, MathF.Sin(u * 9) + MathF.Cos(v * 9)));
        var rivets = Enumerable.Range(0, 60).Select(number => CreateGrid((u, v) => new Vector3(number, 0, 5) + 0.01f * new Vector3(MathF.Sin(v * MathF.PI) * MathF.Cos(u * MathF.Tau), MathF.Sin(v * MathF.PI) * MathF.Sin(u * MathF.Tau), MathF.Cos(v * MathF.PI)), 6)).ToArray();
        var simple = MeshSimplifier.Simplify([big, .. rivets], 1000);
        Assert.InRange(simple.Sum(mesh => mesh.Indices.Length / 3), 500, 1000);
        Assert.InRange(simple[0].Indices.Length / 3, 500, 1000);

        Assert.Equal(big.Indices.Length, Assert.Single(MeshSimplifier.Simplify([big], big.Indices.Length)).Indices.Length);
    }

    private static (GameVertex[], int[] Indices) Pack((Vector3 Place, Vector2 Texture)[] points, int[] indices) =>
        ([.. points.Select(point => new GameVertex(point.Place, new PackedVertex((short)(point.Texture.X / GeometryReader.TextureScale), (short)(point.Texture.Y / GeometryReader.TextureScale), 0, 0, 0, 0, 0), null))], indices);

    private static (GameVertex[] Vertices, int[] Indices) CreateGrid(Func<float, float, Vector3> place, int size = Size)
    {
        var points = Enumerable.Range(0, (size + 1) * (size + 1)).Select(number => ((float)(number % (size + 1)) / size, (float)(number / (size + 1)) / size)).Select(at => (Round(place(at.Item1, at.Item2)), new Vector2(at.Item1, at.Item2))).ToArray();
        int[] indices = [.. Enumerable.Range(0, size * size).Select(number => number / size * (size + 1) + number % size).SelectMany(corner => new[] { corner, corner + 1, corner + size + 2, corner, corner + size + 2, corner + size + 1 })];
        return Pack(points, indices);

        // Początek i koniec obwodu to to samo miejsce.
        static Vector3 Round(Vector3 value) => new(MathF.Round(value.X, 4), MathF.Round(value.Y, 4), MathF.Round(value.Z, 4));
    }
}
