using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

public sealed class ContentTests
{
    [Fact]
    public void Dxt1_block_gives_four_colors_and_transparency()
    {
        // Czerwony i niebieski. Kolejność rosnąca oznacza trzeci kolor po połowie i czwarty przezroczysty.
        byte[] block = [0x1F, 0x00, 0x00, 0xF8, 0b11100100, 0, 0, 0];
        var image = ReadTexture(Dds(4, 4, 1, "DXT1", block)).Image;

        Assert.Equal([255, 0, 0, 255, 0, 0, 255, 255, 127, 0, 127, 255, 0, 0, 0, 0], image.Pixels[..16]);
    }

    [Fact]
    public void Dxt3_and_dxt5_keep_their_alpha()
    {
        byte[] color = [0xFF, 0xFF, 0, 0, 0, 0, 0, 0];
        var plain = ReadTexture(Dds(4, 4, 1, "DXT3", [0xF8, 0, 0, 0, 0, 0, 0, 0, .. color])).Image;
        Assert.Equal((136, 255, 0), (plain.Pixels[3], plain.Pixels[7], plain.Pixels[11]));

        var smooth = ReadTexture(Dds(4, 4, 1, "DXT5", [200, 60, 0b10001000, 0, 0, 0, 0, 0, .. color])).Image;
        Assert.Equal((200, 60, 180), (smooth.Pixels[3], smooth.Pixels[7], smooth.Pixels[11]));
    }

    [Fact]
    public void Uncompressed_formats_follow_the_green_mask()
    {
        Assert.Equal([0, 0, 255, 255], ReadTexture(Dds(1, 1, 0, 16, 0x7E0, [0x00, 0xF8])).Image.Pixels);
        Assert.Equal([0, 255, 0, 0], ReadTexture(Dds(1, 1, 0, 16, 0x3E0, [0xE0, 0x03])).Image.Pixels);
        Assert.Equal([0, 0, 255, 136], ReadTexture(Dds(1, 1, 0, 16, 0xF0, [0x00, 0x8F])).Image.Pixels);
        Assert.Equal([1, 2, 3, 4], ReadTexture(Dds(1, 1, 0, 32, 0xFF00, [1, 2, 3, 4])).Image.Pixels);
        Assert.Throws<InvalidDataException>(() => ReadTexture(Dds(1, 1, 0, 24, 0xFF00, [1, 2, 3])));
    }

    [Theory]
    [InlineData(int.MaxValue, 8, 4)]
    [InlineData(3, 4, 2)]
    [InlineData(1, 1, 1)]
    public void Smallest_sufficient_level_is_read(int wanted, int width, int height)
    {
        var file = Dds(8, 4, 4, 32, 0xFF00, new byte[(32 + 8 + 2 + 1) * 4]);
        var texture = DdsReader.Read(file, wanted);

        Assert.Equal((8, 4, 4), (texture.Width, texture.Height, texture.Levels));
        Assert.Equal((width, height), (texture.Image.Width, texture.Image.Height));
    }

    [Theory]
    [InlineData("DXT1", 3)]
    [InlineData(null, 5)]
    public void Model_uses_only_the_levels_that_the_game_uses(string? code, int expected)
    {
        var file = code is null ? Dds(32, 32, 6, 32, 0xFF00, new byte[1365 * 4]) : Dds(32, 32, 6, code, new byte[87 * 8]);

        Assert.Equal(Enumerable.Range(0, expected).Select(level => 32 >> level), DdsReader.ReadLevels(file).Select(level => level.Width));
    }

    [Fact]
    public void Truncated_texture_keeps_the_complete_levels()
    {
        Assert.Equal(1, ReadTexture(Dds(8, 4, 4, 32, 0xFF00, new byte[33 * 4])).Levels);
        Assert.Throws<InvalidDataException>(() => ReadTexture(Dds(8, 4, 4, 32, 0xFF00, new byte[30 * 4])));
    }

