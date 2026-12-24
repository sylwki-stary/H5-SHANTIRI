using Xunit;

namespace Shantiri.Core.Tests;

public sealed class WorkspaceTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Opening_the_same_file_again_returns_to_its_tab()
    {
        var workspace = new Workspace().Open("Units/A.xdb").Open("Units/B.xdb").Open("units/a.XDB");

        Assert.Equal(["Units/A.xdb", "Units/B.xdb"], workspace.Tabs);
        Assert.Equal("Units/A.xdb", workspace.CurrentTab);
        Assert.Equal(["units/a.XDB", "Units/B.xdb"], workspace.Recent);
    }

    [Fact]
    public void Too_many_tabs_close_the_one_not_seen_for_the_longest_time()
    {
        var workspace = new Workspace();
        for (var i = 0; i < Workspace.MaxTabs; i++)
            workspace = workspace.Open($"{i}");
        workspace = workspace.Open("0").Open("nowy");

        Assert.Equal(Workspace.MaxTabs, workspace.Tabs.Count);
        Assert.Contains("0", workspace.Tabs);
        Assert.DoesNotContain("1", workspace.Tabs);
        Assert.Equal("nowy", workspace.CurrentTab);
        Assert.Contains("1", workspace.Recent);
    }

    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "c")]
    [InlineData("c", "b")]
    public void Closing_the_current_tab_shows_its_neighbour(string closed, string next)
    {
        var workspace = new Workspace().Open("a").Open("b").Open("c").Open(closed).Close(closed);

        Assert.Equal(next, workspace.CurrentTab);
        Assert.Equal(2, workspace.Tabs.Count);
    }

    [Fact]
    public void Closing_another_tab_leaves_the_current_one()
    {
        var workspace = new Workspace().Open("a").Open("b");

        Assert.Equal("b", workspace.Close("a").CurrentTab);
        Assert.Null(workspace.Close("a").Close("b").CurrentTab);
        Assert.Same(workspace, workspace.Close("inny"));
        Assert.Equal(["a"], workspace.CloseOthers("a").Tabs);
    }

    [Fact]
    public void Favorite_can_be_added_and_removed()
    {
        var workspace = new Workspace().ToggleFavorite("Units/A.xdb");
        Assert.True(workspace.IsFavorite("units/a.xdb"));
        Assert.False(workspace.ToggleFavorite("units/a.xdb").IsFavorite("Units/A.xdb"));
    }

    [Fact]
    public void Everything_is_remembered_until_the_next_start()
    {
        var saved = new Workspace
        {
            View = ViewIds.Assets,
            Window = new(10, 20, 1300, 900, IsMaximized: true),
            Sizes = new Dictionary<string, double> { ["object.parts"] = 270 },
            Browser = new() { Source = "data.pak", Folder = "Units", Kind = ResourceKind.Texture, Size = ResourceSize.Large, ShowsTiles = true },
        }.Open("Units/A.xdb").ToggleFavorite("Units/B.xdb");
        CreateSession().Workspace = saved;

        var read = CreateSession().Workspace;
        Assert.Equal((saved.View, saved.Window, saved.Browser, saved.CurrentTab), (read.View, read.Window, read.Browser, read.CurrentTab));
        Assert.Equal(saved.Tabs, read.Tabs);
        Assert.Equal(saved.Favorites, read.Favorites);
        Assert.Equal(270, read.Sizes["object.parts"]);
    }

    [Fact]
    public void Settings_from_an_older_version_still_work()
    {
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "settings.json"), """{ "SharpTextures": true }""");

        var session = CreateSession();
        Assert.True(session.SharpTextures);
        Assert.Empty(session.Workspace.Tabs);
    }

    private string Data => Path.Combine(_folder.Create("dane"), "Data");

    private CoreSession CreateSession() => new([], new SettingsStore(Data));
}
