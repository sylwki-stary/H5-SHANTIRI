using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Kolejność rysowania części i trójkątów, taka jak w grze.</summary>
internal static class DrawOrder
{
    /// <summary>Nieprzezroczyste, potem nakładane według Priority, na końcu przezroczyste od najdalszych.</summary>
    // H5-Render: docs/engine/09-materials.md §4, VA 009B8ED0; docs/pseudocode/transparent.md, VA 0087FEC0
    public static IEnumerable<int> SortParts(IReadOnlyList<ModelPart> parts, IReadOnlyList<Vector3> centers, Vector3 forward) =>
        Enumerable.Range(0, parts.Count)
            .OrderBy(index => Key(parts[index].Material))
            .ThenByDescending(index => parts[index].Material.Alpha == MaterialAlpha.Transparent ? Vector3.Dot(centers[index], forward) : 0);

    private static int Key(ModelMaterial material) => material.Alpha switch
    {
        MaterialAlpha.Opaque or MaterialAlpha.Test => 0x0A,
        MaterialAlpha.Transparent => 256,
        _ => material.Priority + 0x1F & 255, // Gra zapisuje klucz w jednym bajcie.
    };

    /// <summary>Trójkąty części przezroczystej, od najdalszego według sumy głębokości rogów.</summary>
    // H5-Render: docs/pseudocode/transparent.md §6, VA 0087E480
    public static ushort[] SortTriangles(MeshPart mesh, Vector3 forward)
    {
        var depths = Array.ConvertAll(mesh.Vertices, vertex => Vector3.Dot(vertex.Position, forward));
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