    [Fact]
    public void Geometry_is_described_by_meshes_and_parts()
    {
        var part = Block(1, [
            .. Vector(2, 2, [.. Floats(1, 2, 3), .. Floats(-1, 5, 0)]),
            // UV 1 i -0,5, druga para 0,5 i 0, normalna wzdłuż Y: bajty z, y, x.
            .. Vector(3, 3, [.. new byte[20], 0, 8, 0, 0xFC, 0, 4, 0, 0, 128, 255, 128, 0, .. new byte[8], .. new byte[20]]),
            .. Vector(4, 2, [.. new byte[24], .. Floats(0.75f, 0.25f, 0, 0), 191, 64, 0, 0, 5, 7, 0, 0]),
            .. Vector(5, 3, [0, 0, 1, 0, 0, 0]),
            .. Vector(7, 1, [0, 0, 1, 0, 2, 0]),
            .. Block(8, [.. Block(2, [1, 0, 0, 0]), .. Block(1, [.. Block(2, [0xD, 0, 0, 0]), .. Vector(3, 3, [.. new byte[4], 1, 2, 3, 4, .. new byte[4]])])])]);
        var file = Envelope(Block(2, [.. Block(2, [2, 0, 0, 0]), .. Block(1, part), .. Block(1, [.. part, .. part])]));

        var geometry = GeometryReader.Read(file);

        Assert.Equal([1, 2], geometry.Meshes.Select(mesh => mesh.Parts.Count));
        Assert.Equal((new Vector3(-1, 2, 0), new Vector3(1, 5, 3)), (geometry.Min, geometry.Max));
        var first = geometry.Meshes[0].Parts[0];
        // Wierzchołek 1 ma drugie położenie, a z nim jego kości.
        Assert.Equal([default, new(new(0.75f, 0.25f, 0, 0), 191 | 64 << 8, 5 | 7 << 8), default], first.Skin);
        Assert.Equal([0, 1, 2], first.Indices);
        Assert.Equal(new(new(-1, 5, 0), Vector3.UnitY, new(1, -0.5f), new(0.5f, 0), 0x04030201), first.Vertices[1]);
    }

    [Fact]
    public void Triangles_have_to_point_at_existing_vertices()
    {
        var part = Block(1, [
            .. Vector(2, 1, new byte[12]), .. Vector(3, 1, new byte[20]), .. Vector(5, 1, new byte[2]), .. Vector(7, 1, [0, 0, 0, 0, 1, 0])]);
        Assert.Throws<InvalidDataException>(() => GeometryReader.Read(Envelope(Block(2, Block(1, part)))));
    }

    [Fact]
    public void Broken_geometry_is_an_error()
    {
        var tooShort = Envelope(Block(2, Block(1, Block(1, Vector(2, 100, new byte[12])))));
        Assert.Throws<InvalidDataException>(() => GeometryReader.Read(tooShort));
        Assert.Throws<InvalidDataException>(() => GeometryReader.Read([4, 2, 0]));
    }

    [Fact]
    public void Skeleton_lists_bones_with_parents()
    {
        var file = new GrannyFile();
        file.Int(0x3C, 1).Link(0x40, 0x100).Link(0x100, 0x110);            // jeden model
        file.Link(0x114, 0x120).Text(0x120, 0x180, "Imp").Int(0x124, 2).Link(0x128, 0x200);
        file.Text(0x200, 0x190, "Root").Int(0x204, -1).Text(0x29C, 0x1A0, "Head").Int(0x2A0, 0);

        // Druga kość ma położenie, obrót i skalę, a pierwsza tylko obrót. Jej skala bez bitu 4 się nie liczy.
        file.Int(0x208, 2).Float(0x224, 1).Float(0x228, 9);
        file.Int(0x2A4, 7).Floats(0x2A8, 1, 2, 3, 0, 0, 0, 1, 1, 2, 3, 4, 5, 6, 7, 8, 9).Float(0x2E8, 5);

        var skeleton = GrannyReader.ReadSkeleton(file.ToArray());

        Assert.Equal("Imp", skeleton.Name);
        Assert.Equal([("Root", -1), ("Head", 0)], skeleton.Bones.Select(bone => (bone.Name, bone.Parent)));
        Assert.Equal(new(Vector3.Zero, Quaternion.Identity, Matrix4x4.Identity), skeleton.Bones[0].Rest);
        Assert.Equal(new(new(1, 2, 3), Quaternion.Identity, new(1, 4, 7, 0, 2, 5, 8, 0, 3, 6, 9, 0, 0, 0, 0, 1)), skeleton.Bones[1].Rest);
        Assert.Equal(5, skeleton.Bones[1].InverseBind.M11);
        Assert.Equal(skeleton.Bones, GrannyReader.ReadSkeleton(file.ToArray(0x80000015)).Bones); // nowsza wersja ma szkielet w tym samym miejscu
        Assert.Throws<InvalidDataException>(() => GrannyReader.ReadSkeleton(file.Int(0x2A0, 2).ToArray()));
    }

