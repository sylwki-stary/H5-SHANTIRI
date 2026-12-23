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
        Assert.Equal(["A2P1-data.PAK", "data.pak"], game.Archives);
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
