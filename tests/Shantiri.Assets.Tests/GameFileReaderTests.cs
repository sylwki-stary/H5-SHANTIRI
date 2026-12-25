using System.Buffers.Binary;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

public sealed class GameFileReaderTests : IDisposable
{
    private readonly GameFixture _game = new();

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Newer_date_wins_regardless_of_archive_order_and_letter_case()
    {
        _game.AddArchive("data/a.pak", ("Units/Imp.xdb", "nowy", GameFixture.New));
        _game.AddArchive("data/b.pak", ("units\\IMP.XDB", "stary", GameFixture.Old));

        var file = Assert.Single(_game.Load().Files);

        Assert.Equal(["a.pak", "b.pak"], file.Versions.Select(version => version.Source.Name));
        Assert.Equal(GameFixture.New, file.Winner.Modified);
    }

    [Fact]
    public void Equal_dates_keep_the_archive_mounted_first()
    {
        _game.AddArchive("UserMODs/a.h5u", ("x.txt", "mod", GameFixture.New));
        _game.AddArchive("data/b.pak", ("x.txt", "b", GameFixture.New));
        _game.AddArchive("data/A2.pak", ("x.txt", "a2", GameFixture.New));

        Assert.Equal(["A2.pak", "b.pak", "a.h5u"], Assert.Single(_game.Load().Files).Versions.Select(version => version.Source.Name));
    }

    [Fact]
    public void Mod_without_a_newer_date_does_not_win()
    {
        _game.AddArchive("data/data.pak", ("x.txt", "gra", GameFixture.New));
        _game.AddArchive("UserMODs/mod.h5u", ("x.txt", "mod", GameFixture.Old));

        Assert.Equal("data.pak", Assert.Single(_game.Load().Files).Winner.Source.Name);
    }

    [Theory]
    [InlineData(-2, "data.pak")]
    [InlineData(0, "data.pak")]
    [InlineData(2, "Pliki luzem w data")]
    public void Loose_file_wins_only_when_newer(int seconds, string winner)
    {
        _game.AddArchive("data/data.pak", ("Units/x.txt", "gra", GameFixture.New));
        _game.AddLoose("units/X.txt", "luzem", GameFixture.New.AddSeconds(seconds));

        var file = Assert.Single(_game.Load().Files);

        Assert.Equal(2, file.Versions.Count);
        Assert.Equal(winner, file.Winner.Source.Name);
    }

    [Fact]
    public void Reads_every_kind_of_archive_the_game_mounts()
    {
        foreach (var path in new[] { "data/a.pak", "Maps/b.h5m", "DuelPresets/c.h5p", "UserCampaigns/d.h5c", "UserMODs/e.h5u", "UserMODs/f.zip", "UserMODs/g.txt" })
            _game.AddArchive(path, (path, "x", GameFixture.Old));

        Assert.Equal(["a.pak", "b.h5m", "c.h5p", "d.h5c", "e.h5u", "f.zip"], _game.Load().Sources.Select(source => source.Name));
    }

    [Fact]
    public void Empty_entries_do_not_exist_for_the_game()
    {
        _game.AddArchive("data/a.pak", ("empty.txt", "", GameFixture.New), ("folder/", "", GameFixture.New), ("x.txt", "x", GameFixture.Old));

        Assert.Equal("x.txt", Assert.Single(_game.Load().Files).Path);
    }

    [Fact]
    public void Entry_counter_is_ignored()
    {
        // Tak jest w data.pak: plików jest więcej, niż mieści 16-bitowy licznik.
        var path = _game.AddArchive("data/a.pak", ("1", "x", GameFixture.Old), ("2", "x", GameFixture.Old), ("3", "x", GameFixture.Old));
        Patch(path, bytes => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(bytes.Length - 12), 1));

        Assert.Equal(3, _game.Load().Files.Count);
    }

    [Fact]
    public void Damaged_archive_is_reported_and_the_rest_still_works()
    {
        _game.AddArchive("data/good.pak", ("x.txt", "x", GameFixture.Old));
        var path = _game.AddArchive("data/bad.pak", ("y.txt", "y", GameFixture.Old));
        Patch(path, bytes => bytes[BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(bytes.Length - 6))] = 0);
        File.WriteAllBytes(Path.Combine(_game.Path, "data", "short.pak"), [1, 2, 3]);

        var library = _game.Load();

        Assert.Equal("x.txt", Assert.Single(library.Files).Path);
        Assert.Collection(library.Problems, text => Assert.Contains("bad.pak", text), text => Assert.Contains("short.pak", text));
    }

    [Fact]
    public void Opens_the_chosen_version()
    {
        var text = string.Concat(Enumerable.Repeat("Sukkub ", 500));
        _game.AddArchive("data/a.pak", ("x.txt", text, GameFixture.Old));
        _game.AddLoose("x.txt", "luzem", GameFixture.New);
        var library = _game.Load();
        var file = Assert.Single(library.Files);

        Assert.Equal("luzem", Read(library, file, file.Versions[0]));
        Assert.Equal(text, Read(library, file, file.Versions[1]));
    }

    [Fact]
    public void Wrong_unpacked_size_is_an_error()
    {
        var path = _game.AddArchive("data/a.pak", ("x.txt", new string('x', 100), GameFixture.Old));
        Patch(path, bytes => bytes[0x16] = 50);
        var library = _game.Load();
        var file = Assert.Single(library.Files);

        Assert.Throws<InvalidDataException>(() => library.Open(file, file.Winner));
    }

    [Fact]
    public void Streamed_archive_is_explained()
    {
        Patch(_game.AddArchive("data/data.pak", ("a.txt", "abc", GameFixture.Old)), bytes =>
        {
            bytes[6] |= 8;
            bytes.AsSpan(0x12, 8).Clear();
        });
        var library = _game.Load();

        Assert.Contains("strumieniowo", Assert.Throws<InvalidDataException>(() => library.ReadContent(library.GetFile("a.txt")!)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Archives_in_data_are_not_resources_themselves()
    {
        _game.AddArchive("data/a.pak", ("x.txt", "x", GameFixture.Old));

        var library = _game.Load();

        Assert.Equal("x.txt", Assert.Single(library.Files).Path);
        Assert.Equal(ResourceSourceKind.Archive, Assert.Single(library.Sources).Kind);
    }

    private static string Read(IResourceLibrary library, ResourceFile file, ResourceVersion version)
    {
        using var reader = new StreamReader(library.Open(file, version));
        return reader.ReadToEnd();
    }

    private static void Patch(string path, Action<byte[]> change)
    {
        var bytes = File.ReadAllBytes(path);
        change(bytes);
        File.WriteAllBytes(path, bytes);
    }
}
