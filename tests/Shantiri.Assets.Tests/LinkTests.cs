using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

public sealed class LinkTests : IDisposable
{
    private readonly GameFixture _game = new();
    private readonly IResourceLibrary _library;

    public LinkTests()
    {
        _game.AddArchive("data/data.pak",
            ("Units/Imp.xdb", "<Character><Model href=\"Imp.(Effect).xdb#xpointer(/Model)\"/><Model2 href=\"imp.(effect).xdb#xpointer(/Model)\"/></Character>", GameFixture.Old),
            ("Units/Imp.(Effect).xdb", "<Model><Materials><Item href=\"#n:inline(Material)\" id=\"a\"><Material><Texture href=\"/T/Imp.xdb#xpointer(/Texture)\"/><Bump href=\"/T/brak.xdb#xpointer(/Texture)\"/></Material></Item></Materials></Model>", GameFixture.Old),
            ("T/Imp.xdb", "<Texture><DestName href=\"stara.dds\"/></Texture>", GameFixture.Old),
            ("T/pusty.xdb", "\0\0", GameFixture.Old));
        _game.AddArchive("data/patch.pak",
            ("T/Imp.xdb", "<Texture><DestName href=\"nowa.dds\"/></Texture>", GameFixture.New),
            ("T/nowa.dds", "x", GameFixture.New));
        _library = _game.Load().WithLinks(TestContext.Current.CancellationToken);
    }

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Users_are_found_also_through_inline_objects_and_only_once()
    {
        Assert.Equal(["Units/Imp.(Effect).xdb"], Users("T/Imp.xdb"));
        Assert.Equal(["Units/Imp.xdb"], Users("Units/Imp.(Effect).xdb"));
        Assert.Empty(Users("Units/Imp.xdb"));
    }

    [Fact]
    public void Only_the_winning_version_counts()
    {
        Assert.Equal(["T/Imp.xdb"], Users("T/nowa.dds"));
        Assert.Empty(_library.GetMissing(File("T/Imp.xdb")));
    }

    [Fact]
    public void Missing_files_are_listed_and_filtered()
    {
        Assert.Equal(["T/brak.xdb"], _library.GetMissing(File("Units/Imp.(Effect).xdb")));
        var found = _library.Find(new() { MissingLinks = true }, TestContext.Current.CancellationToken);
        Assert.Equal(["Units/Imp.(Effect).xdb"], found.Files.Select(file => file.Path));
    }

    [Fact]
    public void Type_from_the_content_wins_over_the_name()
    {
        Assert.Equal(("Model", ResourceKind.Model), (File("Units/Imp.(Effect).xdb").ObjectType, File("Units/Imp.(Effect).xdb").Kind));
        Assert.Null(File("T/pusty.xdb").ObjectType);
        var result = _library.Find(new() { ObjectType = "Texture" }, TestContext.Current.CancellationToken);
        Assert.Equal("T/Imp.xdb", Assert.Single(result.Files).Path);
        Assert.Equal(1, result.ObjectTypes["Character"]);
    }

    private ResourceFile File(string path) => _library.GetFile(path)!;

    private string[] Users(string path) => [.. _library.GetUsers(File(path)).Select(file => file.Path)];
}
