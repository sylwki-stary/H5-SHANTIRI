using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Xml.Linq;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Zapis złożonego obiektu do moda i odczyt tego, co powstało.</summary>
public sealed class ModTests : IDisposable
{
    private const string Knight = "Units/Knight.(Character).xdb", Copies = "Shantiri/Units/Knight.(Character)/";

    // Znak spoza UTF-8 i pole, którego program nie zna, mają przetrwać zapis.
    private const string Clip = """
        <?xml version="1.0" encoding="UTF-8"?>
        <BasicSkelAnim ObjectRecordID="7">
          <uid>00000000-0000-0000-0000-000000000009</uid>
          <Sound href="Step.(Sound).xdb#xpointer(/Sound)"/>
          <Nieznane>ąę &amp; reszta</Nieznane>
          <Effect href="Old.(Effect).xdb#xpointer(/Effect)"/>
        </BasicSkelAnim>
        """;

    private readonly GameFixture _game = new();

    public ModTests() => _game.AddArchive("data/data.pak",
        (Knight, """
            <Character><Model href="Knight.(Model).xdb#xpointer(/Model)"/>
            <ArenaAnimSet href="/Units/Arena.(AnimSet).xdb#xpointer(/AnimSet)"/><AdvMapAnimSet href="#n:inline(AnimSet)" id="set"><AnimSet><animations>
              <Item><Kind>move</Kind><Anim href="/Adventure/idle.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)"/></Item>
            </animations></AnimSet></AdvMapAnimSet></Character>
            """, GameFixture.Old),
        ("Units/Squire.(Character).xdb", "<Character><ArenaAnimSet href=\"Arena.(AnimSet).xdb#xpointer(/AnimSet)\"/></Character>", GameFixture.Old),
        ("Units/Knight.(Model).xdb", "<Model/>", GameFixture.Old),
        ("Units/Arena.(AnimSet).xdb", """
            <AnimSet><animations>
              <Item><Kind>idle00</Kind><Anim href="Anims/idle.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)"/></Item>
              <Item><Kind>death</Kind><Anim href="Anims/death.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)"/></Item>
            </animations></AnimSet>
            """, GameFixture.Old),
        ("Units/Anims/idle.(BasicSkelAnim).xdb", Clip, GameFixture.Old),
        ("Units/Anims/death.(BasicSkelAnim).xdb", "<BasicSkelAnim><SpeedFactor>2</SpeedFactor></BasicSkelAnim>", GameFixture.Old),
        ("Adventure/idle.(BasicSkelAnim).xdb", "<BasicSkelAnim><SpeedFactor>3</SpeedFactor></BasicSkelAnim>", GameFixture.Old),
        ("Units/Anims/Old.(Effect).xdb", "<Effect><Duration>4</Duration></Effect>", GameFixture.Old),
        ("Fx/Fire.(Effect).xdb", """
            <Effect><Instances><Item href="#n:inline(ParticleInstance)" id="a"><ParticleInstance>
              <Particle href="Fire.(Particle).xdb#xpointer(/Particle)"/><Textures><Item/><Item href="Fire.xdb#xpointer(/Texture)"/></Textures>
              <Speed>2</Speed><GlueToBone>3</GlueToBone><CycleCount>0</CycleCount>
            </ParticleInstance></Item></Instances><Lights><Item href="#n:inline(LightInstance)" id="b"><LightInstance>
              <Light href="#n:inline(AnimLight)" id="c"><AnimLight><SelectNode>a &lt; b</SelectNode><uid>00000000-0000-0000-0000-000000000004</uid></AnimLight></Light>
              <GlueToBone>2</GlueToBone>
            </LightInstance></Item></Lights><Models><Item href="#n:inline(ModelInstance)" id="d"><ModelInstance>
              <Model href="/Units/Knight.(Model).xdb#xpointer(/Model)"/>
            </ModelInstance></Item></Models></Effect>
            """, GameFixture.Old),
        ("Fx/Fire.(Particle).xdb", "<Particle/>", GameFixture.Old),
        ("Fx/Fire.xdb", "<Texture/>", GameFixture.Old));

    public void Dispose() => _game.Dispose();

    [Theory]
    [InlineData("<Creature><Visual href=\"/Looks/Knight.xdb#xpointer(/CreatureVisual)\"/></Creature>")]
    [InlineData("<AdvMapHeroShared><HeroCharacterAdventure href=\"/Units/Knight.(Character).xdb#xpointer(/Character)\"/></AdvMapHeroShared>")]
    public void Creature_and_hero_are_saved_through_their_character(string source)
    {
        _game.AddArchive("data/more.pak", ("Units/Object.xdb", source, GameFixture.Old),
            ("Looks/Knight.xdb", "<CreatureVisual><AnimCharacter href=\"/Units/Knight.(Character).xdb#xpointer(/Character)\"/></CreatureVisual>", GameFixture.Old));
        var library = Load();

        Assert.Equal(["Units/Object.xdb"], Save(library, "Units/Object.xdb", "idle00", Fire(library)).Replaced);
        library = Load();
        var file = library.GetFile("Units/Object.xdb")!;
        var clip = library.FindAnimations(file, library.ReadObject(file)).First(animation => animation.Name == "idle00");
        Assert.Equal(3, library.ReadEffect(library.ReadObject(clip.Field)!, "")!.Parts.Count);
    }

