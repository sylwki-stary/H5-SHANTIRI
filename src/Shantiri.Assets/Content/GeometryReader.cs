using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta siatki z bin/Geometries.</summary>
// H5-Render: docs/pseudocode/geometry.md, VA 00AA8BA0 (plik), 008F47B0 (siatka), 008F3D10 (część).
internal static class GeometryReader
{
    // Kanał z kolorem wierzchołka. Badania nie znalazły modelu, który go ma.
    private const int ColorChannel = 0xD;
    public const float TextureScale = 1 / 2048f;

    public static GeometryContent Read(byte[] file)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        var meshes = new List<MeshInfo>();
        foreach (var mesh in TaggedBlock.OpenFile(file).Find(2)?.FindAll(1) ?? [])
        {
            var parts = new List<MeshPart>();
            foreach (var block in mesh.FindAll(1))
            {
                var part = ReadPart(block);
                foreach (var vertex in part.Vertices)
                    (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
                parts.Add(part);
            }
            meshes.Add(new(parts));
        }
        return min.X > max.X ? new(meshes, default, default) : new(meshes, min, max);
    }

    private static MeshPart ReadPart(TaggedBlock part)
    {
        var positions = part.ReadVector<Vector3>(2);
        var packed = part.ReadVector<PackedVertex>(3);
        var skin = part.ReadVector<SkinRecord>(4);
        var remap = part.ReadVector<ushort>(5);
        var colors = ReadColors(part);
        if (remap.Length != packed.Length || colors.Length > 0 && colors.Length != packed.Length)
            throw new InvalidDataException("Tablice wierzchołków mają różne długości.");

        var vertices = new MeshVertex[packed.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            var vertex = packed[i];
            vertices[i] = new(positions[remap[i]], UnpackDirection(vertex.Normal),
                new Vector2(vertex.U1, vertex.V1) * TextureScale, new Vector2(vertex.U2, vertex.V2) * TextureScale,
                colors.Length > 0 ? colors[i] : uint.MaxValue);
        }

        var indices = MemoryMarshal.Cast<Triangle, ushort>(part.ReadVector<Triangle>(7)).ToArray();
        return indices.Any(index => index >= vertices.Length)
            ? throw new InvalidDataException("Trójkąt wskazuje wierzchołek, którego nie ma.")
            : new(vertices, indices, skin.Length > 0 ? ReadSkin(skin, remap) : [])
            {
                // Gra czyta brakujący blok jako zero. H5-Render: docs/pseudocode/geometry.md, VA 008F3D10
                Lightmap = part.Find(12) is { Data.Length: 4 } lightmap ? BinaryPrimitives.ReadInt32LittleEndian(lightmap.Data) : 0,
            };
    }

    // Plik podaje kości raz na położenie, a nie na wierzchołek.
    private static SkinWeights[] ReadSkin(ReadOnlySpan<SkinRecord> skin, ReadOnlySpan<ushort> remap)
    {
        var result = new SkinWeights[remap.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var record = skin[remap[i]];
            result[i] = new(record.Position, record.Normal, record.Bones);
        }
        return result;
    }

    private static ReadOnlySpan<uint> ReadColors(TaggedBlock part)
    {
        foreach (var channel in part.Find(8)?.FindAll(1) ?? [])
            if (channel.Find(2) is { } id && BinaryPrimitives.ReadInt32LittleEndian(id.Data) == ColorChannel)
                return channel.ReadVector<uint>(3);
        return [];
    }

    // Bajty leżą w kolejności z, y, x.
    private static Vector3 UnpackDirection(uint packed) =>
        (new Vector3(packed >> 16 & 255, packed >> 8 & 255, packed & 255) - new Vector3(128)) / 127;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct Triangle(ushort A, ushort B, ushort C);
}

/// <summary>Wierzchołek dokładnie tak, jak leży w pliku.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal readonly record struct PackedVertex(short U1, short V1, short U2, short V2, uint Normal, uint Tangent, uint Binormal);

/// <summary>Kości i wagi jednego położenia dokładnie tak, jak leżą w pliku.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal readonly record struct SkinRecord(Vector4 Position, uint Normal, uint Bones);
