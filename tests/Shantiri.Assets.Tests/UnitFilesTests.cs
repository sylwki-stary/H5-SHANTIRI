using System.Buffers.Binary;
using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Kits;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ExchangeFixture;

namespace Shantiri.Assets.Tests;

/// <summary>Nowy wygląd na mapie przygody i ikona jednostki. Stworzenie ma na mapie osobny model z tymi samymi kośćmi.</summary>
public sealed class UnitFilesTests : IDisposable
{
    private const string Creature = "Units/Hero.(Creature).xdb", Visual = "Units/Hero.(Look).xdb", Monster = "Units/Hero.(Monster).xdb", Simple = "Units/Hero_LOD.(Model).xdb";
    private const string BigIcon = "Icons/big.dds", SmallIcon = "Icons/small.dds";
    private const string Bones = "00000000-0000-0000-0000-000000000009";

    private readonly ExchangeFixture _game = new();
    private readonly ModelDesigner _designer = new(new LinearAnimator());

    public UnitFilesTests()
    {
        _game.AddText(Creature, "<Creature><MonsterShared href=\"Hero.(Monster).xdb#xpointer(/AdvMapMonsterShared)\"/><Visual href=\"Hero.(Look).xdb#xpointer(/CreatureVisual)\"/></Creature>");
        _game.AddText(Visual, "<CreatureVisual><Icon/><Icon32 href=\"/Icons/small.xdb#xpointer(/Texture)\"/><Icon128 href=\"/Icons/big.xdb#xpointer(/Texture)\"/><AnimCharacter href=\"Hero.(Character).xdb#xpointer(/Character)\"/></CreatureVisual>");
        AddMonster("<Model href=\"Hero_LOD.(Model).xdb#xpointer(/Model)\"/>");
        AddSimple($"<uid>{Skeleton[^36..]}</uid>");
        // Obrazek dla dwóch jednostek, tak jak u Chłopa w grze.
        _game.AddText("Units/Barricade.(Look).xdb", "<CreatureVisual><Icon128 href=\"/Icons/big.xdb#xpointer(/Texture)\"/></CreatureVisual>");
        AddIcon("big", 128, 1);
        AddIcon("small", 32, 6);
    }

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Map_gets_the_model_from_the_battle_and_keeps_the_rest_of_its_file()
    {
        var (library, kit, workshop) = Open();
        var map = Assert.Single(workshop.FindUnits().Maps);
        Assert.Equal((Monster, KitMapFit.Fits, 1f), (map.File.Path, map.Fit, map.Scale));

        var import = workshop.Compose(kit, FindChange(kit));
        Assert.Contains(Monster, import.Files.Keys);
        Assert.Empty(import.Users.Intersect([Creature, Visual, Monster]));
        _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere);

        var (saved, look) = _game.Open(Monster);
        Assert.Equal(Read(saved, Hero).Parts.Select(part => part.Mesh.Vertices), look.Parts.Select(part => part.Mesh.Vertices));
        Assert.Equal(System.Text.Encoding.UTF8.GetString(ReadBytes(library, Monster)).Replace("Hero_LOD.(Model).xdb", "/Units/Hero.(Model).xdb"), System.Text.Encoding.UTF8.GetString(ReadBytes(saved, Monster)));