    [Fact]
    public void Clip_has_duration_tracks_and_markers()
    {
        var file = CreateClip();

        var clip = GrannyReader.ReadClip(file.ToArray());

        Assert.Equal(("attack", 1.5f, 0.04f), (clip.Name, clip.Duration, clip.TimeStep));
        var track = Assert.Single(clip.Tracks);
        Assert.Equal(("Head", 1), (track.Bone, track.Position.Degree));
        Assert.Equal([0, 1.5f], track.Position.Knots);
        Assert.Equal([1, 2, 3, 4, 5, 6], track.Position.Points);
        Assert.Empty(track.Rotation.Points);
        Assert.Equal(("Flag.Transparency", 1f), (Assert.Single(clip.Numbers).Name, clip.Numbers[0].Curve.Points[0]));
        Assert.Equal([new(0.5f, "hit")], clip.Markers);
        Assert.Throws<InvalidDataException>(() => GrannyReader.ReadSkeleton(file.ToArray()));
        Assert.Throws<InvalidDataException>(() => GrannyReader.ReadClip(file.ToArray(0x80000015)));
        Assert.Throws<InvalidDataException>(() => GrannyReader.ReadClip(file.Int(0x210, 5).ToArray()));
    }

    [Fact]
    public void Clip_of_the_oldest_version_has_three_fields_less()
    {
        var file = new GrannyFile();
        file.Int(0x4C, 1).Link(0x50, 0x100).Link(0x100, 0x110);
        file.Text(0x110, 0x180, "attack").Float(0x114, 1.5f).Float(0x118, 0.04f).Int(0x11C, 1).Link(0x120, 0x130).Link(0x130, 0x140);
        file.Int(0x144, 2).Link(0x148, 0x240).Int(0x14C, 1).Link(0x150, 0x200).Int(0x154, 1).Link(0x158, 0x170).Int(0x174, 1).Link(0x178, 0x1A0);
        file.Float(0x1A0, 0.5f).Text(0x1A4, 0x190, "hit");
        file.Text(0x200, 0x1B0, "Head").Int(0x210, 3).Link(0x214, 0x290).Floats(0x290, 1, 2, 3);
        file.Text(0x240, 0x1C0, "Flag.Transparency").Int(0x250, 1).Link(0x254, 0x290);
        file.Text(0x258, 0x1E0, "Eye.Transparency").Int(0x268, 1).Link(0x26C, 0x298);

        var clip = GrannyReader.ReadClip(file.ToArray(0x80000010));

        Assert.Equal(("attack", 1.5f, 0.04f), (clip.Name, clip.Duration, clip.TimeStep));
        Assert.Equal([1, 2, 3], Assert.Single(clip.Tracks).Position.Points);
        Assert.Equal([("Flag.Transparency", 1f), ("Eye.Transparency", 3f)], clip.Numbers.Select(track => (track.Name, track.Curve.Points[0])));
        Assert.Equal([new(0.5f, "hit")], clip.Markers);
        Assert.Throws<InvalidDataException>(() => GrannyReader.ReadClip(file.ToArray(0x80000012)));
    }