    [Fact]
    public void Saved_object_is_read_back_and_nothing_else_changes()
    {
        var pak = File.ReadAllBytes(Path.Combine(_game.Path, "data/data.pak"));
        var library = Load();

        var summary = Save(library, Knight, "idle00", [.. Fire(library).Select((part, i) =>
            part with { Speed = 0.5f, Place = part.Place with { Position = new(i, -1.5f, 1e-7f), Scale = 3 } })]);

        Assert.Equal([Knight], summary.Replaced);
        Assert.Equal([$"{Copies}Arena.(AnimSet).xdb", $"{Copies}idle.(BasicSkelAnim).xdb", $"{Copies}idle.(Effect).xdb"], summary.Added);
        Assert.Empty(summary.NeededMods);
        Assert.Equal(pak, File.ReadAllBytes(Path.Combine(_game.Path, "data/data.pak")));

        library = Load();
        Assert.Empty(library.Problems);
        // Dźwięku i danych w bin nie było od początku. Wszystkie nowe odwołania prowadzą do plików.
        string[] missing = [.. library.Files.Where(file => file.Path.StartsWith("Shantiri/", StringComparison.Ordinal)).SelectMany(library.GetMissing).Order()];
        Assert.Equal(["bin/Animations/00000000-0000-0000-0000-000000000009", "bin/Lights/00000000-0000-0000-0000-000000000004", "Units/Anims/Step.(Sound).xdb"], missing);
        var saved = Read(library, Knight, "idle00");
        Assert.Equal(3, saved.Count);
        Assert.Equal([new(0, -1.5f, 1e-7f), new(1, -1.5f, 1e-7f), new(2, -1.5f, 1e-7f)], saved.Select(part => part.Place.Position));
        Assert.All(saved, part => Assert.Equal((3f, Quaternion.Identity), (part.Place.Scale, part.Place.Rotation)));
        Assert.Equal(["Effect3", "Effect2", ""], saved.Select(part => part.Place.Bone));
        Assert.Equal([0.5f, 0.5f, 1], saved.Select(part => part.Speed));
        Assert.Equal("0", saved[0].Source.Find("CycleCount")!.Text);
        Assert.Equal(["", "Fx/Fire.xdb"], saved[0].Source.Find("Textures")!.Fields.Select(item => item.Link?.Path ?? ""));
        var light = saved[1].Source.Find("Light")!.Object!;
        Assert.Equal(("a < b", "bin/Lights/00000000-0000-0000-0000-000000000004"), (light.Find("SelectNode")!.Text, light.Find("uid")!.Text));

        // Pozostałe animacje i inna jednostka z tym samym zestawem są takie jak przedtem.
        Assert.Empty(Read(library, Knight, "move"));
        Assert.Equal("Units/Anims/death.(BasicSkelAnim).xdb", Find(library, Knight, "death").Field.Link!.Path);
        Assert.Equal("Units/Anims/idle.(BasicSkelAnim).xdb", Find(library, "Units/Squire.(Character).xdb", "idle00").Field.Link!.Path);
    }

    [Fact]
    public void Copy_of_a_file_keeps_every_other_byte()
    {
        var library = Load();
        Save(library, Knight, "idle00", Fire(library));

        var expected = Clip.Replace("href=\"Step.(Sound)", "href=\"/Units/Anims/Step.(Sound)").Replace("href=\"Old.(Effect).xdb", $"href=\"/{Copies}idle.(Effect).xdb");
        Assert.Equal(expected, ReadText(Load(), $"{Copies}idle.(BasicSkelAnim).xdb"));
        var effect = XDocument.Parse(ReadText(Load(), $"{Copies}idle.(Effect).xdb"));
        Assert.Equal("4", effect.Root!.Element("Duration")!.Value);
    }

    [Fact]
    public void Next_saves_add_to_the_same_mod()
    {
        var library = Load();
        Save(library, Knight, "idle00", Fire(library));
        library = Load();
        Save(library, Knight, "move", [Fire(library)[0]]);
        library = Load();
        Save(library, "Units/Squire.(Character).xdb", "death", [Fire(library)[1]]);
        library = Load();
        var summary = Save(library, Knight, "idle00", [Fire(library)[2]]);

        Assert.Equal([$"{Copies}Arena.(AnimSet).xdb", $"{Copies}idle.(BasicSkelAnim).xdb", $"{Copies}idle.(Effect).xdb"], summary.Added);
        library = Load();
        Assert.Equal(EffectPartKind.Model, Assert.Single(Read(library, Knight, "idle00")).Kind);
        Assert.Equal(EffectPartKind.Particles, Assert.Single(Read(library, Knight, "move")).Kind);
        Assert.Equal(EffectPartKind.Light, Assert.Single(Read(library, "Units/Squire.(Character).xdb", "death")).Kind);
        Assert.Empty(Read(library, Knight, "death"));
        // Obie animacje nazywają się idle, więc druga dostała numer.
        Assert.Equal($"{Copies}idle_2.(BasicSkelAnim).xdb", Find(library, Knight, "move").Field.Link!.Path);
        Assert.False(File.Exists(ModPath + ".tmp"));
    }

