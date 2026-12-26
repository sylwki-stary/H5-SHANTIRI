using System.IO.Compression;
using System.Text;
using Xunit;

namespace Shantiri.Core.Tests;

/// <summary>Komplety elementów biblioteki i paczki, którymi się je przenosi.</summary>
public sealed class LibraryPackTests : IDisposable
{
    private const string SetsFile = "komplety.json";

    private readonly TemporaryFolder _folder = new();
    private readonly PartLibrary _library, _other;

    public LibraryPackTests() => (_library, _other) = (new(Path.Combine(_folder.Path, "Library")), new(Path.Combine(_folder.Path, "Other")));

    public void Dispose() => _folder.Dispose();

    private string Pack => Path.Combine(_folder.Path, "Moja" + PartLibrary.PackExtension);

    [Fact]
    public void Set_comes_back_from_the_disk_and_the_same_name_replaces_it()
    {
        var (helmet, sword) = (Add("Hełm"), Add("Miecz"));
        var set = _library.SaveSet(" Straż ", [new(helmet.Id, ["head"]), new(sword.Id)]);
        Assert.Equal(set.Id, _library.SaveSet("straż", [new(sword.Id), new(helmet.Id, ["head", "torso"])]).Id);

        var loaded = Load(_library);
        var known = Assert.Single(loaded.Sets);
        Assert.Equal((set.Id, "straż"), (known.Id, known.Name));
        Assert.True(known.HasSame([new(helmet.Id, ["torso", "head"]), new(sword.Id)]));
        Assert.False(known.HasSame([new(helmet.Id), new(sword.Id)]));
        // Plik kompletów nie jest etykietą żadnego elementu.
        Assert.Equal(2, loaded.Items.Count);
    }

    [Fact]
    public void Set_has_its_own_name_and_forgets_removed_items()
    {
        var (helmet, sword) = (Add("Hełm"), Add("Miecz"));
        var (both, one) = (_library.SaveSet("Straż", [new(helmet.Id), new(sword.Id)]), _library.SaveSet("Głowa", [new(helmet.Id)]));

        Assert.False(_library.RenameSet(one.Id, "STRAŻ"));
        Assert.False(_library.RenameSet(one.Id, " "));
        Assert.True(_library.RenameSet(one.Id, "Czapka"));
        Assert.Equal(["Czapka", "Straż"], _library.Sets.Select(set => set.Name));

        _library.Remove(helmet);
        Assert.Equal(sword.Id, Assert.Single(Assert.Single(_library.Sets).Items).Item);
        _library.RemoveSet(both.Id);
        Assert.Empty(Load(_library).Sets);
        Assert.Single(_library.Items);
    }

    [Fact]
    public void Unreadable_sets_are_kept_aside()
    {
        var item = Add("Hełm");
        var path = Path.Combine(_library.Folder, SetsFile);
        File.WriteAllText(path, "[{ to nie to");

        Assert.Contains(SetsFile, Assert.Single(_library.Load()));
        _library.SaveSet("Straż", [new(item.Id)]);
        Assert.Equal("[{ to nie to", File.ReadAllText(path + ".uszkodzone"));
        Assert.Single(Load(_library).Sets);
    }

    [Fact]
    public void Pack_carries_files_labels_and_whole_sets()
    {
        var (helmet, sword, shield) = (Add("Hełm"), Add("Miecz"), Add("Tarcza"));
        _library.Save(helmet with { Kind = LibraryKind.Headwear, Units = ["Footman"], Faction = "Przystań", Tags = ["zimowe"], IsFavorite = true, Finish = new(Gloss: 0.5f) });
        var kept = _library.SaveSet("Straż", [new(helmet.Id), new(sword.Id, ["weapon"])]);
        _library.SaveSet("Z tarczą", [new(helmet.Id), new(shield.Id)]);

        Assert.Equal(1, _library.WritePack(Pack, [Find(helmet), Find(sword)]));
        var result = _other.ReadPack(Pack);

        Assert.Equal([helmet.Id, sword.Id], result.Added);
        Assert.Equal((0, 0, 0, "Straż"), (result.Known.Count, result.Changed, result.Problems.Count, Assert.Single(result.Sets)));
        var loaded = Load(_other);
        var read = loaded.Items.Single(item => item.Id == helmet.Id);
        Assert.Equal(("Hełm", LibraryKind.Headwear, "Przystań", true, new KitFinish(Gloss: 0.5f)), (read.Name, read.Kind, read.Faction, read.IsFavorite, read.Finish));
        Assert.Equal(["Footman", "zimowe"], [.. read.Units!, .. read.Tags]);
        Assert.Equal(File.ReadAllBytes(_library.GetPath(Find(helmet))), File.ReadAllBytes(loaded.GetPath(read)));
        Assert.True(Assert.Single(loaded.Sets).HasSame(kept.Items));
        // Rodzaj wybrany przez autora paczki nie zmienia się po odczycie pliku.
        loaded.SetFacts(sword.Id, new(1, [], [], 1, 1, 1, LibraryKind.Shield), "1");
        Assert.Equal(sword.Kind, loaded.Items.Single(item => item.Id == sword.Id).Kind);

        // Druga próba niczego nie dokłada.
        result = _other.ReadPack(Pack);
        Assert.Equal((0, 2, 0), (result.Added.Count, result.Known.Count, result.Sets.Count));
        Assert.Empty(Directory.EnumerateDirectories(Path.GetTempPath(), "SHANTIRI-paczka-*"));
    }

