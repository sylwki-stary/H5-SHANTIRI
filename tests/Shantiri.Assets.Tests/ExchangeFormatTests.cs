using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ContentTests;

namespace Shantiri.Assets.Tests;

/// <summary>Zapis i odczyt plików, przez które przechodzi model: .glb, PNG, DDS, siatka gry i Granny.</summary>
public sealed class ExchangeFormatTests
{
    [Fact]
    public void Exported_file_follows_the_gltf_rules()
    {
        using var game = new ExchangeFixture();
        game.Export();
        var file = File.ReadAllBytes(game.File);
        var json = GlbFile.Read(file).Json;

        Assert.Equal((0x46546C67u, 2u, (uint)file.Length), (U32(file, 0), U32(file, 4), U32(file, 8)));
        Assert.Equal("2.0", (string)json["asset"]!["version"]!);
        // glTF ma górę w osi Y, a gra w osi Z. Ciało stoi od 0 do 2, a front postaci patrzy w +Z.
        var place = json["accessors"]![(int)json["meshes"]![0]!["primitives"]![0]!["attributes"]!["POSITION"]!]!;
        Assert.Equal(["-0.5", "0", "-0.5"], place["min"]!.AsArray().Select(value => value!.ToJsonString()));
        Assert.Equal(["0.5", "2", "0.5"], place["max"]!.AsArray().Select(value => value!.ToJsonString()));
        Assert.Equal(new(1, 3, -2), Vector3.Transform(new(1, 2, 3), ExchangeAxes.ToGltf));
        // Specyfikacja: dane każdego typu zaczynają się od wielokrotności jego wielkości, a wagi sumują się do jednego.
        Assert.All(json["bufferViews"]!.AsArray(), view => Assert.Equal(0, ((int?)view!["byteOffset"] ?? 0) % 4));
        var scene = GltfReader.Read(file);
        Assert.All(scene.Meshes[0].Primitives[0].Skin, skin => Assert.Equal(1, skin.Sum(influence => influence.Weight), 5));
        Assert.Equal(["Hero", "Root", "Arm", "Body", "Stone"], scene.Nodes.Select(node => node.Name));
        AssertClose(new(0, 1, 0), scene.GetPlace(2).Translation);
    }

