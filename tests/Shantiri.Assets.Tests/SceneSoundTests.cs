using System.Numerics;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.SoundTests;

namespace Shantiri.Assets.Tests;

public sealed class SceneSoundTests : IDisposable
{
    private const string Position = "0000803F000000000000000000000040" + "000000000000803F0000000000004040" + "00000000000000000000803F00008040" + "0000000000000000000000000000803F";

    private readonly GameFixture _game = new();

    public SceneSoundTests()
    {
        _game.AddArchive("data/data.pak", ("start.txt", "x", GameFixture.Old));
        for (short number = 1; number <= 4; number++)
        {
            AddText($"s{number}.xdb", $"<Sound><uid>00000000-0000-0000-0000-00000000000{number}</uid><Loop>true</Loop><Is3D>{(number == 1 ? "true" : "false")}</Is3D><MinDistance>30</MinDistance><MaxDistance>900</MaxDistance></Sound>");
            _game.AddLoose($"bin/Sounds/00000000-0000-0000-0000-00000000000{number}", CreateWave(1, 1, 8000, 2, 16, [], Bytes(number)));
        }
        AddText("set1.xdb", $"<AmbientSoundSet>{Link("Loop", "s1", "Sound")}<sounds>{Link("Item", "s2", "Sound")}{Link("Item", "s3", "Sound")}</sounds><MinPauseTime>5</MinPauseTime><MaxPauseTime>20</MaxPauseTime></AmbientSoundSet>");
        AddText("set2.xdb", $"<AmbientSoundSet>{Link("Loop", "s4", "Sound")}<sounds/></AmbientSoundSet>");
        AddText("song.xdb", @"<Music><FileName>..\Music\song.ogg</FileName><FadeIn>1500</FadeIn><FadeOut>500</FadeOut><MinPausedTime>1000</MinPausedTime><MaxPausedTime>3000</MaxPausedTime></Music>");
        Directory.CreateDirectory(Path.Combine(_game.Path, "Music"));
        File.WriteAllBytes(Path.Combine(_game.Path, "Music", "song.ogg"), VorbisFile.Create(5, 200, packets: 3));
        AddText("UI/UIGameRoot.(UIGameRoot).xdb", $"""
            <UIGameRoot><musics><Item><ID>OTHER</ID>{Link("Music", "none", "Music")}</Item><Item><ID>MAIN_MENU_MUSIC_ID</ID>{Link("Music", "song", "Music")}</Item></musics>
            {Link("TableRaceMusic", "races", "TableRaceMusic")}</UIGameRoot>
            """);
        AddText("races.xdb", $"""
            <TableRaceMusic><objects>
              <Item><race>TOWN_HEAVEN</race><musicInfo>{Link("TownAmbientSoundSet", "set1", "AmbientSoundSet")}</musicInfo></Item>
              <Item><race>TOWN_INFERNO</race><musicInfo>{Link("TownAmbientSoundSet", "set2", "AmbientSoundSet")}{Link("TownMusic", "song", "Music")}</musicInfo></Item>
            </objects></TableRaceMusic>
            """);
    }

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Arena_has_its_own_background_and_sounds_at_known_places()
    {
        AddText("place.xdb", $"<ArenaLocObject><placement>{Position}</placement><Name>p</Name></ArenaLocObject>");
        AddText("arena.xdb", $"""
            <ArenaDesc><objects>{Link("Item", "place", "ArenaLocObject")}</objects>
            <sounds><Item>{Link("SoundEffect", "s1", "Sound")}<Locator>p</Locator></Item><Item>{Link("SoundEffect", "s2", "Sound")}<Locator>none</Locator></Item></sounds>
            {Link("AmbientSound", "set1", "AmbientSoundSet")}<Music/></ArenaDesc>
            """);

        var sounds = Read("arena.xdb");

        Assert.Empty(sounds.Problems);
        Assert.Empty(sounds.Tracks);
        Assert.Null(sounds.BackgroundGrid);
        var background = Assert.Single(sounds.Backgrounds)!;
        Assert.Equal((1, 5f, 20f), (Number(background.Loop!), background.MinPause, background.MaxPause));
        Assert.Equal([2, 3], background.Singles.Select(Number));
        var placed = Assert.Single(sounds.Objects);
        Assert.Equal((1, new Vector3(2, 3, 4)), (Number(placed.Sound), placed.Place));
        Assert.Equal((true, 30f, 900f), (placed.Sound.IsPlaced, placed.Sound.MinDistance, placed.Sound.MaxDistance));
        Assert.Same(background.Loop, placed.Sound);
    }

    [Fact]
    public void Town_takes_its_background_from_its_scene_and_music_from_the_table_of_races()
    {
        AddText("town.xdb", $"<ArenaDesc><objects/>{Link("AmbientSound", "set1", "AmbientSoundSet")}</ArenaDesc>");
        AddText("shared.xdb", $"<AdvMapTownShared>{Link("Interior", "town", "ArenaDesc")}<Type>TOWN_INFERNO</Type></AdvMapTownShared>");

        var sounds = Read("town.xdb");

        Assert.Equal(1, Number(Assert.Single(sounds.Backgrounds)!.Loop!));
        var track = Assert.Single(sounds.Tracks);
        Assert.Equal((1.5f, 0.5f, 1f, 3f), (track.FadeIn, track.FadeOut, track.MinPause, track.MaxPause));
        Assert.Equal(VorbisFile.BlockSize, track.Read().Content.Length);
    }

