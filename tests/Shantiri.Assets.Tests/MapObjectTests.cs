using System.Text;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Własny obiekt mapy złożony z klocków: zapis do moda i odczyt tego, co powstało.</summary>
public sealed class MapObjectTests : IDisposable
{
    private const string Sign = "MapObjects/Sign.(AdvMapSignShared).xdb", Shrub = "MapObjects/Shrub.(AdvMapStaticShared).xdb";
    private const string Own = "MapObjects/Shantiri/Zolty_drogowskaz/Zolty_drogowskaz.(AdvMapSignShared).xdb";
    private const string OwnLink = "MapObjects/_(AdvMapObjectLink)/Shantiri/Zolty_drogowskaz.(AdvMapObjectLink).xdb";

    private readonly GameFixture _game = new();

    public MapObjectTests() => _game.AddArchive("data/data.pak",
        (Sign, """
            <?xml version="1.0" encoding="UTF-8"?>
            <AdvMapSignShared ObjectRecordID="1">
            	<Model href="Look/Sign.(Model).xdb#xpointer(/Model)"/>
            	<AnimSet href="/Look/Sign.(AnimSet).xdb#xpointer(/AnimSet)"/>
            	<blockedTiles/>
            	<holeTiles><Item><x>0</x><y>0</y></Item></holeTiles>
            	<activeTiles><Item><x>0</x><y>0</y></Item></activeTiles>
            	<Nieznane>ąę &amp; reszta</Nieznane>
            	<messagesFileRef><Item href=""/><Item href="Desc.txt"/><Item href="More.txt"/></messagesFileRef>
            	<ObjectTypeFileRef href="Type.txt"/>
            </AdvMapSignShared>
            """, GameFixture.Old),
        (Shrub, """
            <AdvMapStaticShared><Model href="/Look/Shrub.(Model).xdb#xpointer(/Model)"/><AnimSet href="/Look/Shrub.(AnimSet).xdb#xpointer(/AnimSet)"/>
            <messagesFileRef/></AdvMapStaticShared>
            """, GameFixture.Old),
        ("MapObjects/Links/Sign.xdb", "<AdvMapObjectLink><Link href=\"/MapObjects/Sign.(AdvMapSignShared).xdb#xpointer(/AdvMapSignShared)\"/><IconFile>Icons\\Sign.tga</IconFile></AdvMapObjectLink>", GameFixture.Old),
        ("MapObjects/Desc.txt", "Stoi przy drodze", GameFixture.Old),
        ("MapObjects/Look/Sign.(Model).xdb", "<Model/>", GameFixture.Old),
        ("Look/Sign.(AnimSet).xdb", "<AnimSet/>", GameFixture.Old),
        ("Look/Shrub.(Model).xdb", "<Model/>", GameFixture.Old),
        ("Look/Shrub.(AnimSet).xdb", "<AnimSet/>", GameFixture.Old),
        ("Look/Free.(Model).xdb", "<Model/>", GameFixture.Old),
        ("Fx/Fire.(Effect).xdb", "<Effect/>", GameFixture.Old));

    public void Dispose() => _game.Dispose();

    [Fact]
    public void New_object_is_a_copy_of_the_template_with_other_blocks()
    {
        var library = Load();
        var design = Open(library, Sign);
        Assert.Equal(("", "Stoi przy drodze"), (design.Name, design.Description));
        var entry = new MapTile(0, 0);
        design = design with { Name = "Żółty drogowskaz" };
        design = design.SetBlock(MapObjectSlot.Model, library.GetFile("Look/Shrub.(Model).xdb")).SetBlock(MapObjectSlot.Effect, library.GetFile("Fx/Fire.(Effect).xdb"))
            .SetTile(new(-1, 2), MapTileUse.Blocked).SetTile(entry, MapTileUse.Free).SetTile(new(1, 0), MapTileUse.Entry);
        design = design.Fit(design.ReadLook(library).Use);

        var result = library.SaveMapObject(ModPath, design);

        Assert.Equal(Own, result.Path);
        Assert.Empty(result.NeededMods);
        Assert.Equal([Own, "MapObjects/Shantiri/Zolty_drogowskaz/Name.txt", OwnLink], result.Files.Keys);
        Assert.Equal("""
            <?xml version="1.0" encoding="UTF-8"?>
            <AdvMapSignShared ObjectRecordID="1">
            	<Model href="/Look/Shrub.(Model).xdb#xpointer(/Model)"/>
            	<AnimSet href="/Look/Shrub.(AnimSet).xdb#xpointer(/AnimSet)"/>
            	<blockedTiles>
            		<Item><x>-1</x><y>2</y></Item>
            	</blockedTiles>
            	<holeTiles/>
            	<activeTiles>
            		<Item><x>1</x><y>0</y></Item>
            	</activeTiles>
            	<Nieznane>ąę &amp; reszta</Nieznane>
            	<messagesFileRef>
            		<Item href="/MapObjects/Shantiri/Zolty_drogowskaz/Name.txt"/>
            		<Item href="/MapObjects/Desc.txt"/>
            		<Item href="/MapObjects/More.txt"/>
            	</messagesFileRef>
            	<ObjectTypeFileRef href="/MapObjects/Type.txt"/>
            	<Effect href="/Fx/Fire.(Effect).xdb#xpointer(/Effect)"/>
            </AdvMapSignShared>
            """.ReplaceLineEndings("\n"), Encoding.UTF8.GetString(result.Files[Own]).ReplaceLineEndings("\n"));
        Assert.Equal([0xFF, 0xFE, 0x7B, 0x01], result.Files["MapObjects/Shantiri/Zolty_drogowskaz/Name.txt"][..4]); // „Ż” w UTF-16

        // Gra czyta to samo, co widział projektant, a szablon się nie zmienił.
        library = Load();
        Assert.Empty(library.Problems);
        var saved = Open(library, Own);
        Assert.True(saved.IsOwn);
        Assert.Equal((design.Name, design.Description), (saved.Name, saved.Description));
        Assert.Equal((design.Blocked, design.Entries, design.Holes), (saved.Blocked, saved.Entries, saved.Holes), TilesAreSame);
        Assert.Equal("Look/Shrub.(Model).xdb", saved.Current.Find("Model")!.Link!.Path);
        var link = library.ReadObject(library.GetFile(OwnLink)!);
        Assert.Equal((Own, "Icons\\Sign.tga"), (link.Find("Link")!.Link!.File!.Path, link.Find("IconFile")!.Text));
        Assert.Equal("MapObjects/Look/Sign.(Model).xdb", Open(library, Sign).Current.Find("Model")!.Link!.Path);
    }

