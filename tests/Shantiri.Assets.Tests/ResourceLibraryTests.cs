using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

public sealed class ResourceLibraryTests : IDisposable
{
    private readonly GameFixture _game = new();
    private readonly IResourceLibrary _library;

    public ResourceLibraryTests()
    {
        _game.AddArchive("data/data.pak",
            ("readme.txt", "x", GameFixture.Old),
            ("Units/Imp.(Model).xdb", "x", GameFixture.Old),
            ("Units/Inferno/Imp.dds", new string('x', 20_000), GameFixture.Old),
            ("UnitsOld/Imp.dds", "x", GameFixture.Old));
        _game.AddArchive("data/patch.pak",
            ("Units/Inferno/Imp.dds", "nowa", GameFixture.New),
            ("Patch/Deep/new.lua", "x", GameFixture.New));
        _library = _game.Load();
    }

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Browsing_shows_subfolders_and_direct_files()
    {
        var root = Find(new());
        Assert.Equal(["Patch", "Units", "UnitsOld"], root.Folders);
        Assert.Equal(["readme.txt"], root.Files.Select(file => file.Name));

        var units = Find(new() { Folder = "units" });
        Assert.Equal(["Inferno"], units.Folders);
        Assert.Equal(2, units.SearchedCount); // bez UnitsOld
    }

    [Fact]
    public void Source_shows_only_its_own_folders_and_files()
    {
        var patch = _library.Sources.Single(source => source.Name == "patch.pak");

        Assert.Equal(["Patch", "Units"], _library.GetFolders(patch, ""));
        Assert.Equal(2, Find(new() { Source = patch }).SearchedCount);
    }

    [Fact]
    public void Text_needs_every_word_and_searches_subfolders()
    {
        Assert.Equal(["Units/Inferno/Imp.dds"], Paths(new() { Text = "IMP inferno" }));
        Assert.Equal(["UnitsOld/Imp.dds"], Paths(new() { Text = "imp", Folder = "UnitsOld" }));
        Assert.Equal(3, Paths(new() { Text = "imp", Folder = "UnitsOld", WholeSource = true }).Length);
    }

    [Fact]
    public void Filters_combine_and_counts_show_the_effect_of_changing_one()
    {
        var result = Find(new() { Text = "imp", Kind = ResourceKind.Texture });

        Assert.Equal(2, result.Files.Count);
        Assert.Equal(1, result.Kinds[ResourceKind.Model]);
        Assert.Equal(2, result.Extensions[".dds"]);
        Assert.False(result.Extensions.ContainsKey(".xdb"));
    }

    [Fact]
    public void Many_versions_filter_finds_overridden_files()
    {
        Assert.Equal(["Units/Inferno/Imp.dds"], Paths(new() { ManyVersions = true }));
    }

    [Fact]
    public void Results_can_be_sorted_by_size()
    {
        Assert.Equal("Units/Inferno/Imp.dds", Paths(new() { Text = "imp", Order = ResourceOrder.Size, Descending = true })[0]);
    }

    [Fact]
    public void Chosen_version_is_read_while_search_still_describes_the_game()
    {
        using var game = new GameFixture();
        game.AddArchive("data/a.pak", ("a.txt", "stara", GameFixture.Old), ("b.txt", "inna", GameFixture.Old));
        game.AddArchive("data/b.pak", ("a.txt", "nowa", GameFixture.New));
        var library = game.Load();
        var file = library.GetFile("a.txt")!;
        string ReadText(IResourceLibrary from) => ((TextContent)from.ReadContent(from.GetFile("a.txt")!)!).Text;

        var changed = library.WithVersions(new Dictionary<string, ResourceVersion> { ["a.txt"] = file.Versions[1] });

        Assert.Equal(("nowa", "stara"), (ReadText(library), ReadText(changed)));
        Assert.Equal("a.txt", Assert.Single(changed.Find(new() { Text = "nowa", InTexts = true }, TestContext.Current.CancellationToken).Files).Path);
        Assert.Equal("stara", ReadText(changed.WithLinks(TestContext.Current.CancellationToken)));
        Assert.Null(changed.WithVersions(new Dictionary<string, ResourceVersion>()).GetFile("a.txt")!.Chosen);

        // Po odświeżeniu ta sama wersja może mieć inną datę, a źródła może już nie być.
        var moved = new Dictionary<string, ResourceVersion> { ["a.txt"] = file.Versions[1] with { DosTime = 7 }, ["brak.txt"] = file.Winner };
        Assert.Equal("stara", ReadText(library.WithVersions(moved)));
        var gone = new Dictionary<string, ResourceVersion> { ["a.txt"] = new(new("x", "x", ResourceSourceKind.Extra), 1, 1) };
        Assert.Equal("nowa", ReadText(library.WithVersions(gone)));
    }

    [Theory]
    [InlineData("a/Obelisk.(Model).xdb", ResourceKind.Model)]
    [InlineData("a/obelisk.(model).XDB", ResourceKind.Model)]
    [InlineData("_(Model)/x.(Effect).xdb", ResourceKind.Effect)]
    [InlineData("Lights/_(AmbientLight)/Tests/c2m3.xdb", ResourceKind.Light)]
    [InlineData("UI/x.(WindowSimple).xdb", ResourceKind.Interface)]
    [InlineData("a/x.(AdvMapBuildingShared).xdb", ResourceKind.Data)]
    [InlineData("a/x.xdb", ResourceKind.Data)]
    [InlineData("bin/Geometries/0001", ResourceKind.Geometry)]
    [InlineData("bin/Effects/0001", ResourceKind.Particles)]
    [InlineData("Maps/MapScript.lua", ResourceKind.Script)]
    [InlineData("x", ResourceKind.Other)]
    public void Kind_comes_from_the_name(string path, ResourceKind kind)
    {
        using var game = new GameFixture();
        game.AddArchive("data/a.pak", (path, "x", GameFixture.Old));

        Assert.Equal(kind, Assert.Single(game.Load().Files).Kind);
    }

    private ResourceResult Find(ResourceQuery query) => _library.Find(query, TestContext.Current.CancellationToken);

    private string[] Paths(ResourceQuery query) => [.. Find(query).Files.Select(file => file.Path)];
}
