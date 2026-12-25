using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Maps;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ContentTests;

namespace Shantiri.Assets.Tests;

public sealed class MapTests : IDisposable
{
    /// <summary>Pola na bok. Narożników jest o jeden więcej.</summary>
    private const int Side = 4, Corners = Side + 1;

    private readonly GameFixture _game = new();

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Terrain_gives_heights_levels_and_weights_between_corners()
    {
        var levels = Fill((x, _) => x < 2 ? 0 : 16);
        var terrain = Terrain.Read(CreateTerrain(levels, height: (x, _) => x, layers: ("a.xdb", (x, _) => x == 1 ? 100 : 0)), isUnderground: false);

        Assert.Equal((Side, Side), (terrain.Width, terrain.Height));
        Assert.Equal((0, 16, 16, 0), terrain.GetLevels(1, 0));
        Assert.True(terrain.IsCliff(1, 0));
        Assert.False(terrain.IsCliff(2, 0));
        // Pole ma 2 jednostki. Od wysokości skał odejmuje się 0,125 na każdy stopień poziomu.
        var ground = terrain.Sample(new(5, 3));
        Assert.Equal((2.5f, 0.5f), (ground.Full, ground.Base));
        Assert.Equal(2.5f, terrain.FindStand(new(5, 3)));
        // Maska jest podwajana w narożniku, a potem uśredniana.
        Assert.Equal(200, terrain.FindWeight(terrain.Layers[0].Mask, new(2, 2)));
        Assert.Equal(100, terrain.FindWeight(terrain.Layers[0].Mask, new(3, 2)));
        Assert.Equal((false, 0), terrain.GetCragVariant(0, 0)); // plik nie ma odmian, więc wynikają z miejsca
        Assert.Equal((false, 190), terrain.GetCragVariant(3, 3));
    }