    [Fact]
    public void Saved_object_keeps_its_path_when_it_changes_its_name()
    {
        var library = Load();
        library.SaveMapObject(ModPath, Open(library, Sign) with { Name = "Żółty drogowskaz" });
        library = Load();

        // Mapa zna obiekt po ścieżce, więc nowa nazwa trafia tylko do tekstu.
        var result = library.SaveMapObject(ModPath, Open(library, Own) with { Name = "Inny", Description = "" });

        Assert.Equal([Own, "MapObjects/Shantiri/Zolty_drogowskaz/Name.txt"], result.Files.Keys);
        library = Load();
        Assert.Equal(("Inny", ""), (Open(library, Own).Name, Open(library, Own).Description));
        Assert.NotNull(library.GetFile(OwnLink));
        // Nowy obiekt o tej samej nazwie pliku zastąpiłby poprzedni.
        var error = Assert.Throws<InvalidDataException>(() => library.SaveMapObject(ModPath, Open(library, Sign) with { Name = "zolty drogowskaz" }));
        Assert.Contains(Own, error.Message);
        Assert.Throws<InvalidDataException>(() => library.CreateMapObject(Open(library, Sign)));
    }

    [Fact]
    public void Template_without_texts_gets_them()
    {
        var library = Load();

        library.SaveMapObject(ModPath, Open(library, Shrub) with { Name = "Krzak", Description = "Raz\nDwa" });

        library = Load();
        var saved = Open(library, "MapObjects/Shantiri/Krzak/Krzak.(AdvMapStaticShared).xdb");
        Assert.Equal(("Krzak", "Raz\r\nDwa"), (saved.Name, saved.Description));
    }

    [Fact]
    public void Blocks_from_another_mod_are_reported()
    {
        _game.AddArchive("UserMODs/Fires.h5u", ("Fx/New.(Effect).xdb", "<Effect/>", GameFixture.Old));
        var library = Load();
        var design = (Open(library, Sign) with { Name = "Ogień" }).SetBlock(MapObjectSlot.Effect, library.GetFile("Fx/New.(Effect).xdb"));

        Assert.Equal(["Fires.h5u"], library.SaveMapObject(ModPath, design).NeededMods);
    }

    [Fact]
    public void Restored_block_leaves_the_template_field_alone()
    {
        var library = Load();
        var design = Open(library, Sign);

        var changed = design.SetBlock(MapObjectSlot.Model, library.GetFile("Look/Free.(Model).xdb")).SetTile(new(0, 1), MapTileUse.Blocked);
        Assert.Equal(["Model", "blockedTiles"], changed.ChangedFields.Select(field => field.Name));
        var back = changed.SetBlock(MapObjectSlot.Model, library.GetFile("MapObjects/Look/Sign.(Model).xdb")).SetTile(new(0, 1), MapTileUse.Free);

        Assert.False(back.IsChanged);
        Assert.Same(design.Current.Find("Model"), back.Current.Find("Model"));
        Assert.Null(design.SetBlock(MapObjectSlot.Effect, library.GetFile("Fx/Fire.(Effect).xdb")).SetBlock(MapObjectSlot.Effect, null).Current.Find("Effect"));
    }