    [Fact]
    public void File_of_another_program_is_read()
    {
        // Pasek trójkątów, współrzędne tekstury i wagi jako liczby całkowite, miejsce węzła jako macierz.
        byte[] data =
        [
            .. Floats(0, 0, 0, 1, 0, 0, 0, 1, 0, 1, 1, 0), // położenia
            .. new ushort[] { 0, 0, 65535, 0, 0, 65535, 65535, 65535 }.SelectMany(BitConverter.GetBytes),
            .. Enumerable.Repeat(new byte[] { 1, 0, 0, 0 }, 4).SelectMany(bytes => bytes),
            .. Enumerable.Repeat(new byte[] { 255, 0, 0, 0 }, 4).SelectMany(bytes => bytes),
        ];
        var json = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"scenes":[{"nodes":[0]}],
             "nodes":[{"name":"A","children":[1,2],"matrix":[2,0,0,0,0,2,0,0,0,0,2,0,5,6,7,1]},{"name":"B","mesh":0,"skin":0},{"name":"C","translation":[1,0,0]}],
             "skins":[{"joints":[0,2]}],
             "meshes":[{"primitives":[{"mode":5,"attributes":{"POSITION":0,"TEXCOORD_0":1,"JOINTS_0":2,"WEIGHTS_0":3}}]}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":4,"type":"VEC3"},{"bufferView":1,"componentType":5123,"normalized":true,"count":4,"type":"VEC2"},
              {"bufferView":2,"componentType":5121,"count":4,"type":"VEC4"},{"bufferView":3,"componentType":5121,"normalized":true,"count":4,"type":"VEC4"}],
             "bufferViews":[{"buffer":0,"byteLength":48},{"buffer":0,"byteOffset":48,"byteLength":16},{"buffer":0,"byteOffset":64,"byteLength":16},{"buffer":0,"byteOffset":80,"byteLength":16}],
             "buffers":[{"byteLength":96}]}
            """)!.AsObject();

        var scene = GltfReader.Read(Glb(json, data));
        var part = scene.Meshes[0].Primitives[0];

        Assert.Equal([0, 1, 2, 2, 1, 3], part.Indices);
        Assert.Equal([new(0, 0), new(1, 0), new(0, 1), new(1, 1)], part.Texture);
        Assert.All(part.Skin, skin => Assert.Equal(new(1, 1), Assert.Single(skin)));
        AssertClose(new(7, 6, 7), scene.GetPlace(2).Translation);
        Assert.Equal((-1, 0, 0), (scene.Nodes[0].Parent, scene.Nodes[1].Parent, scene.Nodes[2].Parent));

        json["extensionsRequired"] = new JsonArray("KHR_draco_mesh_compression");
        Assert.Contains("Compression", Assert.Throws<InvalidDataException>(() => GltfReader.Read(Glb(json, data))).Message, StringComparison.Ordinal);
        json.Remove("extensionsRequired");
        json["nodes"]![2]!["children"] = new JsonArray(0);
        Assert.Contains("w kółko", Assert.Throws<InvalidDataException>(() => GltfReader.Read(Glb(json, data))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Picture_survives_png()
    {
        var random = new Random(5);
        foreach (var hasAlpha in new[] { false, true })
        {
            var pixels = new byte[37 * 11 * 4];
            random.NextBytes(pixels);
            for (var i = 3; i < pixels.Length && !hasAlpha; i += 4)
                pixels[i] = 255;
            var image = PngFile.Read(PngFile.Write(new(37, 11, pixels)));
            Assert.Equal((37, 11), (image.Width, image.Height));
            Assert.Equal(pixels, image.Pixels);
        }
        Assert.Throws<InvalidDataException>(() => PngFile.Read([1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => PngFile.Read(PngFile.Write(new(4, 4, new byte[64]))[..45]));
    }

    [Theory]
    // Paleta po dwa bity z przezroczystością (E4 to numery 3, 2, 1, 0), szarość 16-bitowa i kolor z filtrem, który liczy różnicę od lewego piksela.
    [InlineData(2, 3, "00E4", "FF0000 00FF00 0000FF 010203", "80", "030201FF FF0000FF 00FF00FF 0000FF80", 4)]
    [InlineData(16, 0, "00 1234 FFFF", "", "", "121212FF FFFFFFFF", 2)]
    [InlineData(8, 2, "01 0A0B0C 010101", "", "", "0C0B0AFF 0D0C0BFF", 2)]
    public void Other_kinds_of_png_are_read(int bits, int kind, string row, string palette, string alpha, string expected, int width)
    {
        var image = PngFile.Read(Png(width, 1, bits, kind, Hex(row), Hex(palette), Hex(alpha)));

        Assert.Equal(Hex(expected), image.Pixels);
    }

    [Theory]
    [InlineData((int)DdsFormat.Dxt1, 8)]
    [InlineData((int)DdsFormat.Dxt3, 17)]
    [InlineData((int)DdsFormat.Dxt5, 8)]
    [InlineData((int)DdsFormat.Argb4444, 17)]
    [InlineData((int)DdsFormat.Rgb565, 8)]
    [InlineData((int)DdsFormat.Argb1555, 8)]
    [InlineData((int)DdsFormat.Argb8888, 0)]
    public void Texture_is_written_in_the_format_of_the_game(int number, int error)
    {
        var format = (DdsFormat)number;
        var hasAlpha = format is DdsFormat.Dxt3 or DdsFormat.Dxt5 or DdsFormat.Argb4444 or DdsFormat.Argb8888;
        // Łagodne przejście koloru w pionie, takie jak na zwykłej teksturze.
        var image = new TextureImage(32, 16, [.. Enumerable.Range(0, 32 * 16).SelectMany(i => new[] { (byte)(i / 32 * 8), (byte)(200 - i / 32 * 8), (byte)60, hasAlpha ? (byte)(255 - i / 32 * 10) : (byte)255 })]);

        var file = DdsWriter.Write(image, format);
        var (content, largest) = (DdsReader.Read(file, int.MaxValue), DdsReader.ReadLevels(file)[0]);

        Assert.Equal(format, DdsWriter.FindFormat(file));
        Assert.Equal((32, 16, 6), (content.Width, content.Height, content.Levels)); // aż do jednego piksela
        for (var i = 0; i < image.Pixels.Length; i++)
            Assert.InRange(largest.Pixels[i], image.Pixels[i] - error, image.Pixels[i] + error);
    }

    [Fact]
    public void Untouched_parts_of_a_mesh_stay_byte_for_byte()
    {
        using var game = new ExchangeFixture();
        var library = (ResourceLibrary)game.Load();
        var file = library.Read(library.GetFile(ExchangeFixture.Geometry)!, bytes => bytes);
        var parts = GeometryWriter.ReadVertices(file);

        Assert.Equal(file, GeometryWriter.Write(file, new Dictionary<(int, int), GamePart>(), []));

        var changed = GeometryWriter.Write(file, new Dictionary<(int, int), GamePart> { [(1, 0)] = GamePart.Empty }, [new([.. parts[1][0]], [0, 1, 2])]);
        var content = GeometryReader.Read(changed);
        Assert.Equal([12 * 3, 0, 3], content.Meshes.Select(mesh => mesh.Parts.Sum(part => part.Indices.Length)));
        Assert.Equal(parts[0][0], GeometryWriter.ReadVertices(changed)[0][0]);
        // Druga część zniknęła, więc pudełko kończy się na nowej: jednej ścianie kamienia.
        Assert.Equal(new(3.5f, 0.5f, 2), content.Max);
    }

    [Fact]
    public void Rewritten_clip_keeps_what_the_editor_does_not_know()
    {
        var original = CreateClip().ToArray();
        var clip = GrannyReader.ReadClip(original);

        var changed = GrannyReader.ReadClip(GrannyWriter.WriteClip(original, clip with { Duration = 2, Tracks = ExchangeFixture.Move.Tracks }, "Root"));

        Assert.Equal((clip.Name, 2f, clip.TimeStep), (changed.Name, changed.Duration, changed.TimeStep));
        Assert.Equal(clip.Markers, changed.Markers);
        Assert.Equal(("Flag.Transparency", 1f), (Assert.Single(changed.Numbers).Name, changed.Numbers[0].Curve.Points[0]));
        var track = Assert.Single(changed.Tracks);
        Assert.Equal("Arm", track.Bone);
        Assert.Equal(ExchangeFixture.Move.Tracks[0].Rotation.Points, track.Rotation.Points);
        Assert.Equal(ExchangeFixture.Move.Tracks[0].Rotation.Knots, track.Rotation.Knots);
    }

    [Fact]
    public void Skeleton_survives_the_file_of_the_game()
    {
        var skeleton = new SkeletonContent("Imp",
        [
            new("Root", -1, ExchangeFixture.Place(1, 2, 3), Matrix4x4.CreateTranslation(-1, -2, -3)),
            new("Długa nazwa kości", 0, new(new(4, 5, 6), ExchangeFixture.Turn(1), Matrix4x4.CreateScale(1, 2, 3)), Matrix4x4.CreateRotationX(2)),
        ]);
        var file = GrannyWriter.WriteSkeleton(null, skeleton);

        var read = GrannyReader.ReadSkeleton(file);
        Assert.Equal(skeleton.Name, read.Name);
        Assert.Equal(skeleton.Bones.Select(bone => bone.Parent), read.Bones.Select(bone => bone.Parent));
        Assert.Equal(skeleton.Bones.Select(bone => (bone.Rest, bone.InverseBind)), read.Bones.Select(bone => (bone.Rest, bone.InverseBind)));
        // Suma kontrolna obejmuje wszystko za nagłówkiem. H5-Render: research/reports/RN-06D.md
        var content = file.AsSpan(32 + BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(32 + 12)));
        Assert.Equal(U32(file, 32 + 8), Crc32.Get(content.ToArray()));
    }

    [Fact]
    public void Curves_of_an_editor_are_followed_between_keys()
    {
        // Krzywa sześcienna: styczne równe zero dają łagodny start i koniec, a w połowie drogi jest połowa.
        var channel = new GltfChannel([0, 1], [Vector4.Zero, Vector4.Zero, Vector4.Zero, Vector4.Zero, Vector4.One, Vector4.Zero], GltfInterpolation.Cubic);
        Assert.Equal((0f, 0.15625f, 0.5f, 1f), (channel.Read(0, false).X, channel.Read(0.25f, false).X, channel.Read(0.5f, false).X, channel.Read(3, false).X));
        Assert.Equal(0, new GltfChannel([0, 1], [Vector4.Zero, Vector4.One], GltfInterpolation.Step).Read(0.9f, false).X);
        Assert.Equal(0.9f, new GltfChannel([0, 1], [Vector4.Zero, Vector4.One]).Read(0.9f, false).X, 5);
    }

    private static uint U32(byte[] file, int at) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at));

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    private static void AssertClose(Vector3 expected, Vector3 actual) => Assert.InRange(Vector3.Distance(expected, actual), 0, 1e-5f);

    private static byte[] Glb(JsonObject json, byte[] data)
    {
        var text = Encoding.UTF8.GetBytes(json.ToJsonString());
        text = [.. text, .. Enumerable.Repeat((byte)' ', (4 - text.Length % 4) % 4)];
        return [.. "glTF"u8, .. BitConverter.GetBytes(2), .. BitConverter.GetBytes(28 + text.Length + data.Length),
            .. BitConverter.GetBytes(text.Length), .. "JSON"u8, .. text, .. BitConverter.GetBytes(data.Length), .. "BIN\0"u8, .. data];
    }

    private static byte[] Png(int width, int height, int bits, int kind, byte[] rows, byte[] palette, byte[] alpha)
    {
        using var packed = new MemoryStream();
        using (var deflate = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            deflate.Write(rows);
        return [0x89, .. "PNG\r\n\u001a\n"u8, .. Chunk("IHDR", [0, 0, 0, (byte)width, 0, 0, 0, (byte)height, (byte)bits, (byte)kind, 0, 0, 0]),
            .. Chunk("PLTE", palette), .. Chunk("tRNS", alpha), .. Chunk("IDAT", packed.ToArray()), .. Chunk("IEND", [])];

        static byte[] Chunk(string name, byte[] data)
        {
            byte[] content = [.. Encoding.ASCII.GetBytes(name), .. data];
            var (size, crc) = (new byte[4], new byte[4]);
            BinaryPrimitives.WriteInt32BigEndian(size, data.Length);
            BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.Get(content));
            return [.. size, .. content, .. crc];
        }
    }
}