    [Fact]
    public void Main_menu_has_only_the_music_chosen_by_the_game()
    {
        AddText("MainMenu.(ArenaDesc).xdb", "<ArenaDesc><objects/><AmbientSound/></ArenaDesc>");

        var sounds = Read("MainMenu.(ArenaDesc).xdb");

        Assert.False(sounds.HasSounds);
        Assert.Equal(VorbisFile.BlockSize, Assert.Single(sounds.Tracks).Read().Content.Length);
    }

    [Fact]
    public void Missing_sounds_are_named()
    {
        AddText("half.xdb", $"<AmbientSoundSet>{Link("Loop", "none", "Sound")}<sounds>{Link("Item", "s2", "Sound")}</sounds></AmbientSoundSet>");
        AddText("a.xdb", $"<ArenaDesc><objects/>{Link("AmbientSound", "half", "AmbientSoundSet")}{Link("Music", "none", "Music")}</ArenaDesc>");
        AddText("b.xdb", $"<ArenaDesc><objects/>{Link("AmbientSound", "none", "AmbientSoundSet")}</ArenaDesc>");

        var sounds = Read("a.xdb");
        Assert.Equal(["Gra nie ma dźwięku: none.xdb"], sounds.Problems);
        Assert.Null(Assert.Single(sounds.Backgrounds)!.Loop);
        Assert.Contains("none.xdb", Assert.Throws<InvalidDataException>(() => Assert.Single(sounds.Tracks).Read()).Message);

        Assert.Equal(["Nie odczytano dźwięków tła: none.xdb."], Read("b.xdb").Problems);
    }

    [Fact]
    public void Map_has_a_background_for_each_ground_and_sounds_of_its_objects()
    {
        AddTile("grass", "TT_GRASS", 1, "set1");
        AddTile("grass2", "TT_GRASS", 2, "set1");
        AddTile("sand", "TT_SAND", 5, "set2");
        AddTile("lake", "TT_SMALL_WATER", 9, null);
        // Kolumny pól: trawa, słaby piasek na trawie, piasek, piasek pod wodą.
        _game.AddLoose("Maps/ground.bin", MapTests.CreateTerrain(MapTests.Fill((_, _) => 16), (_, _) => 2, ("sand.xdb", (x, _) => x == 1 ? 100 : x > 1 ? 255 : 0),
            ("grass.xdb", (_, _) => 0), ("grass2.xdb", (_, y) => y > 1 ? 255 : 0), ("lake.xdb", (x, _) => x == 3 ? 33 : 32)));
        AddText("mill.xdb", $"<AdvMapStaticShared><Model/><Effect/>{Link("AdventureSoundEffect", "s2", "Sound")}</AdvMapStaticShared>");
        // Dźwięk animacji wyłącza dźwięk obiektu.
        AddText("pool.xdb", $"<AdvMapStaticShared><Model/><Effect/>{Link("AnimSet", "moves", "AnimSet")}{Link("AdventureSoundEffect", "s3", "Sound")}</AdvMapStaticShared>");
        AddText("moves.xdb", $"<AnimSet><animations><Item><Kind>idle00</Kind>{Link("Anim", "move", "BasicSkelAnim")}</Item></animations></AnimSet>");
        AddText("move.xdb", $"<BasicSkelAnim>{Link("Sound", "s1", "Sound")}</BasicSkelAnim>");
        AddText("Maps/map.xdb", $"""
            <AdvMapDesc><HasSurface>true</HasSurface><objects>{Object(1, "mill")}{Object(2, "pool")}</objects><GroundTerrainFileName href="ground.bin"/></AdvMapDesc>
            """);

        var sounds = Read("Maps/map.xdb");

        Assert.Empty(sounds.Problems);
        Assert.Equal([1, 4], sounds.Backgrounds.Select(background => Number(background!.Loop!)));
        Assert.Equal((4, 4), (sounds.BackgroundGrid!.Width, sounds.BackgroundGrid.Height));
        Assert.Equal([1, 1, 2, 0], sounds.BackgroundGrid.Tiles[..4]);
        Assert.Equal([1, 1, 2, 0], sounds.TrackGrid!.Tiles[..4]);
        var placed = Assert.Single(sounds.Objects);
        // Dźwięk obiektu słychać z jego miejsca, choć plik mówi co innego.
        Assert.Equal((2, true, new Vector3(3, 5, 2)), (Number(placed.Sound), placed.Sound.IsPlaced, placed.Place));
    }

    private void AddTile(string name, string type, int priority, string? sounds) => AddText($"{name}.xdb",
        $"<AdvMapTile><Priority>{priority}</Priority><Type>{type}</Type>{(sounds is null ? "" : Link("AmbientSoundSet", sounds, "AmbientSoundSet") + Link("AdventureMusic", $"{sounds}-music", "Music"))}</AdvMapTile>");

    private static string Object(int number, string shared) =>
        $"<Item href=\"#n:inline(AdvMapStatic)\" id=\"o{number}\"><AdvMapStatic><Pos><x>1</x><y>2</y><z>0</z></Pos>{Link("Shared", shared, "AdvMapStaticShared")}</AdvMapStatic></Item>";

    private static string Link(string field, string file, string type) => $"<{field} href=\"/{file}.xdb#xpointer(/{type})\"/>";

    /// <summary>Jedyna próbka mówi, który to dźwięk.</summary>
    private static int Number(GameSound sound) => sound.Content.Samples[0];

    private SceneSounds Read(string path)
    {
        var library = _game.Load().WithLinks(TestContext.Current.CancellationToken);
        var file = library.GetFile(path)!;
        return library.ReadSceneSounds(library.ReadModel(file, library.ReadObject(file))!.Scene!);
    }

    private void AddText(string path, string content) => _game.AddLoose(path, content, GameFixture.New);
}
