using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Kits;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Podział ubrania z osobnych kawałków siatki. Biodra są na wysokości 3,5: wyżej trójkąty ruszają się z tułowiem, niżej z nogami.</summary>
public sealed class CutPlannerTests
{
    private const float Hips = 3.5f;

    private static readonly Tube Body = new(4, 8, 1), Skirt = new(2, 5, 1.3f), Lining = new(2, 5, 1.25f), Hem = new(2, 2.1f, 1.32f), Trousers = new(0, 4, 0.8f), Stitch = new(1, 1.1f, 0.82f);

    [Fact]
    public void Skirt_over_trousers_goes_to_the_torso_with_its_lining_and_hem()
    {
        var slots = Settle(Body, Skirt, Lining, Hem, Trousers, Stitch);

        Assert.All([slots[Body], slots[Skirt], slots[Lining], slots[Hem]], tube => Assert.Equal([CutPlanner.Torso], tube));
        Assert.All([slots[Trousers], slots[Stitch]], tube => Assert.Equal([CutPlanner.Legs], tube));
    }

    [Fact]
    public void Breeches_with_nothing_under_them_are_not_a_skirt()
    {
        var calves = new Tube(0, 2.2f, 0.8f);
        var slots = Settle(Body, Skirt, calves);

        Assert.Equal([CutPlanner.Legs, CutPlanner.Torso], slots[Skirt]);
        Assert.Equal([CutPlanner.Legs], slots[calves]);
    }

    /// <returns>Miejsca, do których trafiły trójkąty każdej rury.</returns>
    private static Dictionary<Tube, string[]> Settle(params Tube[] tubes)
    {
        const int sides = 16, rings = 12;
        var (vertices, indices) = (new List<MeshVertex>(), new List<ushort>());
        foreach (var tube in tubes)
        {
            var start = vertices.Count;
            for (var ring = 0; ring <= rings; ring++)
                for (var side = 0; side < sides; side++)
                {
                    var (y, x) = MathF.SinCos(side * MathF.Tau / sides);
                    vertices.Add(new(new(x * tube.Radius, y * tube.Radius, float.Lerp(tube.Bottom, tube.Top, (float)ring / rings)), new(x, y, 0), Vector2.Zero, Vector2.Zero, 0));
                }
            for (var ring = 0; ring < rings; ring++)
                for (var side = 0; side < sides; side++)
                {
                    var (a, b) = (start + ring * sides + side, start + ring * sides + (side + 1) % sides);
                    indices.AddRange(new[] { a, b, b + sides, a, b + sides, a + sides }.Select(index => (ushort)index));
                }
        }
        var mesh = new KitMesh([new SourcePart(0, 0, 0, "BodyShape", 0, new([.. vertices], [.. indices], []))]);
        string[] slots = [.. Enumerable.Range(0, mesh.Count).Select(triangle => mesh.GetCenter(triangle).Z > Hips ? CutPlanner.Torso : CutPlanner.Legs)];

        CutPlanner.Settle(mesh, slots);

        return tubes.Zip(slots.Chunk(rings * sides * 2)).ToDictionary(pair => pair.First, pair => pair.Second.Distinct().Order(StringComparer.Ordinal).ToArray());
    }

    private sealed record Tube(float Bottom, float Top, float Radius);
}
