using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Shantiri.Assets.Content;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <param name="Skin">Null, gdy siatka jest sztywna.</param>
internal readonly record struct GameVertex(Vector3 Position, PackedVertex Packed, SkinRecord? Skin);

/// <summary>Nowa treść jednej części siatki. Bez trójkątów część zostaje pusta, tak jak w plikach gry.</summary>
/// <param name="Triangles">Numery wierzchołków, po trzy na trójkąt.</param>
internal sealed record GamePart(IReadOnlyList<GameVertex> Vertices, IReadOnlyList<int> Triangles)
{
    public static GamePart Empty { get; } = new([], []);

    /// <summary>Dla każdego trójkąta jego numer w siatce, z której powstała część.</summary>
    public IReadOnlyList<int> Sources { get; init; } = [];

    /// <summary>Ta sama część tak, jak przeczyta ją gra.</summary>
    /// <param name="move">Przesunięcie całej części.</param>
    public MeshPart ToMeshPart(Vector3 move) => Vertices.Count > GeometryWriter.MaxVertices ? throw new InvalidDataException($"Część ma {Vertices.Count:N0} wierzchołków, a gra przyjmuje {GeometryWriter.MaxVertices:N0}.")
        : new([.. Vertices.Select(vertex => new MeshVertex(vertex.Position + move, GeometryReader.UnpackDirection(vertex.Packed.Normal),
            new Vector2(vertex.Packed.U1, vertex.Packed.V1) * GeometryReader.TextureScale, new Vector2(vertex.Packed.U2, vertex.Packed.V2) * GeometryReader.TextureScale, uint.MaxValue))],
            [.. Triangles.Select(index => (ushort)index)], Vertices.All(vertex => vertex.Skin is null) ? [] : [.. Vertices.Select(vertex => new SkinWeights(vertex.Skin!.Value.Position, vertex.Skin.Value.Normal, vertex.Skin.Value.Bones))]);
}

/// <summary>Zapisuje siatki do pliku z bin/Geometries. Części, które się nie zmieniły, przepisuje bajt po bajcie.</summary>
// Układ jak w GeometryReader. H5-Render: docs/pseudocode/geometry.md, VA 00AA8BA0, 008F47B0 i 008F3D10; docs/pseudocode/tlv.md, VA 00CB62D0.
internal static class GeometryWriter
{
    public const int MaxVertices = ushort.MaxValue;

    /// <summary>Wierzchołki wszystkich części według numeru siatki i numeru części w siatce.</summary>
    public static GameVertex[][][] ReadVertices(byte[] file) =>
        [.. TaggedBlock.OpenFile(file).Find(2)?.FindAll(1).Select(mesh => mesh.FindAll(1).Select(ReadVertices).ToArray()) ?? []];

    private static GameVertex[] ReadVertices(TaggedBlock part)
    {
        var (positions, packed, skin, remap) = (part.ReadVector<Vector3>(2).ToArray(), part.ReadVector<PackedVertex>(3).ToArray(), part.ReadVector<SkinRecord>(4).ToArray(), part.ReadVector<ushort>(5).ToArray());
        return [.. packed.Select((vertex, i) => new GameVertex(positions[remap[i]], vertex, skin.Length > 0 ? skin[remap[i]] : null))];
    }

    /// <param name="original">Plik z gry.</param>
    /// <param name="changed">Nowe treści części według numeru siatki i numeru części w siatce.</param>
    /// <param name="added">Nowe siatki, każda z jedną częścią. Trafiają na koniec, więc dotychczasowe numery się nie zmieniają.</param>
    public static byte[] Write(byte[] original, IReadOnlyDictionary<(int Mesh, int Index), GamePart> changed, IReadOnlyList<GamePart> added)
    {
        const byte content = 1, meshList = 2;
        return Rewrite(original, content, root => Rewrite(root, meshList, meshes =>
        {
            var result = new Blocks();
            result.AddNumber(2, new TaggedBlock(meshes).FindAll(1).Count() + added.Count);
            foreach (var (mesh, block) in new TaggedBlock(meshes).FindAll(1).Index())
            {
                var parts = new Blocks();
                var number = -1;
                foreach (var (tag, data) in new TaggedBlock(block.Data.ToArray()).ReadAll())
                    parts.Add(tag, tag == 1 && changed.TryGetValue((mesh, ++number), out var part) ? WritePart(part) : data.Span);
                result.Add(1, parts.ToArray());
            }
            foreach (var part in added)
            {
                var parts = new Blocks();
                parts.AddNumber(2, 1);
                parts.Add(1, WritePart(part));
                result.Add(1, parts.ToArray());
            }
            return result.ToArray();
        }));
    }

