using Xunit;

namespace Shantiri.Core.Tests;

public sealed class GameFolderTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Finds_archives_regardless_of_letter_case()
    {
        var data = _folder.Create("Data");
        foreach (var name in new[] { "data.pak", "A2P1-data.PAK", "readme.txt" })
            File.WriteAllBytes(Path.Combine(data, name), []);

        var game = GameFolder.Check(_folder.Path);

        Assert.True(game.IsReady);
        Assert.Equal(["A2P1-data.PAK", "data.pak"], game.Archives.Select(archive => archive.Name));
    }

    [Fact]
    public void Counts_mods_and_maps_that_the_game_mounts()
    {
        var game = _folder.CreateGame();
        foreach (var name in new[] { "UserMODs/a.h5u", "UserMODs/b.zip", "UserMODs/c.txt", "Maps/d.h5m", "Maps/Multiplayer/e.h5m" })
        {
            var file = Path.Combine(game, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, [1, 2, 3]);
        }

        var result = GameFolder.Check(game);

        Assert.Equal(["a.h5u", "b.zip"], result.Mods.Select(mod => mod.Name));
        Assert.Equal(3, result.Mods[0].Size);
        Assert.Equal(["d.h5m"], result.Maps.Select(map => map.Name));
    }

    [Fact]
    public void Mod_name_becomes_a_file_the_game_mounts()
    {
        var game = GameFolder.Check(_folder.CreateGame());

        Assert.Equal(Path.Combine(game.Path, "UserMODs", "Ognisty rycerz.h5u"), game.FindModPath(" Ognisty rycerz "));
        Assert.Equal(Path.Combine(game.Path, "UserMODs", "a.H5U"), game.FindModPath("a.H5U"));
        Assert.All(["", " ", "../a", "a\\b", "a?", "a."], name => Assert.Null(game.FindModPath(name)));
    }

    [Fact]
    public void Knows_which_paths_are_inside()
    {
        var game = GameFolder.Check(_folder.CreateGame());

        Assert.All([game.Path, Path.Combine(game.Path, "data", "a.txt"), Path.Combine(game.Path, "x", "..", "Maps")], path => Assert.True(game.Contains(path)));
        Assert.All([game.Path + "2", Path.Combine(game.Path, "..", "b")], path => Assert.False(game.Contains(path)));
    }

    [Fact]
    public void Explains_why_a_folder_cannot_be_used()
    {
        Assert.Contains("nie istnieje", GameFolder.Check(Path.Combine(_folder.Path, "missing")).Problem);
        Assert.Contains("katalogu data", GameFolder.Check(_folder.Path).Problem);

        _folder.Create("data");
        Assert.Contains("archiwów PAK", GameFolder.Check(_folder.Path).Problem);
    }
}