    [Fact]
    public void Terrain_without_a_size_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => Terrain.Read(Envelope([]), false));
        Assert.Throws<InvalidDataException>(() => Terrain.Read(Envelope(Block(1, Number(2, 4))), false));
    }

    [Fact]
    public void Every_shape_of_a_cliff_has_its_piece() => Assert.Equal(52, Crags.PieceCount);

    [Fact]
    public void Map_has_ground_cliffs_sea_and_surf()
    {
        AddMaterials();
        AddCrags();
        // Prosty brzeg wzdłuż osi X: woda od trzeciego rzędu narożników.
        AddMap(Fill((_, y) => y < 2 ? 16 : 0), "");

        var model = Read();

        Assert.Empty(model.Problems);
        var scene = model.Scene!;
        Assert.True(scene.IsMap);
        Assert.False(scene.HasTwoFloors);
        Assert.Equal(new(Side, Side, 2), scene.Camera.Target);
        var parts = Assert.Single(scene.Props).Model.Parts;

        // Morze leży na wysokości 1,5, a przezroczyste jest przy lądzie. Lądu nie zakrywa.
        var sea = Assert.Single(parts, part => part.Material.Kind == MaterialKind.AnimatedWater);
        Assert.True(sea.Material.IsFlowing);
        Assert.Equal(12 * 4 * 3, sea.Mesh.Indices.Length); // 3 rzędy po 4 pola, w każdym 4 trójkąty
        Assert.All(sea.Mesh.Vertices, vertex => Assert.Equal((1.5f, vertex.Position.Y <= 2), (vertex.Position.Z, vertex.Color >> 24 == 0)));

        // Na każdym z 4 pól brzegu jest pasek z 10 wierzchołków. Fala idzie do lądu, czyli w dół osi Y.
        var surf = Assert.Single(parts, part => part.Material.Kind == MaterialKind.Surf);
        Assert.Equal((40, 4 * 8 * 3), (surf.Mesh.Vertices.Length, surf.Mesh.Indices.Length));
        Assert.All(surf.Mesh.Vertices, vertex => Assert.True(vertex.Texture2 is { X: 0, Y: < 0 }));
        AssertFacesUp(sea);
        AssertFacesUp(surf);
    }

    [Fact]
    public void Cliff_pieces_replace_the_ground_and_join_its_heights()
    {
        AddMaterials();
        AddCrags();
        AddMap(Fill((x, _) => x < 2 ? 16 : 32), "", height: (x, _) => x < 2 ? 2 : 4);

        var parts = Assert.Single(Read().Scene!.Props).Model.Parts;

        var rock = Assert.Single(parts, part => part.Material.Priority == 7);
        Assert.Equal(Side, rock.Mesh.Indices.Length / 3); // po jednym trójkącie na każde pole ściany
        // Trójkąt wzorca leży na wysokości 0, czyli u dołu ściany. Wysokość płaskowyżu nie liczy się wtedy drugi raz.
        Assert.All(rock.Mesh.Vertices, vertex => Assert.InRange(vertex.Position.X, 2, 4));
        Assert.All(rock.Mesh.Vertices, vertex => Assert.Equal(2, vertex.Position.Z));
        // Zwykły grunt kończy się przed ścianą i zaczyna za nią: 3 z 4 kolumn po 4 pola i 4 trójkąty.
        var ground = parts.Where(part => part.Material.Alpha == MaterialAlpha.OverlayWithDepth).ToArray();
        Assert.Equal(3 * 4 * 4, ground.Sum(part => part.Mesh.Indices.Length / 3));
    }

    [Fact]
    public void Tiles_blend_from_the_lowest_priority_and_hide_what_is_fully_covered()
    {
        AddMaterials();
        AddTile("grass", 1, red: 200);
        AddTile("sand", 5, red: 100);
        // W pliku piasek jest pierwszy, ale ma wyższy numer, więc leży na trawie. Kryje całkiem lewą połowę mapy.
        AddMap(Fill((_, _) => 16), "", null, ("sand.xdb", (x, _) => x < 3 ? 255 : 0), ("grass.xdb", (_, _) => 255), ("brak.xdb", (_, _) => 0));

        var model = Read();

        Assert.Equal(["Nie odczytano kafelka terenu: brak.xdb."], model.Problems);
        var ground = Assert.Single(model.Scene!.Props).Model.Parts.Where(part => part.Material.Texture is not null).ToArray();
        Assert.Equal([200, 100], ground.Select(part => part.Material.Texture!.Levels[0].Pixels[2]));
        Assert.Equal([2 * 4 * 4, 3 * 4 * 4], ground.Select(part => part.Mesh.Indices.Length / 3));
        Assert.All(ground[0].Mesh.Vertices, vertex => Assert.InRange(vertex.Position.X, 4, 8));
        Assert.All(ground[0].Mesh.Vertices, vertex => Assert.Equal(255u, vertex.Color >> 24));
        Assert.All(ground[1].Mesh.Vertices, vertex => Assert.Equal(vertex.Position.X >= 6 ? 0u : vertex.Position.X > 4 ? 127u : 255u, vertex.Color >> 24));
    }

    [Fact]
    public void Objects_stand_in_the_middle_of_their_tile_and_may_replace_the_ground()
    {
        AddMaterials();
        ModelTests.AddTriangle(_game);
        AddText("model.xdb", "<Model><Materials><Item href=\"#n:inline(Material)\" id=\"m\"><Material/></Item></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("tree.xdb", "<AdvMapStaticShared><Model href=\"/model.xdb#xpointer(/Model)\"/></AdvMapStaticShared>");
        AddText("mine.xdb", "<AdvMapMineShared><Model href=\"/model.xdb#xpointer(/Model)\"/><holeTiles><Item><x>1</x><y>0</y></Item></holeTiles></AdvMapMineShared>");
        AddMap(Fill((_, _) => 16),
            Object(1, "tree", "<x>1</x><y>2</y><z>0</z>") + Object(2, "tree", "<x>2</x><y>2</y><z>1</z>", "<ScalePercent>50</ScalePercent>")
            + Object(3, "mine", "<x>1</x><y>0</y><z>0</z>", "<Rot>1.5708</Rot>") + Object(4, "tree", "<x>1</x><y>1</y><z>0</z>", "<Floor>1</Floor>")
            + Object(5, "brak", "<x>0</x><y>0</y><z>0</z>") + Object(7, "tree", "<x>3.37026e+009</x><y>1</y><z>0</z>") + Object(6, "hidden", "<x>0</x><y>0</y><z>0</z>"));
        AddText("hidden.xdb", "<AdvMapStaticShared><Model/><Effect/></AdvMapStaticShared>"); // niewidzialny budynek nie jest brakiem

        var model = Read();

        Assert.Equal(["Podgląd pomija obiekty, które stoją daleko poza mapą: 1.", "Nie odczytano wyglądu obiektów: brak.xdb."], model.Problems);
        Assert.InRange(model.Max.X, 2 * Side, 100);
        var props = model.Scene!.Props;
        Assert.Equal(4, props.Count); // teren i trzy obiekty tego piętra
        Assert.Same(props[1].Model, props[2].Model);
        Assert.Equal(new(3, 5, 2), props[1].Place.Translation);
        Assert.Equal((new Vector3(5, 5, 3), 0.5f), (props[2].Place.Translation, props[2].Place.M11));
        // Dziura obraca się razem z kopalnią i trafia na pole (1, 1).
        var ground = props[0].Model.Parts.First(part => part.Material.Alpha == MaterialAlpha.OverlayWithDepth);
        Assert.Equal(15 * 4 * 3, ground.Mesh.Indices.Length);
        Assert.DoesNotContain(ground.Mesh.Vertices, vertex => new Vector2(vertex.Position.X, vertex.Position.Y) == new Vector2(3, 3));
    }

    [Fact]
    public void Object_on_the_water_replaces_the_sea_and_any_other_the_ground()
    {
        AddMaterials();
        ModelTests.AddTriangle(_game);
        AddText("model.xdb", "<Model><Materials><Item href=\"#n:inline(Material)\" id=\"m\"><Material/></Item></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        const string holes = "<Model href=\"/model.xdb#xpointer(/Model)\"/><holeTiles><Item><x>0</x><y>0</y></Item></holeTiles>";
        AddText("mine.xdb", $"<AdvMapMineShared>{holes}</AdvMapMineShared>");
        AddText("whirl.xdb", $"<AdvMapBuildingShared><WaterBased>true</WaterBased>{holes}</AdvMapBuildingShared>");

        Assert.Equal((16 * 4, 16 * 4), CountTriangles(""));
        Assert.Equal((15 * 4, 16 * 4), CountTriangles(Object(1, "mine", "<x>1</x><y>1</y><z>0</z>")));
        Assert.Equal((16 * 4, 15 * 4), CountTriangles(Object(1, "whirl", "<x>1</x><y>1</y><z>0</z>")));

        (int Ground, int Sea) CountTriangles(string objects)
        {
            AddMap(Fill((_, _) => 8), objects);
            var parts = Read().Scene!.Props[0].Model.Parts;
            return (Count(part => part.Material.Alpha == MaterialAlpha.OverlayWithDepth), Count(part => part.Material.Kind == MaterialKind.AnimatedWater));

            int Count(Func<ModelPart, bool> isWanted) => parts.Where(isWanted).Sum(part => part.Mesh.Indices.Length / 3);
        }
    }

    [Fact]
    public void Every_object_knows_its_place_on_the_list_and_its_name()
    {
        AddMaterials();
        ModelTests.AddTriangle(_game);
        foreach (var (name, material) in new[] { ("model", "<Material/>"), ("carpet", "<Material><ProjectOnTerrain>true</ProjectOnTerrain></Material>") })
            AddText($"{name}.xdb", $"<Model><Materials><Item href=\"#n:inline(Material)\" id=\"m\">{material}</Item></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("mill.xdb", "<AdvMapBuildingShared><Model href=\"/model.xdb#xpointer(/Model)\"/><messagesFileRef><Item href=\"mill.txt\"/><Item href=\"about.txt\"/></messagesFileRef></AdvMapBuildingShared>");
        AddText("mill.txt", "Młyn wodny\r\n");
        AddText("about.txt", "Opis");
        AddText("knight.xdb", "<AdvMapHeroShared><Model href=\"/model.xdb#xpointer(/Model)\"/><Editable><NameFileRef href=\"mill.txt\"/></Editable></AdvMapHeroShared>");
        AddText("road.xdb", "<AdvMapStaticShared><Model href=\"/carpet.xdb#xpointer(/Model)\"/></AdvMapStaticShared>");
        AddText("event.xdb", "<AdvMapStaticShared><Model/><Effect/></AdvMapStaticShared>");
        AddMap(Fill((_, _) => 16), Object(1, "brak", "<x>0</x><y>0</y><z>0</z>") + Object(2, "mill", "<x>1</x><y>2</y><z>0</z>", "<PlayerID>PLAYER_2</PlayerID>")
            + Object(3, "event", "<x>0</x><y>1</y><z>0</z>") + Object(4, "road", "<x>2</x><y>1</y><z>0</z>") + Object(5, "knight", "<x>3</x><y>3</y><z>0</z>", "<PlayerID>PLAYER_NONE</PlayerID>"));

        var scene = Read().Scene!;

        Assert.Equal([0, 2, 5], scene.Props.Select(prop => prop.Source?.Number ?? 0)); // pierwszy jest teren
        Assert.Equal([(3, new Vector3(1, 3, 2), 0), (4, new Vector3(5, 3, 2), 1)], scene.Marks.Select(mark => (mark.Source.Number, mark.Place, mark.Ground.Count)));
        Assert.Contains(scene.Marks[1].Ground[0].Mesh.Vertices, vertex => new Vector2(vertex.Position.X, vertex.Position.Y) == new Vector2(5, 3));

        var library = _game.Load();
        Assert.Equal([("Młyn wodny", "AdvMapStatic, numer 2 na liście, pole 1, 2, gracz 2", "mill.xdb"), ("Młyn wodny", "AdvMapStatic, numer 5 na liście, pole 3, 3", "knight.xdb")],
            scene.Props.Skip(1).Select(prop => library.ReadSceneObject(prop.Source!)).Select(facts => (facts.Name, facts.Facts, facts.File!.Path)));
        Assert.Equal("event.xdb", library.ReadSceneObject(scene.Marks[0].Source).Name);
        Assert.Equal(new("brak.xdb", "Nieodczytany obiekt, numer 7 na liście", null),
            library.ReadSceneObject(new(7, new("Item", "", []) { Link = new("brak.xdb", null, null, IsMissing: true) })));
    }

    [Fact]
    public void Outline_has_the_color_of_the_player_and_skips_decorations()
    {
        AddMaterials();
        ModelTests.AddTriangle(_game);
        AddText("model.xdb", "<Model><Materials><Item href=\"#n:inline(Material)\" id=\"m\"><Material/></Item></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("character.xdb", "<Character><Model href=\"/model.xdb#xpointer(/Model)\"/></Character>");
        AddText("tree.xdb", "<AdvMapStaticShared><Model href=\"/model.xdb#xpointer(/Model)\"/></AdvMapStaticShared>");
        AddText("mine.xdb", "<AdvMapMineShared><Model href=\"/model.xdb#xpointer(/Model)\"/></AdvMapMineShared>");
        AddText("hero.xdb", "<AdvMapHeroShared><HeroCharacterAdventure href=\"/character.xdb#xpointer(/Character)\"/></AdvMapHeroShared>");
        AddText("Tables/PlayerColourSchemes.xdb", "<Table_PlayerColourScheme_PlayerColour><objects><Item><ID>PCOLOR_NEUTRAL</ID><obj><Color><x>0</x><y>0</y><z>0</z><w>0</w></Color></obj></Item>"
            + "<Item><ID>PCOLOR_RED</ID><obj><Color><x>0.5</x><y>0</y><z>0.05</z><w>0.5</w></Color></obj></Item></objects></Table_PlayerColourScheme_PlayerColour>");
        AddMap(Fill((_, _) => 16), Object(1, "tree", "<x>0</x><y>0</y><z>0</z>") + Object(2, "mine", "<x>1</x><y>0</y><z>0</z>")
            + Object(3, "hero", "<x>2</x><y>0</y><z>0</z>", "<PlayerID>PLAYER_1</PlayerID>") + Object(4, "hero", "<x>3</x><y>0</y><z>0</z>")
            + Object(5, "hero", "<x>3</x><y>1</y><z>0</z>", "<PlayerID>PLAYER_7</PlayerID>"));

        var scene = Read().Scene!;

        Assert.Equal([null, null, OutlineColors.Object, new(0.5f, 0, 0.05f, 0.5f), OutlineColors.NeutralHero, OutlineColors.NeutralHero], // pierwszy jest teren
            scene.Props.Select(prop => prop.Outline).Concat(scene.Actors.Select(actor => actor.Outline)));
    }

    [Fact]
    public void Object_with_an_empty_model_is_shown_by_its_effect()
    {
        AddMaterials();
        AddEffect("effect.xdb");
        AddText("empty.xdb", "<Model><Geometry href=\"/nothing.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("nothing.xdb", "<Geometry><NumMeshes>0</NumMeshes></Geometry>");
        const string effect = "<Effect href=\"/effect.xdb#xpointer(/Effect)\"/>";
        AddText("fire.xdb", $"<AdvMapStaticShared><Model href=\"/empty.xdb#xpointer(/Model)\"/>{effect}</AdvMapStaticShared>");
        AddText("point.xdb", "<AdvMapStaticShared><Model href=\"/empty.xdb#xpointer(/Model)\"/></AdvMapStaticShared>");
        AddText("broken.xdb", $"<AdvMapStaticShared><Model href=\"/brak.xdb#xpointer(/Model)\"/>{effect}</AdvMapStaticShared>");
        AddMap(Fill((_, _) => 16), Object(1, "fire", "<x>1</x><y>2</y><z>0</z>") + Object(2, "point", "<x>2</x><y>2</y><z>0</z>") + Object(3, "broken", "<x>0</x><y>0</y><z>0</z>"));

        var model = Read();

        Assert.Equal(["Obiekt pokazuje sam efekt, bo nie odczytano modelu: brak.xdb."], model.Problems);
        Assert.Equal([new(3, 5, 2), new(1, 1, 2)], model.Scene!.Actors.Select(actor => actor.Place.Translation));
        Assert.All(model.Scene.Actors, actor => Assert.Single(actor.Animation!.Effect!.Lights));
        Assert.Single(model.Scene.Props); // sam teren
    }

    [Fact]
    public void Sea_has_splashes_and_foam_and_weather_stands_over_the_map()
    {
        AddMaterials();
        foreach (var name in new[] { "Surf01", "Surf02", "Foam" })
            AddEffect($"Effects/_(Effect)/Environment/Water/{name}.xdb");
        AddEffect("effect.xdb");
        AddText("weather.xdb", "<Weather><Effect href=\"/effect.xdb#xpointer(/Effect)\"/><Height>12</Height></Weather>");
        // Brzeg wzdłuż osi X. Woda ma 15 narożników i 10 pionowych par, a z małej wody piana nie powstaje.
        AddMap(Fill((_, y) => y < 2 ? 16 : 0), "", more: "<Weather><Item href=\"/weather.xdb#xpointer(/Weather)\"/><Item/></Weather>");
        var coast = Read().Scene!.Actors;
        AddMap(Fill((_, _) => 0), "");
        var sea = Read().Scene!.Actors;

        Assert.Equal(5, coast.Count);
        Assert.Equal(new(0, 0, 12), coast[0].Place.Translation);
        Assert.Equal([1, 3, 5, 7], coast.Skip(1).Select(actor => actor.Place.Translation.X));
        Assert.All(coast.Skip(1), actor =>
        {
            Assert.InRange(actor.Delay, 0, 9);
            // Oś X rozbryzgu patrzy od lądu.
            Assert.InRange(Vector3.Distance(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitX, actor.Place)), 0, 0.001f);
        });
        var foam = Assert.Single(sea); // 20 par, a brzegu nie ma
        Assert.Equal((foam.Delay, 3f), (-foam.Route!.Offset, foam.Route.Period));
        Assert.All(foam.Route.Starts, start => Assert.Equal((0, 0, 1.5f), (start.X % 2, start.Y % 2, start.Z)));
    }

    [Fact]
    public void Birds_fly_across_the_map()
    {
        AddMaterials();
        ModelTests.AddTriangle(_game);
        AddText("model.xdb", "<Model><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("birds.xdb", "<Birds><Model href=\"/model.xdb#xpointer(/Model)\"/><AnimSet href=\"/set.xdb#xpointer(/AnimSet)\"/><Speed>4</Speed><Height>30</Height></Birds>");
        AddText("set.xdb", "<AnimSet><animations><Item><Kind>idle00</Kind><Anim href=\"/effect.xdb#xpointer(/Effect)\"/></Item></animations></AnimSet>");
        AddEffect("effect.xdb");
        AddMap(Fill((_, _) => 16), "", more: "<Birds href=\"/birds.xdb#xpointer(/Birds)\"/><BirdsAmount>130</BirdsAmount>");

        var birds = Read().Scene!.Actors;

        Assert.Equal(2, birds.Count); // 16 pól · 130 / 100 / 10
        // Ptak leci wzdłuż osi X i przelatuje 8 jednostek mapy w 2 sekundy.
        Assert.All(birds, bird => Assert.Equal((new Vector3(4, 0, 0), 2f), (bird.Route!.Velocity, bird.Route.Period)));
        Assert.All(birds, bird => Assert.All(bird.Route!.Starts, start => Assert.True(start is { X: 0, Y: >= 0 and <= 8, Z: 30 })));
    }

    [Fact]
    public void Map_with_two_floors_shows_the_chosen_one()
    {
        AddMaterials();
        AddText("tree.xdb", "<AdvMapStaticShared/>");
        _game.AddLoose("Maps/ground.bin", CreateTerrain(Fill((_, _) => 16), (_, _) => 2));
        _game.AddLoose("Maps/under.bin", CreateTerrain(Fill((_, _) => 32), (_, _) => 18));
        AddText("Maps/map.xdb", """
            <AdvMapDesc><HasUnderground>true</HasUnderground><HasSurface>true</HasSurface><objects>
            <Item href="#n:inline(AdvMapStatic)" id="o"><AdvMapStatic><Pos><x>0</x><y>3</y><z>0</z></Pos><Floor>1</Floor>
            <Shared href="/tree.xdb#xpointer(/AdvMapStaticShared)"/></AdvMapStatic></Item></objects>
            <GroundTerrainFileName href="ground.bin"/><UndergroundTerrainFileName href="under.bin"/></AdvMapDesc>
            """);

        var (surface, cave) = (Read(), Read(underground: true));

        Assert.True(surface.Scene!.HasTwoFloors);
        Assert.True(cave.Scene!.HasTwoFloors);
        // Na powierzchni podgląd zaczyna od środka mapy, a w podziemiach od obiektu, bo środek bywa litą skałą.
        Assert.Equal((new Vector2(4, 4), new Vector2(1, 7)), (Flat(surface), Flat(cave)));
        // W pełnej skale widać tylko czarne płyty.
        Assert.Contains(surface.Scene.Props[0].Model.Parts, part => part.Material.Alpha == MaterialAlpha.OverlayWithDepth);
        Assert.DoesNotContain(cave.Scene.Props[0].Model.Parts, part => part.Material.Alpha == MaterialAlpha.OverlayWithDepth);
        Assert.Contains(cave.Scene.Props[0].Model.Parts, part => part.Material is { Color: { X: 0 }, Alpha: MaterialAlpha.Opaque });

        static Vector2 Flat(ModelContent model) => new(model.Scene!.Camera.Target.X, model.Scene.Camera.Target.Y);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("TB_FORT:1", 1)]
    [InlineData("TB_FORT:3", 2)]
    [InlineData("TB_FORT:1 TB_MAGIC_GUILD:2", 4)]
    [InlineData("TB_TOWN_HALL:3 TB_FORT:3 TB_MAGIC_GUILD:1", 8)]
    [InlineData("TB_TOWN_HALL:4", 9)]
    public void Town_looks_like_its_first_buildings(string buildings, int look)
    {
        var items = buildings.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(item => item.Split(':'))
            .Select(item => $"<Item><Type>{item[0]}</Type><InitialUpgrade>BLD_UPG_{item[1]}</InitialUpgrade></Item>");
        AddText("town.xdb", $"<AdvMapTown><buildings>{string.Concat(items)}</buildings></AdvMapTown>");
        var library = _game.Load();

        Assert.Equal(look, ObjectLook.FindTownLook(library.ReadObject(library.GetFile("town.xdb")!)));
    }

    private static void AssertFacesUp(ModelPart part)
    {
        var (vertices, indices) = (part.Mesh.Vertices, part.Mesh.Indices);
        for (var i = 0; i < indices.Length; i += 3)
            Assert.True(Vector3.Cross(vertices[indices[i + 1]].Position - vertices[indices[i]].Position, vertices[indices[i + 2]].Position - vertices[indices[i]].Position).Z > 0);
    }

    private ModelContent Read(bool underground = false)
    {
        var library = _game.Load();
        var file = library.GetFile("Maps/map.xdb")!;
        return library.ReadModel(file, library.ReadObject(file), underground)!;
    }

    /// <summary>Efekt z jednym światłem.</summary>
    private void AddEffect(string path)
    {
        AddText("light.xdb", "<AnimLight><uid>00000000-0000-0000-0000-000000000004</uid></AnimLight>");
        _game.AddLoose("bin/Lights/00000000-0000-0000-0000-000000000004", EffectTests.CreateLight());
        AddText(path, "<Effect><Lights><Item href=\"#n:inline(LightInstance)\" id=\"c\"><LightInstance><Light href=\"/light.xdb#xpointer(/AnimLight)\"/></LightInstance></Item></Lights></Effect>");
    }

    private void AddMap(byte[] levels, string objects, string more) => AddMap(levels, $"{objects}</objects>{more}<objects>");

    private void AddMap(byte[] levels, string objects, Func<int, int, float>? height = null, params (string Tile, Func<int, int, int> Weight)[] layers)
    {
        _game.AddLoose("Maps/ground.bin", CreateTerrain(levels, height ?? ((_, _) => 2), layers));
        AddText("Maps/map.xdb", $"<AdvMapDesc><HasSurface>true</HasSurface><objects>{objects}</objects><GroundTerrainFileName href=\"ground.bin\"/></AdvMapDesc>");
    }

    private static string Object(int number, string shared, string position, string more = "") =>
        $"<Item href=\"#n:inline(AdvMapStatic)\" id=\"o{number}\"><AdvMapStatic><Pos>{position}</Pos>{more}<Shared href=\"/{shared}.xdb#xpointer(/AdvMapStaticShared)\"/></AdvMapStatic></Item>";

    private void AddMaterials()
    {
        const string folder = "_(Material)/dev/Test/Malkovsky/";
        AddText(folder + "Water.(Material).xdb", "<Material><Effect>M_ANIM_WATER</Effect></Material>");
        AddText(folder + "Surf.(Material).xdb", "<Material><Effect>M_SURF</Effect></Material>");
        AddText(folder + "CragTerrain.(Material).xdb", "<Material/>");
    }

    /// <summary>Każda odmiana prostej ściany to jeden trójkąt.</summary>
    private void AddCrags()
    {
        ModelTests.AddTriangle(_game);
        for (var i = 1; i <= 4; i++)
            AddText($"_(Model)/TerrainObjects/Grass/Crags/Wall_0{i}.(Model).xdb",
                "<Model><Materials><Item href=\"#n:inline(Material)\" id=\"m\"><Material><Priority>7</Priority></Material></Item></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
    }

    private void AddTile(string name, int priority, byte red)
    {
        AddText($"{name}.xdb", $"<AdvMapTile><Texture href=\"/{name}-texture.xdb#xpointer(/Texture)\"/><Priority>{priority}</Priority><Type>TT_GRASS</Type></AdvMapTile>");
        AddText($"{name}-texture.xdb", $"<Texture><DestName href=\"{name}.dds\"/></Texture>");
        _game.AddLoose($"{name}.dds", Dds(1, 1, 1, 32, 0xFF00, [0, 0, red, 255]));
    }

    private void AddText(string path, string content) => _game.AddLoose(path, content, GameFixture.New);

    internal static byte[] Fill(Func<int, int, int> value) => [.. Enumerable.Range(0, Corners * Corners).Select(at => (byte)value(at % Corners, at / Corners))];

    internal static byte[] CreateTerrain(byte[] levels, Func<int, int, float> height, params (string Tile, Func<int, int, int> Weight)[] layers) => Envelope(Block(1,
    [
        .. Number(2, Side), .. Number(3, Side),
        .. Block(4, [.. layers.SelectMany(layer => Block(1, [.. Block(2, Block(3, Fill(layer.Weight))), .. Block(3, Block(3, Encoding.Latin1.GetBytes($"/{layer.Tile}#xpointer(/AdvMapTile)")))]))]),
        .. Block(5, Block(3, Floats([.. Enumerable.Range(0, Corners * Corners).Select(at => height(at % Corners, at / Corners))]))),
        .. Block(7, Block(3, levels)),
    ]));

    private static byte[] Number(byte tag, int value) => Block(tag, BitConverter.GetBytes(value));
}