    // Strumień i wynik utworzył modelem z badań skrypt research/reproduction/rn22a.py w H5-Render. To losowe dane, nie plik gry.
    [Fact]
    public void Oodle1_stream_is_unpacked()
    {
        const string packed =
            "ff000000ff00000041414141ff0e0000ff000000414141410059020000010000414141410204881c5f66ffb9f8ac03ddd9bb034762b32d5be61a16b9"
            + "399c71dcb4d50b197fffa33bb028a370047b1edcfdfc629cb375418fe5fc87a9524982ae942296e93871b13717a9c213391e8ca0dbfda12b900d6aed"
            + "ef6fd21bb08c9f23610e11aae21eba4c64a339b38df20818699630287bb88e257cf3206df79c350e798246a6682c3fc6b91c88dd4996fd04a56e0a0c"
            + "4cf9c1fb19c9b57dd80010b7e5751b24e235fe94157c6c228f757d7d3584bcc085ef3f0e95efd381b410";
        const string expected =
            "8246a1e43f46f38bc78b7c96c78b158bc731438bddaf3c96ddafba969246ba91dd75a1b338fa99f1b3f7efa4b3d318f4ea5bc88e78780e10ead3c82d"
            + "01784f9c0190c8a401f34fee78700e1015704f9c5170339c2a474f8448d3920ae695e488aa40ec510640ec515c05ec0c2dd4388c0605388c231738e1"
            + "2340c55123cf8b67ae39c530f839e659063989592395ae595c3737598e3764595a3738f9f037d98c363796b28e178d595a955ee53668ad883668e6f9"
            + "5a4673aa5a850c075a0c0caa260c733f8f46cb19";

        Assert.Equal(expected, Convert.ToHexStringLower(Oodle1.Unpack(Convert.FromHexString(packed), [40, 90, 200])));
    }

    [Fact]
    public void Library_chooses_the_reader_and_reports_damaged_files()
    {
        using var game = new GameFixture();
        game.AddArchive("data/data.pak",
            ("bin/Geometries/A", "xx", GameFixture.Old), ("bin/Skeletons/A", "xx", GameFixture.Old), ("bin/animations/A", "xx", GameFixture.Old),
            ("a.dds", "xx", GameFixture.Old), ("a.ogg", "xx", GameFixture.Old), ("a.bin", "xx", GameFixture.Old));
        var library = game.Load();

        Assert.Null(library.ReadContent(library.GetFile("a.bin")!));
        foreach (var path in new[] { "bin/Geometries/A", "bin/Skeletons/A", "bin/Animations/A", "a.dds", "a.ogg" })
            Assert.Throws<InvalidDataException>(() => library.ReadContent(library.GetFile(path)!));
    }

    [Fact]
    public void Texture_is_found_through_a_material()
    {
        using var game = new GameFixture();
        game.AddArchive("data/data.pak",
            ("m.xdb", "<Material><Texture href=\"/t.xdb#xpointer(/Texture)\"/></Material>", GameFixture.Old),
            ("t.xdb", "<Texture><DestName href=\"t.dds\"/></Texture>", GameFixture.Old),
            ("loop.xdb", "<Material><Texture href=\"/loop.xdb#xpointer(/Texture)\"/></Material>", GameFixture.Old),
            ("t.dds", "x", GameFixture.Old));
        var library = game.Load();

        Assert.Equal("t.dds", library.FindTexture(library.ReadObject(library.GetFile("m.xdb")!))?.Path);
        Assert.Null(library.FindTexture(library.ReadObject(library.GetFile("loop.xdb")!)));
    }

    private static TextureContent ReadTexture(byte[] file) => DdsReader.Read(file, int.MaxValue);

    private static byte[] Dds(int width, int height, int mips, string code, byte[] data) =>
        Dds(width, height, mips, 4, BitConverter.ToInt32(Encoding.ASCII.GetBytes(code)), 0, 0, data);

    internal static byte[] Dds(int width, int height, int mips, int bits, int green, byte[] data) =>
        Dds(width, height, mips, 0x41, 0, bits, green, data);