    /// <summary>Plik bez żadnej siatki.</summary>
    public static byte[] CreateEmpty()
    {
        var (file, content, meshes) = (new Blocks(), new Blocks(), new Blocks());
        meshes.AddNumber(2, 0);
        content.Add(2, meshes.ToArray());
        file.Add(1, content.ToArray());
        return file.ToArray();
    }

    /// <summary>Podmienia pierwszy blok o tym numerze, a resztę przepisuje.</summary>
    private static byte[] Rewrite(byte[] blocks, byte changed, Func<byte[], byte[]> change)
    {
        var result = new Blocks();
        var isDone = false;
        foreach (var (tag, data) in new TaggedBlock(blocks).ReadAll())
        {
            result.Add(tag, tag == changed && !isDone ? change(data.ToArray()) : data.Span);
            isDone |= tag == changed;
        }
        return isDone ? result.ToArray() : throw new InvalidDataException("Plik siatki nie ma treści.");
    }

    private static byte[] WritePart(GamePart part)
    {
        // Wierzchołki z tym samym położeniem i kośćmi mają w pliku jeden wspólny wpis.
        var places = new Dictionary<(Vector3, SkinRecord?), int>();
        var (positions, skin) = (new List<Vector3>(), new List<SkinRecord>());
        var (remap, twins, firsts) = (new ushort[part.Vertices.Count], new ushort[part.Vertices.Count], new List<int>());
        foreach (var (index, vertex) in part.Vertices.Index())
        {
            if (!places.TryGetValue((vertex.Position, vertex.Skin), out var place))
            {
                places.Add((vertex.Position, vertex.Skin), place = positions.Count);
                positions.Add(vertex.Position);
                firsts.Add(index);
                if (vertex.Skin is { } record)
                    skin.Add(record);
            }
            (remap[index], twins[index]) = ((ushort)place, (ushort)firsts[place]);
        }

        var result = new Blocks();
        result.AddVector<Vector3>(2, positions);
        result.AddVector<PackedVertex>(3, [.. part.Vertices.Select(vertex => vertex.Packed)]);
        result.AddVector<SkinRecord>(4, skin);
        result.AddVector<ushort>(5, remap);
        result.AddVector<ushort>(6, twins);
        result.AddVector<ushort>(7, [.. part.Triangles.Select(index => (ushort)index)], itemsPerElement: 3);
        var channels = new Blocks();
        channels.AddNumber(2, 0);
        result.Add(8, channels.ToArray());
        // Pusta część z plików gry ma tu -1.
        result.AddNumber(9, part.Triangles.Count == 0 ? -1 : part.Triangles.Count / 3);
        // Średnie pole trójkąta. Badania tego pola nie opisują: tak wychodzi na każdej części 9 prawdziwych plików.
        Span<byte> area = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(area, FindMeanArea(part));
        result.Add(10, area);
        result.Add(11, [0]); // Przypadkowy bajt w plikach gry.
        result.AddNumber(12, -1); // Bez wypalonego światła.
        return result.ToArray();
    }

    private static float FindMeanArea(GamePart part)
    {
        var sum = 0d;
        for (var i = 0; i < part.Triangles.Count; i += 3)
        {
            var (a, b, c) = (part.Vertices[part.Triangles[i]].Position, part.Vertices[part.Triangles[i + 1]].Position, part.Vertices[part.Triangles[i + 2]].Position);
            sum += Vector3.Cross(b - a, c - a).Length() / 2;
        }
        return part.Triangles.Count == 0 ? 0 : (float)(sum / (part.Triangles.Count / 3));
    }

    /// <summary>Bloki leżące jeden za drugim.</summary>
    private sealed class Blocks
    {
        private readonly MemoryStream _data = new();

        public byte[] ToArray() => _data.ToArray();

        public void Add(byte tag, ReadOnlySpan<byte> data)
        {
            _data.WriteByte(tag);
            const int shortSize = 128;
            if (data.Length < shortSize)
                _data.WriteByte((byte)(data.Length * 2));
            else
            {
                Span<byte> size = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)data.Length * 2 + 1);
                _data.Write(size);
            }
            _data.Write(data);
        }

        public void AddNumber(byte tag, int value)
        {
            Span<byte> data = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(data, value);
            Add(tag, data);
        }

        public void AddVector<T>(byte tag, IReadOnlyCollection<T> values, int itemsPerElement = 1) where T : unmanaged
        {
            var vector = new Blocks();
            vector.AddNumber(1, values.Count / itemsPerElement);
            if (values.Count > 0)
                vector.Add(2, MemoryMarshal.AsBytes<T>(values.ToArray()));
            Add(tag, vector.ToArray());
        }
    }
}
