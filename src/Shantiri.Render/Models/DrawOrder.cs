using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

internal readonly record struct PartDraw(int Part, PartPass Pass);

internal enum PartPass
{
    Normal,

    /// <summary>Tylko głębia zanikającej części.</summary>
    Depth,

    /// <summary>Kolor zanikającej części, na jej własnej głębi.</summary>
    Fading,

    /// <summary>Odbicie otoczenia nałożone na narysowaną już część.</summary>
    Mirror,
}

/// <summary>Kolejność rysowania części i trójkątów, taka jak w grze.</summary>
internal static class DrawOrder
{
    /// <summary>
    /// Nieprzezroczyste, potem nakładane według Priority, na końcu przezroczyste od najdalszych. Zanikająca część nieprzezroczysta
    /// jest rysowana dwa razy: najpierw sama jej głębia, potem kolor. Dzięki temu nie widać jej wnętrza. Lustro to osobny przebieg na głębi
    /// części, więc w trakcie zanikania go nie ma. Tylko część przezroczysta odbija otoczenie od razu.
    /// </summary>
    /// <param name="opacity">Krycie każdej części. Części, których nie widać, nie ma w wyniku.</param>
    // H5-Render: docs/engine/09-materials.md §4, VA 009B8ED0; docs/pseudocode/transparent.md, VA 0087FEC0
    public static IEnumerable<PartDraw> SortParts(
        IReadOnlyList<ModelPart> parts, IReadOnlyList<Vector3> centers, IReadOnlyList<float> opacity, Vector3 forward) =>
        Enumerable.Range(0, parts.Count)
            .Where(index => opacity[index] > 0)
            .SelectMany(index => Passes(index, parts[index].Material, opacity[index] < 1))
            .OrderBy(item => item.Key)
            .ThenByDescending(item => parts[item.Draw.Part].Material.Alpha == MaterialAlpha.Transparent ? GetDepth(centers[item.Draw.Part], forward) : 0)
            .Select(item => item.Draw);

    private static IEnumerable<(int Key, PartDraw Draw)> Passes(int index, ModelMaterial material, bool fades) =>
        material.IsMirror && material.Alpha != MaterialAlpha.Transparent && !fades
            ? ColorPasses(index, material, fades).Append((0x33, new(index, PartPass.Mirror)))
            : ColorPasses(index, material, fades);

    // H5-Render: docs/engine/09b-material-setup.md §5 (klucze)
    private static (int Key, PartDraw Draw)[] ColorPasses(int index, ModelMaterial material, bool fades) => material switch
    {
        { Kind: MaterialKind.Sky } => [(0, new(index, PartPass.Normal))],
        { Kind: MaterialKind.Terrain } => [(material.Priority + 0x0B & 255, new(index, PartPass.Normal))],
        { Kind: not MaterialKind.Generic } => [(material.Priority + 0x1F & 255, new(index, PartPass.Normal))],
        { Alpha: MaterialAlpha.Opaque or MaterialAlpha.Test } => fades
            ? [(0x63, new(index, PartPass.Depth)), (0x64, new(index, PartPass.Fading))]
            : [(0x0A, new(index, PartPass.Normal))],
        { Alpha: MaterialAlpha.Transparent } => [(256, new(index, PartPass.Normal))],
        _ => [(material.Priority + 0x1F + (fades ? 0x46 : 0) & 255, new(index, PartPass.Normal))], // Gra zapisuje klucz w jednym bajcie.
    };

    /// <summary>Odległość części wzdłuż patrzenia. Według niej części przezroczyste mieszają się z cząsteczkami.</summary>
    // H5-Render: docs/pseudocode/transparent.md, VA 0087FEC0
    public static float GetDepth(Vector3 center, Vector3 forward) => Vector3.Dot(center, forward);

    /// <summary>Trójkąty części przezroczystej, od najdalszego według sumy głębokości rogów.</summary>
    /// <param name="vertices">Wierzchołki siatki w bieżącej pozie.</param>
    // H5-Render: docs/pseudocode/transparent.md §6, VA 0087E480
    public static ushort[] SortTriangles(MeshPart mesh, MeshVertex[] vertices, Vector3 forward)
    {
        var depths = Array.ConvertAll(vertices, vertex => Vector3.Dot(vertex.Position, forward));
        var count = mesh.Indices.Length / 3;
        var (keys, order) = (new float[count], new int[count]);
        for (var i = 0; i < count; i++)
        {
            keys[i] = -(depths[mesh.Indices[i * 3]] + depths[mesh.Indices[i * 3 + 1]] + depths[mesh.Indices[i * 3 + 2]]);
            order[i] = i;
        }
        Array.Sort(keys, order);

        var sorted = new ushort[count * 3];
        for (var i = 0; i < count; i++)
            mesh.Indices.AsSpan(order[i] * 3, 3).CopyTo(sorted.AsSpan(i * 3));
        return sorted;
    }
}