    [Fact]
    public void Other_version_from_a_pack_stands_beside_the_known_one()
    {
        var helmet = Add("Hełm");
        _library.SaveSet("Straż", [new(helmet.Id)]);
        _library.WritePack(Pack, [helmet]);
        _library.Replace(helmet, Write("nowy.glb", "glTF nowy hełm"));

        var result = _library.ReadPack(Pack);
        Assert.Equal((1, 1), (result.Added.Count, result.Changed));
        Assert.NotEqual(helmet.Id, result.Added[0]);
        Assert.Equal("glTF nowy hełm", File.ReadAllText(_library.GetPath(Find(helmet))));
        Assert.Equal("glTF Hełm", File.ReadAllText(_library.GetPath(_library.Items.Single(item => item.Id == result.Added[0]))));
        // Komplet z paczki pokazuje swoją wersję, a dotychczasowy zostaje.
        Assert.Equal(["Straż", "Straż 2"], _library.Sets.Select(set => set.Name));
        Assert.Equal([helmet.Id, result.Added[0]], _library.Sets.Select(set => set.Items[0].Item));
    }

    [Fact]
    public void Foreign_file_is_refused_and_a_damaged_item_does_not_stop_the_rest()
    {
        Assert.Throws<InvalidDataException>(() => _other.ReadPack(Write("zwykly.biblioteka", "nic")));
        Create(("inny.txt", "tekst"));
        Assert.Contains("nie jest paczka", Assert.Throws<InvalidDataException>(() => _other.ReadPack(Pack)).Message);
        Create(("biblioteka.json", "{ zepsute"));
        Assert.Contains("uszkodzony", Assert.Throws<InvalidDataException>(() => _other.ReadPack(Pack)).Message);

        Create(("../../poza.glb", "glTF dobry"), ("pliki/2.glb", "MZ program"), ("biblioteka.json", """
            { "Version": 1, "Sets": [ { "Id": "a", "Name": "Para", "Items": [ { "Item": "1" }, { "Item": "2" } ] } ], "Items": [
              { "File": "../../poza.glb", "Item": { "Id": "1", "Name": "../../Dobry" } },
              { "File": "pliki/2.glb", "Item": { "Id": "2", "Name": "Program" } },
              { "File": "pliki/3.glb", "Item": { "Id": "3", "Name": "Brak" } } ] }
            """));
        var result = _other.ReadPack(Pack);
        Assert.Equal(["1"], result.Added);
        Assert.Equal(["Program", "Brak"], result.Problems.Select(problem => problem.Split(':')[0]));
        Assert.Equal("1", Assert.Single(Assert.Single(_other.Sets).Items).Item);
        // Wszystko leży w folderze biblioteki, cokolwiek paczka mówi o ścieżkach.
        Assert.Equal(_other.Folder, Path.GetDirectoryName(Path.GetFullPath(_other.GetPath(Assert.Single(_other.Items)))));
    }

    [Theory]
    [InlineData("head", "Głowa", null, "Głowa 2", LibraryKind.Head)]
    [InlineData("arm-left", "Lewa ręka", null, "Naramiennik", LibraryKind.Arms)]
    [InlineData("m1", "Tarcza", null, "Nowa", LibraryKind.Shield)]
    [InlineData("m2", "Sztandar", null, "Nowy", LibraryKind.Other)]
    [InlineData(null, "", "head", "Pióra", LibraryKind.Headwear)]
    [InlineData(null, "", "back", "Miecz na plecach", LibraryKind.Weapon)]
    [InlineData(null, "", null, "Coś", LibraryKind.Ornament)]
    public void Kind_of_a_part_comes_from_its_place(string? slot, string title, string? group, string name, string kind) =>
        Assert.Equal(kind, LibraryKind.FromPart(slot is null ? null : new(slot, title), group, name));

    private LibraryItem Add(string name) => _library.Add(Write($"{name}.glb", $"glTF {name}"), null, out _);

    private LibraryItem Find(LibraryItem item) => _library.Items.Single(known => known.Id == item.Id);

    private static PartLibrary Load(PartLibrary library)
    {
        var loaded = new PartLibrary(library.Folder);
        Assert.Empty(loaded.Load());
        return loaded;
    }

    private void Create(params (string Name, string Content)[] files)
    {
        using var archive = new ZipArchive(File.Create(Pack), ZipArchiveMode.Create);
        foreach (var (name, content) in files)
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(Encoding.UTF8.GetBytes(content));
        }
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_folder.Path, name);
        File.WriteAllText(path, content);
        return path;
    }
}
