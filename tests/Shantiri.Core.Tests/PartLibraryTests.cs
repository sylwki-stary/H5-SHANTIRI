using Xunit;

namespace Shantiri.Core.Tests;

/// <summary>Biblioteka części: folder z plikami .glb i etykietami obok nich.</summary>
public sealed class PartLibraryTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly PartLibrary _library;

    public PartLibraryTests() => _library = new(Path.Combine(_folder.Path, "Library"));

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void File_is_copied_and_the_same_one_is_not_added_twice()
    {
        var source = Write("Stalowy_miecz.glb", "miecz");
        var item = _library.Add(source, "Bronie", out var isNew);
        var again = _library.Add(Write("Kopia.glb", "miecz"), null, out var isNewAgain);
        var other = _library.Add(Write("Inny/Stalowy_miecz.glb", "topór"), null, out _);

        Assert.Equal((true, false), (isNew, isNewAgain));
        Assert.Equal(item.Id, again.Id);
        Assert.Equal(("Stalowy miecz", "Stalowy_miecz 2.glb"), (item.Name, other.File));
        Assert.Equal(["Bronie"], item.Tags);
        Assert.Equal("miecz", File.ReadAllText(source));
        Assert.Equal("topór", File.ReadAllText(_library.GetPath(other)));
    }

    [Fact]
    public void Labels_come_back_from_the_disk()
    {
        var item = _library.Add(Write("Hełm.glb", "hełm"), null, out _);
        _library.SetFacts(item.Id, CreateFacts(LibraryKind.Headwear), PartLibrary.FindStamp(_library.GetPath(item)));
        _library.Save(_library.Items[0] with { Name = "Hełm z piórem", Units = ["Peasant", "Militiaman"], Faction = "Przystań", IsFavorite = true });

        var library = new PartLibrary(_library.Folder);
        Assert.Empty(library.Load());
        var loaded = Assert.Single(library.Items);
        Assert.Equal((item.Id, "Hełm z piórem", LibraryKind.Headwear, "Przystań", true, "Hełm.glb"), (loaded.Id, loaded.Name, loaded.Kind, loaded.Faction, loaded.IsFavorite, loaded.File));
        Assert.Equal(["Peasant", "Militiaman"], loaded.Units!);
        Assert.Equal(new LibraryBone("Head", -1, 0, 0, 1.5f), Assert.Single(loaded.Facts!.Bones));
    }

    [Fact]
    public void Changed_file_is_read_again_but_labels_stay()
    {
        var item = _library.Add(Write("Hełm.glb", "hełm"), null, out _);
        _library.SetFacts(item.Id, CreateFacts(LibraryKind.Headwear), PartLibrary.FindStamp(_library.GetPath(item)));
        _library.Save(_library.Items[0] with { Kind = LibraryKind.Ornament });
        File.WriteAllText(_library.GetPath(item), "poprawiony hełm");

        _library.Load();
        Assert.Equal((null, LibraryKind.Ornament), (_library.Items[0].Facts, _library.Items[0].Kind));
        _library.SetFacts(item.Id, CreateFacts(LibraryKind.Headwear), PartLibrary.FindStamp(_library.GetPath(item)));
        Assert.Equal(LibraryKind.Ornament, _library.Items[0].Kind); // Rodzaj wybrał użytkownik.
    }

    [Fact]
    public void File_put_in_the_folder_by_hand_is_an_item_and_a_damaged_label_is_left_alone()
    {
        Write("Library/Tarcze/Puklerz.glb", "puklerz");
        Write("Library/Zepsuty.glb", "coś");
        var labels = Write("Library/Zepsuty.json", "{ to nie jest opis");

        var problem = Assert.Single(_library.Load());
        Assert.Contains("Zepsuty.glb", problem);
        Assert.Equal("Puklerz", Assert.Single(_library.Items).Name);
        Assert.Equal("{ to nie jest opis", File.ReadAllText(labels));
    }

    [Fact]
    public void Item_copied_with_its_labels_gets_its_own_mark()
    {
        var item = _library.Add(Write("Hełm.glb", "hełm"), null, out _);
        File.Copy(_library.GetPath(item), Path.Combine(_library.Folder, "Kopia.glb"));
        File.Copy(Path.Combine(_library.Folder, "Hełm.json"), Path.Combine(_library.Folder, "Kopia.json"));

        Assert.Empty(_library.Load());
        Assert.Equal(2, _library.Items.Select(known => known.Id).Distinct().Count());
    }

    [Fact]
    public void Newer_file_replaces_the_old_one_and_the_labels_stay()
    {
        var item = _library.Add(Write("Hełm.glb", "hełm"), "zimowe", out _);
        _library.SetFacts(item.Id, CreateFacts(LibraryKind.Headwear), PartLibrary.FindStamp(_library.GetPath(item)));
        var before = _library.Items[0];
        Assert.False(_library.Replace(before, Write("Taki sam.glb", "hełm")));
        Assert.Same(before, _library.Items[0]);

        // Plik jest starszy niż ten w bibliotece, a i tak ma być widać, że to inna wersja.
        var source = Write("Hełm nowy.glb", "hełm z piórem");
        File.SetLastWriteTimeUtc(source, new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(_library.Replace(before, source));
        var after = Assert.Single(_library.Items);
        Assert.Equal((item.Id, "Hełm", LibraryKind.Headwear, "Hełm.glb", null), (after.Id, after.Name, after.Kind, after.File, after.Facts));
        Assert.Equal("hełm z piórem", File.ReadAllText(_library.GetPath(after)));
        Assert.NotEqual(before.Stamp, PartLibrary.FindStamp(_library.GetPath(after)));
        Assert.True(File.GetLastWriteTimeUtc(_library.GetPath(after)).Year > 2020);
        Assert.Empty(_library.Load());
        Assert.Equal((item.Id, "zimowe"), (_library.Items[0].Id, Assert.Single(_library.Items[0].Tags)));
    }

    [Fact]
    public void Removed_item_leaves_nothing_behind_and_its_labels_do_not_come_back()
    {
        var item = _library.Add(Write("Hełm.glb", "hełm"), null, out _);
        _library.WritePicture(item.Id, "1", [1]);
        _library.WritePicture(item.Id, "2", [2]);
        Assert.False(File.Exists(_library.GetPicture(item.Id, "1")));

        _library.Remove(item);
        _library.Save(item with { Name = "Duch" });
        Assert.Empty(_library.Items);
        Assert.Empty(Directory.EnumerateFiles(_library.Folder, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("Stalowy miecz", LibraryKind.Weapon)]
    [InlineData("round_shield", LibraryKind.Shield)]
    [InlineData("Glowa_kapalin", LibraryKind.Head)]
    [InlineData("Iron-Helmet.002", LibraryKind.Headwear)]
    [InlineData("Longbow", LibraryKind.Weapon)]
    [InlineData("Elbow", null)]
    [InlineData("pas", LibraryKind.Belt)]
    [InlineData("Pasek", null)]
    [InlineData("SM_Prop_01", null)]
    public void Name_suggests_the_kind(string name, string? kind) => Assert.Equal(kind, LibraryKind.Guess(name));

    [Fact]
    public void Every_word_must_be_in_the_name_or_a_label()
    {
        var item = new LibraryItem("1", "Hełm z piórem") { Kind = LibraryKind.Headwear, Units = ["Peasant"], Tags = ["zimowe"] };

        Assert.True(item.Matches("hełm ZIMOWE"));
        Assert.True(item.Matches("nakrycie peasant"));
        Assert.True(item.Matches(""));
        Assert.False(item.Matches("hełm letnie"));
        Assert.Equal(["zimowe", "do poprawy"], LibraryItem.ReadLabels(" zimowe, do poprawy;;Zimowe "));
    }

    [Fact]
    public void Body_without_a_fitting_unit_is_not_universal_but_equipment_is()
    {
        var found = new LibraryUnits([], "");
        var head = new LibraryItem("1", "Głowa") { Kind = LibraryKind.Head }.With(found);
        var sword = new LibraryItem("2", "Miecz") { Kind = LibraryKind.Weapon }.With(found);

        Assert.Equal((false, true), (head.IsUniversal, sword.IsUniversal));
        Assert.Equal((false, true), (head.Suits("Peasant", isFitting: false), sword.Suits("Peasant", isFitting: false)));
        Assert.True(head.Suits("Peasant", isFitting: true));
        Assert.True((head with { Units = [] }).Suits("Peasant", isFitting: false)); // Tak zdecydował użytkownik.
        var own = sword with { Units = ["peasant"] };
        Assert.Equal((true, false), (own.Suits("Peasant", isFitting: false), own.Suits("Archer", isFitting: false)));
        Assert.Same(own, own.With(new(["Archer"], "Przystań")));
    }

    private static LibraryFacts CreateFacts(string kind) => new(120, ["256×256"], [new("Head", -1, 0, 0, 1.5f)], 1, 1, 0.5f, kind);

    private string Write(string name, string content)
    {
        var path = Path.Combine(_folder.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }
}