    [Fact]
    public void Effect_can_be_removed()
    {
        var library = Load();
        var summary = Save(library, Knight, "idle00", []);

        Assert.Equal(2, summary.Added.Count);
        Assert.Contains("<Effect/>", ReadText(Load(), $"{Copies}idle.(BasicSkelAnim).xdb"));
    }

    [Fact]
    public void Model_without_animations_changes_the_unit_that_uses_it()
    {
        var library = Load();

        Assert.Equal([Knight], Save(library, "Units/Knight.(Model).xdb", "idle00", Fire(library)).Replaced);
        Assert.Equal(3, Read(Load(), Knight, "idle00").Count);
    }

    [Fact]
    public void Animation_opened_alone_is_replaced_in_place()
    {
        const string clip = "Units/Anims/death.(BasicSkelAnim).xdb";
        var library = Load();

        Assert.Equal([clip], Save(library, clip, "death.(BasicSkelAnim)", Fire(library)).Replaced);
        library = Load();
        Assert.Equal(3, Read(library, Knight, "death").Count);
        Assert.Equal(3, Read(library, "Units/Squire.(Character).xdb", "death").Count);
    }

    [Fact]
    public void Mod_wins_with_a_newer_file_of_another_mod()
    {
        var future = new DateTime(DateTime.Now.Year + 1, 12, 31, 23, 59, 58);
        _game.AddArchive("UserMODs/other.h5u", (Knight, ReadText(Load(), Knight), future));
        var library = Load();

        Assert.Equal(["other.h5u"], Save(library, Knight, "idle00", Fire(library)).NeededMods);
        library = Load();
        Assert.Equal(future.AddSeconds(2), library.GetFile(Knight)!.Winner.Modified);
        Assert.Equal(3, Read(library, Knight, "idle00").Count);
    }

    [Fact]
    public void Foreign_mod_is_left_alone()
    {
        var before = File.ReadAllBytes(_game.AddArchive("UserMODs/test.h5u", ("a.txt", "a", GameFixture.Old)));
        var library = Load();

        Assert.Contains("nie powstał w SHANTIRI", Assert.Throws<InvalidDataException>(() => Save(library, Knight, "idle00", Fire(library))).Message);
        Assert.Equal(before, File.ReadAllBytes(ModPath));
    }

    [Fact]
    public void Archive_ends_the_way_the_game_expects()
    {
        var library = Load();
        Save(library, Knight, "idle00", Fire(library));

        // Gra czyta ostatnie 22 bajty jako koniec spisu, bez szukania komentarza, i rozmiary z nagłówków plików.
        var bytes = File.ReadAllBytes(ModPath);
        Assert.Equal(0x06054B50u, BitConverter.ToUInt32(bytes, bytes.Length - 22));
        Assert.Equal(0x04034B50u, BitConverter.ToUInt32(bytes, 0));
        Assert.True(BitConverter.ToUInt32(bytes, 0x16) > 0);
        using var zip = ZipFile.OpenRead(ModPath);
        Assert.All(zip.Entries, entry => Assert.DoesNotContain('\\', entry.FullName));
    }

    private string ModPath => Path.Combine(_game.Path, "UserMODs", "test.h5u");

    private IResourceLibrary Load() => _game.Load().WithLinks(TestContext.Current.CancellationToken);

    private ModSummary Save(IResourceLibrary library, string path, string clip, IReadOnlyList<EffectPart> parts) =>
        library.SaveMod(ModPath, library.GetFile(path)!, [new(Find(library, path, clip), parts)]);

    private static ModelAnimation Find(IResourceLibrary library, string path, string clip) =>
        library.FindAnimations(library.GetFile(path)!, library.ReadObject(library.GetFile(path)!)).First(animation => animation.Name == clip);

    private static IReadOnlyList<EffectPart> Read(IResourceLibrary library, string path, string clip) =>
        library.ReadEffect(library.ReadObject(Find(library, path, clip).Field)!, clip)?.Parts ?? [];

    private static IReadOnlyList<EffectPart> Fire(IResourceLibrary library) =>
        library.ReadEffect(library.ReadObject(library.GetFile("Fx/Fire.(Effect).xdb")!), "Fire")!.Parts;

    private static string ReadText(IResourceLibrary library, string path)
    {
        var file = library.GetFile(path)!;
        using var reader = new StreamReader(library.Open(file, file.Winner), Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
