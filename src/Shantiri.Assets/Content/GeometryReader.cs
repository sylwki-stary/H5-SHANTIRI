using System.Numerics;
using System.Runtime.InteropServices;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta siatki z bin/Geometries.</summary>
// H5-Render: docs/pseudocode/geometry.md, VA 00AA8BA0 (plik), 008F47B0 (siatka), 008F3D10 (część).
internal static class GeometryReader
{
    public static GeometryContent Read(byte[] file)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        var meshes = new List<MeshInfo>();
        foreach (var mesh in TaggedBlock.OpenFile(file).Find(2)?.FindAll(1) ?? [])
        {
            var parts = new List<MeshPart>();
            foreach (var part in mesh.FindAll(1))
            {
                var positions = part.CountElements(2, 12);
                if (positions > 0)
                    foreach (var position in MemoryMarshal.Cast<byte, Vector3>(part.Find(2)!.Value.Find(2)!.Value.Data)[..positions])
                        (min, max) = (Vector3.Min(min, position), Vector3.Max(max, position));
                parts.Add(new(part.CountElements(3, 20), part.CountElements(7, 6), part.CountElements(4, 24) > 0));
            }
            meshes.Add(new(parts));
        }
        return min.X > max.X ? new(meshes, default, default) : new(meshes, min, max);
    }
}