    [Fact]
    public void Model_from_another_object_brings_its_animations_and_ground()
    {
        var library = Load();
        var design = Open(library, Sign) with { Name = "Znak" };
        Assert.Empty(design.FindProblems(design.ReadLook(library)));

        var shrub = design.SetBlock(MapObjectSlot.Model, library.GetFile("Look/Shrub.(Model).xdb"));
        var use = shrub.ReadLook(library).Use!;
        Assert.Equal((Shrub, "Look/Shrub.(AnimSet).xdb"), (use.Source.Path, use.Animations!.Path));
        Assert.True(Assert.Single(shrub.FindProblems(shrub.ReadLook(library))).IsFit); // dziura w gruncie po drogowskazie
        shrub = shrub.Fit(use);
        Assert.Equal("Look/Shrub.(AnimSet).xdb", shrub.Current.Find("AnimSet")!.Link!.Path);
        Assert.Empty(shrub.FindProblems(shrub.ReadLook(library)));

        // Modelu, którego nikt w grze nie używa, nie ma do czego dopasować.
        var free = design.SetBlock(MapObjectSlot.Model, library.GetFile("Look/Free.(Model).xdb"));
        Assert.Null(free.ReadLook(library).Use);
        free = free.Fit(null);
        Assert.Null(free.Current.Find("AnimSet")!.Link);
        Assert.Empty(free.Holes);

        // Powrót do modelu z szablonu przywraca też jego animacje.
        Assert.False((free.SetBlock(MapObjectSlot.Model, library.GetFile("MapObjects/Look/Sign.(Model).xdb")).Fit(null) with { Name = "" }).IsChanged);
    }

    [Fact]
    public void Tiles_come_from_the_game_object_with_the_same_model()
    {
        var library = Load();
        var design = Open(library, Sign);
        var use = new ModelUse(library.GetFile(Shrub)!, null, []) { Blocked = [new(0, 0), new(1, 0)] };

        // Ozdoba nie ma wejścia, więc zostaje to z szablonu, o ile nie stoi na polu zajętym.
        var taken = design.SetTile(new(0, -1), MapTileUse.Entry).TakeTiles(use);
        Assert.Equal(use.Blocked, taken.Blocked);
        Assert.Equal([new(0, -1)], taken.Entries);

        taken = design.TakeTiles(use with { Entries = [new(1, 0)] });
        Assert.Equal([new(1, 0)], taken.Entries);
        Assert.Equal((MapTileUse.Blocked, MapTileUse.Entry), (taken.GetTile(new(0, 0)), taken.GetTile(new(1, 0))));
    }

    [Fact]
    public void Unsaved_changes_survive_a_new_list_of_files()
    {
        var old = Load();
        var design = Open(old, Sign).SetBlock(MapObjectSlot.Model, old.GetFile("Look/Shrub.(Model).xdb")).SetTile(new(2, 0), MapTileUse.Blocked) with { Name = "Znak" };

        var library = Load();
        var moved = design.MoveTo(Open(library, Sign), library);
        Assert.Equal("Znak", moved.Name);
        Assert.Equal(design.Blocked, moved.Blocked);
        Assert.Same(library.GetFile("Look/Shrub.(Model).xdb"), moved.Current.Find("Model")!.Link!.File);
        Assert.Equal(design.ChangedFields.Select(field => field.Name), moved.ChangedFields.Select(field => field.Name));
    }

    [Fact]
    public void Object_must_have_a_name_and_a_way_in()
    {
        var library = Load();
        var design = Open(library, Sign);
        Assert.True(Assert.Single(design.FindProblems(null)).IsBlocking);

        design = design with { Name = "Znak" };
        Assert.True(Assert.Single(design.SetTile(new(0, 0), MapTileUse.Blocked).FindProblems(null)).IsBlocking);
        for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                if ((x, y) != (0, 0))
                    design = design.SetTile(new(x, y), MapTileUse.Blocked);
        Assert.False(Assert.Single(design.FindProblems(null)).IsBlocking);
        Assert.Empty(design.SetTile(new(1, 1), MapTileUse.Free).FindProblems(null));
        // Ozdoba od początku nie ma wejścia.
        Assert.Empty((Open(library, Shrub) with { Name = "Krzak" }).FindProblems(null));
    }

    [Fact]
    public void Other_objects_are_not_templates()
    {
        _game.AddArchive("data/more.pak", ("Hero.xdb", "<AdvMapHeroShared/>", GameFixture.Old));
        var library = Load();

        Assert.Throws<InvalidDataException>(() => Open(library, "Hero.xdb"));
    }

    private string ModPath => Path.Combine(_game.Path, "UserMODs", "Test.h5u");

    private IResourceLibrary Load() => _game.Load().WithLinks(TestContext.Current.CancellationToken);

    private static MapObjectDesign Open(IResourceLibrary library, string path) => MapObjectDesign.Open(library, library.GetFile(path)!);

    private static bool TilesAreSame((IReadOnlyList<MapTile>, IReadOnlyList<MapTile>, IReadOnlyList<MapTile>) a, (IReadOnlyList<MapTile>, IReadOnlyList<MapTile>, IReadOnlyList<MapTile>) b) =>
        a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2) && a.Item3.SequenceEqual(b.Item3);
}
