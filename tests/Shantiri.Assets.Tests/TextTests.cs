using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Teksty, szukanie w nich i kopie plików na dysku.</summary>
public sealed class TextTests : IDisposable
{
    private readonly GameFixture _game = new();
    private readonly string _target = Directory.CreateTempSubdirectory("shantiri-copy-").FullName;

    public void Dispose()
    {
        _game.Dispose();
        Directory.Delete(_target, recursive: true);
    }

    [Theory]
    [InlineData("utf-16", true)]
    [InlineData("utf-16BE", true)]
    [InlineData("utf-8", true)]
    [InlineData("utf-8", false)]
    public void Text_is_read_in_its_encoding(string name, bool hasMark)
    {
        var encoding = Encoding.GetEncoding(name);

        Assert.Equal("Archanioł żółty", TextDecoder.Read([.. hasMark ? encoding.GetPreamble() : [], .. encoding.GetBytes("Archanioł żółty")]).Text);
    }

    [Fact]
    public void Text_without_a_mark_is_recognized_by_its_content()
    {
        Assert.Equal("Imp", TextDecoder.Read(Encoding.Unicode.GetBytes("Imp")).Text);
        Assert.Equal("", TextDecoder.Read([]).Text);
        Assert.Equal("strona kodowa systemu", TextDecoder.Read([0x41, 0xB3]).Encoding); // samo B3 nie jest poprawnym UTF-8
    }

    [Fact]
    public void Text_that_the_game_cannot_read_has_a_warning()
    {
        _game.AddLoose("a.txt", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Imp")]);
        _game.AddLoose("b.txt", Encoding.UTF8.GetBytes("Imp"));
        _game.AddLoose("c.lua", Encoding.UTF8.GetBytes("Imp"));
        var library = _game.Load();

        Assert.Equal([("Imp", false), ("Imp", true), ("Imp", false)], new[] { "a.txt", "b.txt", "c.lua" }.Select(path => (TextContent)library.ReadContent(library.GetFile(path)!)!)
            .Select(text => (text.Text, text.Problem is not null)));
    }

    [Fact]
    public void Texts_scripts_and_objects_show_their_content()
    {
        AddFiles();
        var library = _game.Load();

        Assert.Equal(["Zielony smok", "print('imp')", "<Creature/>", "stary"],
            new[] { "Text/a.txt", "scripts/b.lua", "c.xdb", "Text/deep/d.txt" }.Select(path => ((TextContent)library.ReadContent(library.GetFile(path)!)!).Text));
    }

    [Fact]
    public void Words_are_found_in_texts_only_when_asked()
    {
        AddFiles();
        var library = _game.Load();

        Assert.Empty(Search("zielony"));
        Assert.Equal(["Text/a.txt"], Search("ZIELONY", inTexts: true));
        Assert.Equal(["Text/a.txt"], Search("a.txt smok", inTexts: true));
        Assert.Empty(Search("smok imp", inTexts: true));
        Assert.Equal(["scripts/b.lua"], library.WithLinks(TestContext.Current.CancellationToken).Find(new() { Text = "imp", InTexts = true }, TestContext.Current.CancellationToken).Files.Select(file => file.Path));

        IEnumerable<string> Search(string text, bool inTexts = false) =>
            library.Find(new() { Text = text, InTexts = inTexts }, TestContext.Current.CancellationToken).Files.Select(file => file.Path);
    }

    [Fact]
    public void Folder_copy_has_the_chosen_versions_and_dates_and_replaces_nothing()
    {
        AddFiles();
        _game.AddArchive("UserMODs/mod.h5u", ("Text/a.txt", "Czerwony smok", GameFixture.New));
        var library = _game.Load();
        Directory.CreateDirectory(Path.Combine(_target, "Text"));

        var whole = library.SaveCopies(null, "Text", _target, cancellation: TestContext.Current.CancellationToken);
        var archive = library.SaveCopies(library.Sources.Single(source => source.Kind == ResourceSourceKind.Archive), "Text", _target, cancellation: TestContext.Current.CancellationToken);

        Assert.Equal((Path.Combine(_target, "Text (2)"), 2, 2), (whole.Folder, whole.Saved, whole.Count));
        Assert.Empty(whole.Problems);
        Assert.Equal("Czerwony smok", File.ReadAllText(Path.Combine(whole.Folder, "a.txt")));
        Assert.Equal(GameFixture.New, File.GetLastWriteTime(Path.Combine(whole.Folder, "a.txt")));
        Assert.Equal("stary", File.ReadAllText(Path.Combine(whole.Folder, "deep", "d.txt")));
        Assert.Equal("Zielony smok", File.ReadAllText(Path.Combine(archive.Folder, "a.txt")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_target, "Text")));
    }

    [Fact]
    public void Folder_copy_never_leaves_the_chosen_folder()
    {
        _game.AddArchive("data/data.pak", ("Text/../../evil.txt", "x", GameFixture.Old), ("Text/good.txt", "y", GameFixture.Old));
        var inside = Directory.CreateDirectory(Path.Combine(_target, "a", "b")).FullName;

        var summary = _game.Load().SaveCopies(null, "Text", inside, cancellation: TestContext.Current.CancellationToken);

        Assert.True(File.Exists(Path.Combine(inside, "Text", "good.txt")));
        Assert.Empty(Directory.EnumerateFiles(_target, "evil.txt", SearchOption.AllDirectories));
        Assert.Equal(summary.Count - summary.Saved, summary.Problems.Count);
    }

    [Fact]
    public void Single_copy_takes_any_version()
    {
        AddFiles();
        _game.AddArchive("UserMODs/mod.h5u", ("Text/a.txt", "Czerwony smok", GameFixture.New));
        var library = _game.Load();
        var file = library.GetFile("Text/a.txt")!;
        var path = Path.Combine(_target, "a.txt");

        library.SaveCopy(file, file.Versions[1], path);

        Assert.Equal(("Zielony smok", GameFixture.Old), (File.ReadAllText(path), File.GetLastWriteTime(path)));
    }

    private void AddFiles() => _game.AddArchive("data/data.pak", ("Text/a.txt", "Zielony smok", GameFixture.Old), ("Text/deep/d.txt", "stary", GameFixture.Old),
        ("scripts/b.lua", "print('imp')", GameFixture.Old), ("c.xdb", "<Creature/>", GameFixture.Old));
}