        // Plik gry zostaje taki sam, a wycofanie zdejmuje z moda także mapę.
        _game.Exchange.Restore(saved, saved.GetFile(Model)!);
        Assert.Equal(ReadBytes(library, Monster), ReadBytes(_game.Load(), Monster));
    }

    [Fact]
    public void Look_saved_again_without_the_map_gives_the_map_its_own_model_back()
    {
        var (library, kit, workshop) = Open();
        _game.Exchange.Save(workshop.Compose(kit, FindChange(kit)), _game.Mod, ImportTarget.Everywhere);

        var (_, _, again) = Open();
        // Mapa ma już model z bitwy, ale liczy się to, co jest w plikach gry.
        Assert.Equal(KitMapFit.Fits, Assert.Single(again.FindUnits().Maps).Fit);
        var import = again.Compose(kit with { IsOnMap = false }, FindChange(kit));
        Assert.DoesNotContain(Monster, import.Files.Keys);
        _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere);

        Assert.Equal(ReadBytes(library, Monster), ReadBytes(_game.Load(), Monster));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dense_model_goes_to_the_map_as_a_simple_copy(bool hasOwnModel)
    {
        const string copy = "Shantiri/Units/Hero.(Model)/Hero_mapa.(Model).xdb";
        AddMonster(hasOwnModel ? "<Model href=\"Hero_LOD.(Model).xdb#xpointer(/Model)\"/>" : "<AnimSet href=\"Hero.(AnimSet).xdb#xpointer(/AnimSet)\"/>");
        var (library, kit, workshop) = Open();
        var count = workshop.Show(kit, FindChange(kit)).Triangles;
        kit = kit with { MapLimit = count / 2 };

        var shown = workshop.ShowOnMap(kit, FindChange(kit))!;
        _game.Exchange.Save(workshop.Compose(kit, FindChange(kit)), _game.Mod, ImportTarget.Everywhere);

        var saved = _game.Load();
        Assert.Equal(copy, saved.ReadObject(saved.GetFile(Monster)!).Find("Model")!.Link!.Path);
        var simple = saved.ReadModel(saved.GetFile(copy)!, saved.ReadObject(saved.GetFile(copy)!))!;
        Assert.InRange(simple.Parts.Sum(part => part.Mesh.Indices.Length / 3), 1, count / 2);
        Assert.Equal(shown.Parts.Select(part => part.Mesh.Indices), simple.Parts.Select(part => part.Mesh.Indices));
        Assert.Equal(["Root", "Arm"], simple.Skeleton!.Bones.Select(bone => bone.Name));
        Assert.All(simple.Parts, part => Assert.NotNull(part.Material.Texture));
        // Bitwa ma nadal cały model, a wycofanie usuwa kopię.
        Assert.Equal(Read(_game.Load(), Hero).Parts.Count, simple.Parts.Count);
        _game.Exchange.Restore(saved, saved.GetFile(Model)!);
        Assert.Null(_game.Load().GetFile(copy));
        Assert.Equal(ReadBytes(library, Monster), ReadBytes(_game.Load(), Monster));

        Assert.Null(workshop.ShowOnMap(kit with { MapLimit = null }, FindChange(kit)));
        Assert.Null(workshop.ShowOnMap(kit with { MapLimit = count }, FindChange(kit)));
    }

    [Fact]
    public void Original_look_does_not_touch_the_map()
    {
        var (_, kit, workshop) = Open();
        Assert.Empty(workshop.Compose(kit, new()).Files);
    }

    [Theory]
    [InlineData("", KitMapFit.Same)]
    [InlineData("<Model/>", KitMapFit.Same)]
    [InlineData("<Model href=\"Hero.(Model).xdb#xpointer(/Model)\"/>", KitMapFit.Same)]
    [InlineData("<Model href=\"Hero_LOD.(Model).xdb#xpointer(/Model)\"/>", KitMapFit.OtherBones)]
    public void Map_without_its_own_model_or_with_other_bones_stays_as_it_is(string model, KitMapFit fit)
    {
        AddMonster(model);
        AddSimple($"<uid>{Bones}</uid>");
        _game.Game.AddLoose($"bin/Skeletons/{Bones}", GrannyWriter.WriteSkeleton(null, new("Other", [new("Wheel", -1, Place(0, 0, 0), Matrix4x4.Identity), new("Cart", 0, Place(0, 0, 1), Matrix4x4.CreateTranslation(0, 0, -1))])));

        var (_, kit, workshop) = Open();

        Assert.Equal(fit, Assert.Single(workshop.FindUnits().Maps).Fit);
        Assert.DoesNotContain(Monster, workshop.Compose(kit, FindChange(kit)).Files.Keys);
    }

    [Fact]
    public void Bigger_battle_model_says_how_much_the_unit_grows_on_the_map()
    {
        AddSimple($"<uid>{Bones}</uid>");
        _game.Game.AddLoose($"bin/Skeletons/{Bones}", GrannyWriter.WriteSkeleton(null, new("Hero", [new("Root", -1, Place(0, 0, 0), Matrix4x4.Identity), new("Arm", 0, Place(0, 0, 0.5f), Matrix4x4.CreateTranslation(0, 0, -0.5f))])));

        var map = Assert.Single(Open().Workshop.FindUnits().Maps);

        Assert.Equal(KitMapFit.Fits, map.Fit);
        Assert.Equal(2, map.Scale, 0.01f);
    }

    [Fact]
    public void Icon_replaces_every_size_and_keeps_the_layout_of_the_file()
    {
        var (library, kit, workshop) = Open();
        var icons = workshop.FindUnits().Icons;
        Assert.Equal([(SmallIcon, 32), (BigIcon, 128)], icons.Select(icon => (icon.File.Path, icon.Image.Width)));
        Assert.Equal(["Units/Barricade.(Look).xdb"], icons[1].Users);

        var import = workshop.Compose(kit, new(), size => Paint(size, size, 10, 200, 30, 128));
        Assert.True(import.CanSave);
        Assert.Equal(["Units/Barricade.(Look).xdb"], import.Users);
        Assert.Equal([BigIcon, SmallIcon], _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere).Files);

        var saved = _game.Load();
        foreach (var path in new[] { BigIcon, SmallIcon })
        {
            var (before, after) = (ReadBytes(library, path), ReadBytes(saved, path));
            Assert.Equal(before.Length, after.Length);
            Assert.Equal(before[..128], after[..128]);
            Assert.All(DdsReader.ReadLevels(after), level => Assert.Equal([30, 200, 10, 128], level.Pixels[..4]));
        }

        _game.Exchange.Restore(saved, saved.GetFile(Model)!);
        Assert.Equal(ReadBytes(library, BigIcon), ReadBytes(_game.Load(), BigIcon));
    }

    [Fact]
    public void Units_are_unknown_until_the_links_are_read()
    {
        var library = _game.Game.Load();
        Assert.Equal(KitUnits.None, _designer.Open(library, CreateKit(library), "").FindUnits());
    }

    private (IResourceLibrary Library, ModelKit Kit, IModelWorkshop Workshop) Open()
    {
        var library = _game.Load();
        var kit = CreateKit(library);
        return (library, kit, _designer.Open(library, kit, ""));
    }

    private ModelKit CreateKit(IResourceLibrary library) => _designer.CreateKit(library, library.GetFile(Model)!, "Bohater");

    private static KitLook FindChange(ModelKit kit) => new KitLook().Choose(kit.Slots[^1].Id, KitLook.None);

    private static byte[] ReadBytes(IResourceLibrary library, string path)
    {
        var file = library.GetFile(path)!;
        return ((ResourceLibrary)library).Read(file, bytes => bytes);
    }

    private void AddMonster(string model) =>
        _game.AddText(Monster, $"<AdvMapMonsterShared ObjectRecordID=\"3\">\r\n\t{model}<AnimSet href=\"Hero.(AnimSet).xdb#xpointer(/AnimSet)\"/>\r\n\t<Nieznane>ąę</Nieznane></AdvMapMonsterShared>");

    private void AddSimple(string skeleton) => _game.AddText(Simple, $"<Model><Materials/><Skeleton href=\"#n:inline(Skeleton)\" id=\"simple\"><Skeleton>{skeleton}</Skeleton></Skeleton></Model>");

    /// <param name="levels">Ikony gry mają jeden poziom, a niektóre tekstury interfejsu więcej.</param>
    private void AddIcon(string name, int size, int levels)
    {
        var file = DdsWriter.Write(Paint(size, size, 200, 40, 40), DdsFormat.Argb8888);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(28), levels);
        var length = 128 + Enumerable.Range(0, levels).Sum(level => (size >> level) * (size >> level) * 4);
        _game.Game.AddLoose($"Icons/{name}.dds", file[..length]);
        _game.AddText($"Icons/{name}.xdb", $"<Texture><DestName href=\"{name}.dds\"/><Type>TEXTURE_2D</Type><Width>{size}</Width><Height>{size}</Height></Texture>");
    }
}