    private static byte[] Dds(int width, int height, int mips, int flags, int code, int bits, int green, byte[] data)
    {
        var header = new byte[128];
        "DDS "u8.CopyTo(header);
        foreach (var (at, value) in new[] { (12, height), (16, width), (28, mips), (80, flags), (84, code), (88, bits), (96, green) })
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(at), value);
        return [.. header, .. data];
    }

    internal static byte[] Envelope(byte[] root) => [.. Block(4, [4, 0, 0, 0]), .. Block(1, root), .. Block(0, []), .. Block(2, [])];

    internal static byte[] Block(byte tag, byte[] data) => data.Length < 128
        ? [tag, (byte)(data.Length * 2), .. data]
        : [tag, .. BitConverter.GetBytes(data.Length * 2 | 1), .. data];

    internal static byte[] Vector(byte tag, int count, byte[] data) => Block(tag, [.. Block(1, BitConverter.GetBytes(count)), .. Block(2, data)]);

    internal static byte[] Floats(params float[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    /// <summary>Klip z jedną kością, przezroczystością jednej siatki i znacznikiem trafienia.</summary>
    internal static GrannyFile CreateClip()
    {
        var file = new GrannyFile();
        file.Int(0x4C, 1).Link(0x50, 0x100).Link(0x100, 0x110);
        file.Text(0x110, 0x180, "attack").Float(0x114, 1.5f).Float(0x118, 0.04f).Int(0x120, 1).Link(0x124, 0x130).Link(0x130, 0x140);
        file.Int(0x144, 1).Link(0x148, 0x240).Int(0x14C, 1).Link(0x150, 0x200).Int(0x15C, 1).Link(0x160, 0x170).Int(0x174, 1).Link(0x178, 0x1A0);
        file.Float(0x1A0, 0.5f).Text(0x1A4, 0x190, "hit");
        // Kość z krzywą położenia stopnia 1 i jedna liczba stała.
        file.Text(0x200, 0x1B0, "Head").Int(0x204, 1).Int(0x208, 2).Link(0x20C, 0x280).Int(0x210, 6).Link(0x214, 0x290);
        file.Floats(0x280, 0, 1.5f).Floats(0x290, 1, 2, 3, 4, 5, 6);
        file.Text(0x240, 0x1C0, "Flag.Transparency").Int(0x24C, 1).Link(0x250, 0x280).Int(0x254, 1).Link(0x258, 0x290);
        return file;
    }

    /// <summary>Plik Granny z jedną niespakowaną sekcją. Korzeń zaczyna się od zera.</summary>
    internal sealed class GrannyFile
    {
        private readonly byte[] _data = new byte[0x400];
        private readonly List<int> _links = [];

        public GrannyFile Int(int at, int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(_data.AsSpan(at), value);
            return this;
        }

        public GrannyFile Float(int at, float value) => Int(at, BitConverter.SingleToInt32Bits(value));

        public GrannyFile Floats(int at, params float[] values)
        {
            foreach (var (index, value) in values.Index())
                Float(at + index * 4, value);
            return this;
        }

        public GrannyFile Link(int at, int target)
        {
            _links.AddRange([at, 0, target]);
            return this;
        }

        public GrannyFile Text(int at, int target, string text)
        {
            Encoding.ASCII.GetBytes(text, _data.AsSpan(target));
            return Link(at, target);
        }

        public byte[] ToArray(uint tag = 0x80000013)
        {
            const int table = 40, data = 32 + table + 44;
            int[] header = [6, 0, 0, table, 1, 0, 0, 0, 0, unchecked((int)tag)];
            int[] section = [0, data, _data.Length, _data.Length, 4, 0, 0, data + _data.Length, _links.Count / 3, 0, 0];
            return
            [
                .. Convert.FromHexString("b867b0caf86db10f84728c7e5e19001e"), .. new byte[16],
                .. header.Concat(section).SelectMany(BitConverter.GetBytes), .. _data, .. _links.SelectMany(BitConverter.GetBytes),
            ];
        }
    }
}
