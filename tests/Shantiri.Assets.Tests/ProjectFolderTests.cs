using System.Text;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Folder projektu na dysku: lokalne kopie, zmiany z innych programów i porządek po zapisie.</summary>
public sealed class ProjectFolderTests : IDisposable
{
    private const string Wood = "Look/Wood.dds", Gold = "Look/Gold.dds";

    private static readonly IReadOnlyDictionary<string, byte[]> Nothing = new Dictionary<string, byte[]>();

    private readonly GameFixture _game = new();
    private readonly string _disk = Directory.CreateTempSubdirectory("shantiri-projekt-").FullName;

    public ProjectFolderTests() => _game.AddArchive("data/data.pak", (Wood, "drewno", GameFixture.Old), (Gold, "zloto", GameFixture.Old));

    public void Dispose()
    {
        _game.Dispose();
        Directory.Delete(_disk, recursive: true);
    }

    [Fact]
    public void Attached_files_have_copies_and_changed_ones_come_back()
    {
        var game = _game.Load();
        var folder = Open(game);

        folder.Write(game, Nothing, [Wood, "Look/Nie ma.dds"], Set(Wood));
        Assert.Equal("drewno", Read(Wood));
        Assert.Empty(folder.Scan(game));
        Assert.True(folder.Copies.SetEquals([Wood]));

        // Inny program zapisał swoją wersję, a obok zostawił plik roboczy.
        Save(Wood, "dąb");
        Save("Look/Wood.psd", "praca");
        var changes = folder.Scan(game);
        Assert.Equal("dąb", Encoding.UTF8.GetString(Assert.Single(changes).Value!));
        Assert.Empty(folder.Scan(game));

        // Po ponownym uruchomieniu programu zmiana dalej jest zmianą, a cofnięta znika.
        folder = Open(game, out var found);
        Assert.Equal([Wood], found.Keys);
        Save(Wood, "drewno");
        Assert.Null(Assert.Single(folder.Scan(game)).Value);
        File.Delete(Locate(Wood));
        Assert.Empty(folder.Scan(game));
        Assert.Empty(folder.Copies);
    }

    [Fact]
    public void Folder_follows_the_project_but_never_loses_foreign_changes()
    {
        var game = _game.Load();
        var folder = Open(game);
        var changed = new Dictionary<string, byte[]> { [Wood] = "dąb"u8.ToArray(), ["Shantiri/Nowe/a/a.dds"] = "nowe"u8.ToArray() };

        folder.Write(game, changed, [Wood, Gold], Set(Wood, Gold, "Shantiri/Nowe/a/a.dds"));
        Assert.Equal(("dąb", "zloto", "nowe"), (Read(Wood), Read(Gold), Read("Shantiri/Nowe/a/a.dds")));

        // Cofnięcie przywraca kopię z gry, a nowy plik i niepotrzebna kopia znikają razem z pustymi folderami.
        folder.Write(game, Nothing, [], Set(Wood));
        Assert.Equal("drewno", Read(Wood));
        Assert.False(File.Exists(Locate(Gold)));
        Assert.False(Directory.Exists(Locate("Shantiri")));

        Save(Wood, "z innego programu");
        folder.Write(game, changed, [], Set());
        Assert.Equal("z innego programu", Read(Wood));
        Assert.Equal("z innego programu", Encoding.UTF8.GetString(folder.Scan(game)[Wood]!));
        Assert.Throws<InvalidDataException>(() => folder.Write(game, new Dictionary<string, byte[]> { ["../poza.dds"] = [] }, [], Set()));
    }

    [Fact]
    public void Untouched_copy_follows_the_game()
    {
        var game = _game.Load();
        Open(game).Write(game, Nothing, [Wood], Set(Wood));

        _game.AddArchive("UserMODs/Nowe.h5u", (Wood, "sosna", GameFixture.New));
        game = _game.Load();

        // Bez spisu kopii wyglądałoby to jak zmiana użytkownika.
        Open(game, out var changes);
        Assert.Empty(changes);
        Assert.Equal("sosna", Read(Wood));
    }

    [Fact]
    public void Saved_files_move_and_unused_ones_step_aside()
    {
        var game = _game.Load();
        var folder = Open(game);
        folder.Write(game, new Dictionary<string, byte[]> { [Wood] = "dąb"u8.ToArray(), [Gold] = "miedź"u8.ToArray() }, [], Set(Wood, Gold));

        folder.Settle(new("a.xdb", new Dictionary<string, byte[]> { ["MapObjects/Shantiri/A/Wood.dds"] = "dąb"u8.ToArray() }, [])
        {
            Moves = new Dictionary<string, string> { [Wood] = "MapObjects/Shantiri/A/Wood.dds" },
        });

        Assert.True(folder.Copies.SetEquals(["MapObjects/Shantiri/A/Wood.dds"]));
        Assert.False(File.Exists(Locate(Wood)));
        Assert.Equal("miedź", Read($"{ProjectFolder.UnusedFolder}/{Gold}"));
        Assert.Empty(folder.Scan(game));

        folder.Delete();
        Assert.False(Directory.Exists(Path.Combine(_disk, "Projekt")));
    }

    [Fact]
    public void Folder_is_named_after_the_project()
    {
        var session = new CoreSession([], new SettingsStore(_disk));
        session.Projects = session.Projects.Add("Studnia: nowa?", "AdvMapSignShared", null);
        var id = session.Projects.CurrentId!;

        var folder = session.GetProjectFolder(id)!;
        Assert.Equal(Path.Combine(_disk, "Projects", "Studnia_ nowa_"), folder.Path);
        Directory.CreateDirectory(folder.Path);
        session.Projects = session.Projects.Update(id, project => project with { Name = "Kuźnia" });
        Assert.Same(folder, session.GetProjectFolder(id));
        Assert.True(Directory.Exists(Path.Combine(_disk, "Projects", "Kuźnia")));

        // Inna nazwa projektu może dać tę samą nazwę folderu.
        session.Projects = session.Projects.Add("Kuźnia.", "AdvMapSignShared", null);
        Assert.Equal("Kuźnia 2", Path.GetFileName(session.GetProjectFolder(session.Projects.CurrentId!)!.Path));
        session.Projects = session.Projects.Add("con", "AdvMapSignShared", null);
        Assert.Equal("con_", Path.GetFileName(session.GetProjectFolder(session.Projects.CurrentId!)!.Path));
    }

    private ProjectFolder Open(IResourceLibrary game) => Open(game, out _);

    private ProjectFolder Open(IResourceLibrary game, out IReadOnlyDictionary<string, byte[]?> changes)
    {
        var folder = new ProjectFolder(Path.Combine(_disk, "Projekt"));
        changes = folder.Scan(game);
        return folder;
    }

    private string Locate(string path) => Path.Combine(_disk, "Projekt", path);

    private string Read(string path) => File.ReadAllText(Locate(path));

    private void Save(string path, string content) => File.WriteAllText(Locate(path), content);

    private static HashSet<string> Set(params string[] paths) => new(paths, StringComparer.OrdinalIgnoreCase);
}
