using System.Text;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

public sealed class ObjectReaderTests
{
    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Model ObjectRecordID=\"7\">\r\n\t<WindPower>1</WindPower>\r\n</Model>")]
    [InlineData("\uFEFF<Model><WindPower>1</WindPower></Model>")]
    [InlineData("śmieci <Model><!-- <A>2</A> --><WindPower>\n 1</WindPower></Model>")]
    [InlineData("<Model><WindPower>1</CosInnego></Model>")] // nazwa zamknięcia nie ma znaczenia
    [InlineData("<Model><WindPower>1")]
    public void Files_accepted_by_the_game_are_read(string xml)
    {
        var root = Read(xml);

        Assert.Equal("Model", root.Type);
        var field = Assert.Single(root.Fields);
        Assert.Equal(("WindPower", "1"), (field.Name, field.Text));
    }

    [Theory]
    [InlineData("\0\0\0\0")]
    [InlineData("zwykły tekst")]
    public void File_without_an_object_is_an_error(string xml) => Assert.Throws<InvalidDataException>(() => Read(xml));

    [Fact]
    public void Endless_nesting_is_an_error_instead_of_a_crash() =>
        Assert.Throws<InvalidDataException>(() => Read(string.Concat(Enumerable.Repeat("<a>", 100_000))));

    [Fact]
    public void Structures_arrays_and_entities_are_read()
    {
        var root = Read("<Model><Size><x>1.5</x><y>2</y></Size><Names><Item>A &amp;lt; B</Item><Item/></Names></Model>");

        Assert.Equal(["x", "y"], root.Fields[0].Fields.Select(field => field.Name));
        Assert.Equal(["A &lt; B", ""], root.Fields[1].Fields.Select(field => field.Text));
    }

    [Theory]
    [InlineData("/Textures/imp.xdb#xpointer(/Texture)", "Textures/Imp.xdb", false)]
    [InlineData("imp.dds", "Units/imp.dds", false)]
    [InlineData("Sub\\deep.xdb#xpointer(/Texture)", "Units/Sub/deep.xdb", false)]
    [InlineData("../Textures/Imp.xdb#xpointer(/Texture)", "Units/../Textures/Imp.xdb", true)] // gra nie skraca ".."
    [InlineData("/brak.xdb#xpointer(/Texture)", "brak.xdb", true)]
    [InlineData("//Textures/imp.xdb#xpointer(/Texture)", "Textures/Imp.xdb", false)] // drugi ukośnik zdejmuje otwarcie pliku
    [InlineData("///Textures/imp.xdb#xpointer(/Texture)", "//Textures/imp.xdb", true)]
    public void Links_follow_the_rules_of_the_game(string href, string path, bool missing)
    {
        var link = Read($"<Model><Texture href=\"{href}\"/></Model>").Fields[0].Link!;

        Assert.Equal((path, missing), (link.Path, link.IsMissing));
        Assert.Equal(missing, link.File is null);
    }

    [Theory]
    [InlineData("<Bump/>")]
    [InlineData("<Bump href=\"\"/>")]
    [InlineData("<ExpScene href=\"/src/arena.mb\"/>")]
    [InlineData("<ExpSrcScene href=\"/src/arena.mb\"/>")]
    [InlineData("<ExpSrcClipFolder href=\"/src/Clip/\"/>")]
    [InlineData("<SrcName href=\"/src/imp.mb\"/>")] // źródła, z którego powstał plik, gra nie czyta
    public void Empty_and_unused_links_are_not_missing(string field) => Assert.Null(Read($"<Model>{field}</Model>").Fields[0].Link);

    [Theory]
    [InlineData("0", false)]
    [InlineData("0.5", true)]
    public void Empty_volume_has_no_file_and_it_is_not_missing(string size, bool missing)
    {
        var volume = Read($"<AIGeometry><uid>735BFC92-00FD-4AE4-987E-42749C92B945</uid><AABBHalfSize><x>0</x><y>{size}</y><z>0</z></AABBHalfSize></AIGeometry>");

        Assert.Equal(missing, volume.Fields[0].Link?.IsMissing ?? false);
    }

    [Fact]
    public void Inline_object_is_read_and_can_be_pointed_at()
    {
        const string xml = """
            <Model>
              <Geometry href="#n:inline(Geometry)" id="item_1"><Geometry><uid>735BFC92-00FD-4AE4-987E-42749C92B945</uid></Geometry></Geometry>
              <Same href="#xpointer(id(ITEM_1)/Geometry)"/>
              <Lost href="#xpointer(id(item_2)/Geometry)"/>
            </Model>
            """;
        var root = Read(xml);

        var geometry = root.Fields[0].Object!;
        Assert.Equal(("Geometry", "item_1"), (geometry.Type, geometry.Id));
        Assert.Equal("bin/Geometries/735BFC92-00FD-4AE4-987E-42749C92B945", geometry.Fields[0].Link!.Path);
        Assert.False(geometry.Fields[0].Link!.IsMissing);
        Assert.Equal(("Units/Test.xdb", "ITEM_1", false),
            (root.Fields[1].Link!.Path, root.Fields[1].Link!.ObjectId, root.Fields[1].Link!.IsMissing));
        Assert.True(root.Fields[2].Link!.IsMissing);

        Assert.Equal("Geometry", Read(xml, "item_1").Type);
        Assert.Throws<InvalidDataException>(() => Read(xml, "item_2"));
    }

    private static ResourceObject Read(string xml, string? id = null)
    {
        using var game = new GameFixture();
        game.AddArchive("data/data.pak",
            ("Units/Test.xdb", xml, GameFixture.Old),
            ("Units/imp.dds", "x", GameFixture.Old),
            ("Units/Sub/deep.xdb", "x", GameFixture.Old),
            ("Textures/Imp.xdb", "x", GameFixture.Old),
            ("bin/Geometries/735BFC92-00FD-4AE4-987E-42749C92B945", "x", GameFixture.Old));
        var library = game.Load();
        return library.ReadObject(library.GetFile("units/test.XDB")!, id);
    }
}
