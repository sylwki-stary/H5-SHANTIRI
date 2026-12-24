using Shantiri.Assets.Content;
using Shantiri.Assets.Files;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Obiekty, które nie są modelami, ale mają wygląd: stworzenia i obiekty mapy otwarte osobno.</summary>
public sealed class LookTests : IDisposable
{
    private readonly GameFixture _game = new();

    public LookTests()
    {
        ModelTests.AddTriangle(_game);
        foreach (var name in new[] { "unit", "red", "peasant" })
            AddText($"{name}.xdb", "<Model><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("idle.xdb", "<BasicSkelAnim><uid>00000000-0000-0000-0000-000000000002</uid></BasicSkelAnim>");
        _game.AddLoose("bin/Animations/00000000-0000-0000-0000-000000000002", new ContentTests.GrannyFile().Int(0x4C, 1).Link(0x50, 0x100).Link(0x100, 0x110)
            .Text(0x110, 0x180, "stand").Float(0x114, 1).Float(0x118, 0.04f).ToArray());
        AddText("set.xdb", "<AnimSet><animations><Item><Kind>idle00</Kind><Anim href=\"/idle.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        AddText("light.xdb", "<AnimLight><uid>00000000-0000-0000-0000-000000000004</uid></AnimLight>");
        _game.AddLoose("bin/Lights/00000000-0000-0000-0000-000000000004", EffectTests.CreateLight());
        AddText("effect.xdb", """
            <Effect><Lights><Item href="#n:inline(LightInstance)" id="c"><LightInstance><Light href="/light.xdb#xpointer(/AnimLight)"/><GlueToBone>1</GlueToBone></LightInstance></Item></Lights></Effect>
            """);
        AddText("empty.xdb", "<Model><Geometry href=\"/nothing.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("nothing.xdb", "<Geometry><NumMeshes>0</NumMeshes></Geometry>");
        AddText("character.xdb", $"<Character>{Model("unit")}<ColourModels><Item/><Item href=\"/red.xdb#xpointer(/Model)\"/></ColourModels><ArenaAnimSet href=\"/set.xdb#xpointer(/AnimSet)\"/></Character>");
        AddText("visual.xdb", "<CreatureVisual><AnimCharacter href=\"/character.xdb#xpointer(/Character)\"/></CreatureVisual>");
    }

    public void Dispose() => _game.Dispose();

    [Theory]
    [InlineData("<Creature><MonsterShared/><Visual href=\"/visual.xdb#xpointer(/CreatureVisual)\"/></Creature>")]
    [InlineData("<CreatureVisual><AnimCharacter href=\"/character.xdb#xpointer(/Character)\"/></CreatureVisual>")]
    [InlineData("<AdvMapHeroShared><Model href=\"/peasant.xdb#xpointer(/Model)\"/><HeroCharacterAdventure href=\"/character.xdb#xpointer(/Character)\"/></AdvMapHeroShared>")]
    public void Creature_and_hero_look_like_their_character(string source)
    {
        AddText("object.xdb", source);

        var (model, animations, _) = Open("object.xdb");

        Assert.Equal("unit.xdb", model!.Name);
        Assert.Equal([("idle00", "Arena")], animations.Select(animation => (animation.Name, animation.Source)));
    }

    [Fact]
    public void Creature_without_a_character_looks_like_on_the_map()
    {
        AddText("object.xdb", "<Creature><MonsterShared href=\"/monster.xdb#xpointer(/AdvMapMonsterShared)\"/><Visual/></Creature>");
        AddText("monster.xdb", $"<AdvMapMonsterShared>{Model("peasant")}</AdvMapMonsterShared>");

        Assert.Equal("peasant.xdb", Open("object.xdb").Model!.Name);
    }

    [Fact]
    public void Town_and_stand_show_their_first_look()
    {
        AddText("town.xdb", "<AdvMapTownShared><Exterior href=\"/exterior.xdb#xpointer(/TownExterior)\"/></AdvMapTownShared>");
        AddText("exterior.xdb", $"<TownExterior><upgrades><Item>{Model("unit")}</Item><Item>{Model("red")}</Item></upgrades></TownExterior>");
        AddText("stand.xdb", $"<AdvMapStandShared><States><Item>{Model("red")}</Item><Item>{Model("unit")}</Item></States></AdvMapStandShared>");

        Assert.Equal(["unit.xdb", "red.xdb"], new[] { "town.xdb", "stand.xdb" }.Select(path => Open(path).Model!.Name));
    }

    [Fact]
    public void Character_and_hero_have_a_look_for_every_player()
    {
        AddText("blue.xdb", "<Model><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("hero.xdb", "<AdvMapHeroShared><HeroCharacterAdventure href=\"/knight.xdb#xpointer(/Character)\"/></AdvMapHeroShared>");
        AddText("knight.xdb", $"<Character>{Model("unit")}<ColourModels><Item href=\"/peasant.xdb#xpointer(/Model)\"/><Item href=\"/red.xdb#xpointer(/Model)\"/><Item/><Item href=\"/blue.xdb#xpointer(/Model)\"/></ColourModels>"
            + "<ArenaAnimSet href=\"/set.xdb#xpointer(/AnimSet)\"/></Character>");

        Assert.Equal([("Bez gracza: peasant", "peasant.xdb"), ("Gracz 1: red", "red.xdb"), ("Gracz 3: blue", "blue.xdb")], ReadVariants("hero.xdb"));
        Assert.Equal([("Bez koloru gracza", "unit.xdb"), ("Gracz 1: red", "red.xdb"), ("Gracz 3: blue", "blue.xdb")], ReadVariants("knight.xdb"));
        var library = _game.Load();
        var file = library.GetFile("hero.xdb")!;
        Assert.All(library.FindVariants(library.ReadObject(file)), look => Assert.Equal("idle00", Assert.Single(library.FindAnimations(file, look.Source)).Name));
    }

    [Fact]
    public void Town_and_stand_have_a_look_for_every_stage()
    {
        AddText("town.xdb", "<AdvMapTownShared><Exterior href=\"/exterior.xdb#xpointer(/TownExterior)\"/></AdvMapTownShared>");
        AddText("exterior.xdb", $"<TownExterior><upgrades><Item>{Model("unit")}</Item><Item/><Item/><Item/><Item>{Model("red")}</Item><Item/><Item/><Item/><Item/><Item>{Model("empty")}{Effect}</Item></upgrades></TownExterior>");
        AddText("stand.xdb", $"<AdvMapStandShared><States><Item>{Model("red")}</Item><Item>{Model("unit")}</Item></States></AdvMapStandShared>");
        AddText("mono.xdb", $"<AdvMapStandShared><States><Item>{Model("red")}</Item></States></AdvMapStandShared>");

        Assert.Equal([("Miasto bez murów", "unit.xdb"), ("Gildia magów, fort albo cytadela", "red.xdb"), ("Ratusz poziomu 4", "town.xdb")], ReadVariants("town.xdb"));
        Assert.Equal([("Stan 1: red", "red.xdb"), ("Stan 2: unit", "unit.xdb")], ReadVariants("stand.xdb"));
        Assert.Empty(ReadVariants("mono.xdb"));
    }

    [Fact]
    public void Map_object_may_have_an_owner()
    {
        AddText("mine.xdb", $"<AdvMapMineShared>{Model("unit")}<Effect/><EffectWhenOwned href=\"/effect.xdb#xpointer(/Effect)\"/></AdvMapMineShared>");
        AddText("same.xdb", $"<AdvMapMineShared>{Model("unit")}{Effect}<EffectWhenOwned href=\"/effect.xdb#xpointer(/Effect)\"/></AdvMapMineShared>");
        var library = _game.Load();
        var file = library.GetFile("mine.xdb")!;

        var looks = library.FindVariants(library.ReadObject(file));

        Assert.Equal(["Bez właściciela", "Z właścicielem"], looks.Select(look => look.Name));
        Assert.Equal([0, 1], looks.Select(look => library.FindAnimations(file, look.Source).Count));
        Assert.Empty(ReadVariants("same.xdb"));
    }

    [Fact]
    public void Town_scene_shows_its_buildings_at_any_level()
    {
        static string Building(string name, int level, params string[] levels) => $"<ArenaModObject><Name>{name}</Name><DefUpgLevel>{level}</DefUpgLevel><upgrades>"
            + string.Concat(levels.Select(model => $"<Item><ruins><Item>{(model.Length > 0 ? Model(model) : "<Model/>")}</Item></ruins></Item>")) + "</upgrades></ArenaModObject>";
        AddText("hall.xdb", Building("hall", 1, "", "unit", "red"));
        AddText("wall.xdb", Building("wall", 0, "", "peasant"));
        AddText("grid.xdb", Building("grid", 0, "", "red", "red", "red"));
        AddText("scene.xdb", "<ArenaDesc><objects><Item href=\"/hall.xdb#xpointer(/ArenaModObject)\"/><Item href=\"/wall.xdb#xpointer(/ArenaModObject)\"/><Item href=\"/grid.xdb#xpointer(/ArenaModObject)\"/></objects></ArenaDesc>");
        var library = _game.Load();
        var file = library.GetFile("scene.xdb")!;

        var looks = library.FindVariants(library.ReadObject(file)).Select(look => (look.Name, string.Join(' ', library.ReadModel(file, look.Source)!.Scene!.Actors.Select(actor => actor.Model.Name))));

        Assert.Equal([("Budynki jak w pliku", "unit.xdb"), ("Budynki do poziomu 0", ""), ("Budynki do poziomu 1", "unit.xdb peasant.xdb"), ("Budynki najwyższego poziomu", "red.xdb peasant.xdb")], looks);
    }

    [Fact]
    public void Map_object_plays_its_effect_with_every_motion()
    {
        AddText("object.xdb", $"<AdvMapStaticShared>{Model("unit")}<AnimSet href=\"/set.xdb#xpointer(/AnimSet)\"/>{Effect}</AdvMapStaticShared>");
        AddText("still.xdb", $"<AdvMapStaticShared>{Model("unit")}{Effect}</AdvMapStaticShared>");

        var (model, animations, library) = Open("object.xdb");
        var still = Open("still.xdb");

        Assert.Single(model!.Parts);
        var motion = Assert.Single(animations);
        Assert.Equal(("idle00", false), (motion.Name, motion.IsEffect));
        // Efekt obiektu nie trzyma się kości.
        Assert.Equal("", Assert.Single(library.ReadAnimation(motion).Effect!.Lights).Place.Bone);
        Assert.Single(still.Model!.Parts);
        var effect = Assert.Single(still.Animations);
        Assert.True(effect.IsEffect);
        Assert.Single(still.Library.ReadAnimation(effect).Effect!.Lights);
    }

    [Fact]
    public void Object_with_an_empty_model_is_its_effect()
    {
        AddText("fire.xdb", $"<AdvMapStaticShared>{Model("empty")}{Effect}</AdvMapStaticShared>");
        AddText("point.xdb", $"<AdvMapStaticShared>{Model("empty")}</AdvMapStaticShared>");

        var (model, animations, library) = Open("fire.xdb");

        Assert.Empty(model!.Parts);
        Assert.Single(library.ReadAnimation(Assert.Single(animations)).Effect!.Lights);
        Assert.StartsWith("Ten model jest pusty.", Assert.Throws<InvalidDataException>(() => Open("point.xdb")).Message);
    }

    [Fact]
    public void Object_placed_on_a_map_looks_like_there()
    {
        AddText("mine.xdb", $"<AdvMapMineShared>{Model("empty")}<EffectWhenOwned href=\"/effect.xdb#xpointer(/Effect)\"/></AdvMapMineShared>");
        AddText("hero.xdb", "<AdvMapHeroShared><HeroCharacterAdventure href=\"/character.xdb#xpointer(/Character)\"/></AdvMapHeroShared>");
        AddText("a.xdb", "<AdvMapMine><Shared href=\"/mine.xdb#xpointer(/AdvMapMineShared)\"/><PlayerID>PLAYER_1</PlayerID></AdvMapMine>");
        AddText("b.xdb", "<AdvMapHero><Shared href=\"/hero.xdb#xpointer(/AdvMapHeroShared)\"/><PlayerID>PLAYER_1</PlayerID></AdvMapHero>");

        Assert.Single(Open("a.xdb").Animations);
        Assert.Equal("red.xdb", Open("b.xdb").Model!.Name);
    }

    [Theory]
    [InlineData("idle01", 5)]
    [InlineData("idle00", 4)]
    [InlineData("move", 4)] // zestaw go nie ma, więc zostaje pierwszy klip spoczynku
    public void Standing_object_repeats_the_clip_the_game_asks_for(string clip, float duration)
    {
        AddText("a.xdb", "<Effect><Duration>4</Duration></Effect>");
        AddText("b.xdb", "<Effect><Duration>5</Duration></Effect>");
        AddText("two.xdb", """
            <AnimSet><animations><Item><Kind>death</Kind><Anim href="/idle.xdb#xpointer(/BasicSkelAnim)"/></Item>
            <Item><Kind>idle00</Kind><Anim href="/a.xdb#xpointer(/Effect)"/></Item><Item><Kind>idle01</Kind><Anim href="/b.xdb#xpointer(/Effect)"/></Item></animations></AnimSet>
            """);
        AddText("object.xdb", "<AdvMapMineShared><AnimSet href=\"/two.xdb#xpointer(/AnimSet)\"/></AdvMapMineShared>");
        var library = (ResourceLibrary)_game.Load();

        Assert.Equal(duration, new SceneReader(library).ReadIdle(library.ReadObject(library.GetFile("object.xdb")!).Find("AnimSet"), clip)!.Clip.Duration);
    }

    [Fact]
    public void Model_and_motion_find_the_map_object_that_uses_them()
    {
        AddText("object.xdb", $"<AdvMapStaticShared>{Model("peasant")}<AnimSet href=\"/set.xdb#xpointer(/AnimSet)\"/></AdvMapStaticShared>");
        var library = _game.Load().WithLinks(TestContext.Current.CancellationToken);

        Assert.Equal(["Zestaw animacji, object.xdb"], Open("peasant.xdb", library).Animations.Select(animation => animation.Source));
        // Postać jest ważniejsza niż obiekt mapy.
        Assert.Equal("unit.xdb", Open("set.xdb", library).Model!.Name);
    }

    private const string Effect = "<Effect href=\"/effect.xdb#xpointer(/Effect)\"/>";

    private static string Model(string name) => $"<Model href=\"/{name}.xdb#xpointer(/Model)\"/>";

    private IEnumerable<(string, string)> ReadVariants(string path)
    {
        var library = _game.Load();
        var file = library.GetFile(path)!;
        return library.FindVariants(library.ReadObject(file)).Select(look => (look.Name, library.ReadModel(file, look.Source)!.Name));
    }

    private (ModelContent? Model, IReadOnlyList<ModelAnimation> Animations, IResourceLibrary Library) Open(string path, IResourceLibrary? library = null)
    {
        library ??= _game.Load();
        var file = library.GetFile(path)!;
        var source = library.ReadObject(file);
        return (library.ReadModel(file, source), library.FindAnimations(file, source), library);
    }

    private void AddText(string path, string content) => _game.AddLoose(path, content, GameFixture.New);
}
