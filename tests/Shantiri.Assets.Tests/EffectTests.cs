using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ContentTests;

namespace Shantiri.Assets.Tests;

public sealed class EffectTests : IDisposable
{
    private const string ParticleFile = "bin/Effects/00000000-0000-0000-0000-000000000003";
    private const string LightFile = "bin/Lights/00000000-0000-0000-0000-000000000004";

    private readonly GameFixture _game = new();

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Particle_recording_is_read()
    {
        var recording = EffectRecordings.ReadParticles(CreateParticles());

        Assert.Equal((2.5f, 30f), (recording.Duration, recording.FrameRate));
        var particle = Assert.Single(recording.Particles);
        Assert.Equal((3, 9), (particle.Birth, particle.Death));
        Assert.Equal([3, 8], particle.Position.Frames);
        Assert.Equal([new(1, 2, 3), new(4, 5, 6)], particle.Position.Values);
        Assert.Equal(0.5f, Assert.Single(particle.Rotation.Values));
        Assert.Equal(new(7, 8), Assert.Single(particle.Size.Values));
        Assert.Equal(0x04030201u, Assert.Single(particle.Color.Values));
        Assert.Equal(1, Assert.Single(particle.Picture.Values));
        Assert.Throws<InvalidDataException>(() => EffectRecordings.ReadParticles([.. CreateParticles(), 0]));
    }

    [Fact]
    public void Light_recording_turns_its_axes()
    {
        var recording = EffectRecordings.ReadLight(CreateLight());

        Assert.Equal((30f, 0.5f, 2f), (recording.FrameRate, recording.Start, recording.End));
        Assert.Equal(new(1, -3, 2), Assert.Single(recording.Position.Values));
        Assert.Equal(new(0.1f, 0.2f, 0.3f), Assert.Single(recording.Color.Values));
        Assert.Equal(6, Assert.Single(recording.Radius.Values));
    }

    [Fact]
    public void Effect_keeps_numbers_of_pictures_and_defaults_of_the_game()
    {
        _game.AddLoose(ParticleFile, CreateParticles());
        _game.AddLoose(LightFile, CreateLight());
        _game.AddLoose("smoke.dds", Dds(3, 3, 1, 32, 0xFF00, [.. Enumerable.Repeat((byte)9, 36)]));
        AddText("smoke.xdb", "<Texture><DestName href=\"smoke.dds\"/><ConversionType>CONVERT_TRANSPARENT</ConversionType></Texture>");
        AddText("effect.xdb", """
            <Effect>
              <Instances>
                <Item href="#n:inline(ParticleInstance)" id="a"><ParticleInstance>
                  <Particle href="particle.xdb#xpointer(/Particle)"/>
                  <Textures><Item/><Item href="smoke.xdb#xpointer(/Texture)"/></Textures>
                  <GlueToBone>3</GlueToBone><GlueToNamedBone>Head</GlueToNamedBone>
                </ParticleInstance></Item>
                <Item href="#n:inline(ParticleInstance)" id="b"><ParticleInstance><Particle/></ParticleInstance></Item>
              </Instances>
              <Lights><Item href="#n:inline(LightInstance)" id="c"><LightInstance>
                <Light href="light.xdb#xpointer(/AnimLight)"/><GlueToBone>3</GlueToBone><CycleCount>0</CycleCount><EndCycle>2</EndCycle>
              </LightInstance></Item></Lights>
            </Effect>
            """);

        var (effect, problems) = Read("effect.xdb");

        Assert.Empty(problems);
        var emitter = Assert.Single(effect!.Emitters);
        Assert.Equal(new(Vector3.Zero, Quaternion.Identity, 1, "Head"), emitter.Place);
        Assert.Equal(new(1, 0, 0, 1), emitter.Timing);
        Assert.Null(emitter.Pictures[0]);
        Assert.True(emitter.Pictures[1]!.TakesLightColor);
        // Brzeg jest wyzerowany, więc z obrazka 3 na 3 zostaje środkowy piksel.
        Assert.Equal([16, 17, 18, 19], emitter.Pictures[1]!.Texture.Levels[0].Pixels.Index().Where(item => item.Item != 0).Select(item => item.Index));
        var light = Assert.Single(effect.Lights);
        Assert.Equal(("Effect3", true), (light.Place.Bone, light.Timing.IsEndless));
    }

    [Fact]
    public void Everything_the_preview_cannot_show_is_reported()
    {
        AddText("effect.xdb", """
            <Effect>
              <Instances>
                <Item href="#n:inline(ParticleInstance)" id="a"><ParticleInstance><Particle href="brak.xdb#xpointer(/Particle)"/></ParticleInstance></Item>
              </Instances>
              <Lights><Item href="/brak.xdb#xpointer(/LightInstance)"/></Lights>
              <Models><Item href="/inny.xdb#xpointer(/ModelInstance)"/></Models>
            </Effect>
            """);

        var (effect, problems) = Read("effect.xdb");

        Assert.Empty(effect!.Emitters);
        Assert.Equal(3, problems.Count);
        Assert.Contains("Nie odczytano cząsteczek efektu: brak.xdb.", problems);
        Assert.Equal((null, 1), (Read("brak.xdb").Effect, Read("brak.xdb").Problems.Count));
    }

    [Fact]
    public void Particle_file_full_of_zeros_is_a_gap_in_the_game()
    {
        _game.AddLoose(ParticleFile, new byte[100]);
        AddText("effect.xdb", "<Effect><Instances><Item href=\"#n:inline(ParticleInstance)\" id=\"a\"><ParticleInstance><Particle href=\"zero.xdb#xpointer(/Particle)\"/></ParticleInstance></Item></Instances></Effect>");
        AddText("zero.xdb", "<Particle><uid>00000000-0000-0000-0000-000000000003</uid></Particle>");

        Assert.Equal([$"Gra nie ma danych cząsteczek efektu, bo plik ma same zera: {ParticleFile}."], Read("effect.xdb").Problems);
    }

    [Fact]
    public void Rain_fills_the_area_around_the_camera()
    {
        _game.AddLoose(ParticleFile, CreateParticles());
        AddText("effect.xdb", "<Effect><Instances><Item href=\"#n:inline(ParticleInstance)\" id=\"a\"><ParticleInstance><Particle href=\"rain.xdb#xpointer(/Particle)\"/></ParticleInstance></Item></Instances></Effect>");
        AddText("rain.xdb", "<Particle><uid>00000000-0000-0000-0000-000000000003</uid><WrapSize><x>40</x><y>30</y></WrapSize></Particle>");

        var (effect, problems) = Read("effect.xdb");

        Assert.Equal(new(40, 30), Assert.Single(effect!.Emitters).WrapSize);
        Assert.Empty(problems);
    }

    [Fact]
    public void Effect_is_split_into_blocks_that_can_be_changed()
    {
        _game.AddLoose(ParticleFile, CreateParticles());
        AddText("particle.xdb", "<Particle><uid>00000000-0000-0000-0000-000000000003</uid></Particle>");
        AddText("Head.(ParticleInstance).xdb", """
            <ParticleInstance><Particle href="particle.xdb#xpointer(/Particle)"/><GlueToNamedBone>Head</GlueToNamedBone><Speed>2</Speed><Offset>1</Offset></ParticleInstance>
            """);
        AddText("Fire.(Effect).xdb", """
            <Effect>
              <Instances><Item href="Head.(ParticleInstance).xdb#xpointer(/ParticleInstance)"/><Item/></Instances>
              <Lights><Item href="#n:inline(LightInstance)" id="a"><LightInstance><GlueToBone>2</GlueToBone></LightInstance></Item><Item href="/brak.xdb#xpointer(/LightInstance)"/></Lights>
              <Models><Item href="#n:inline(ModelInstance)" id="b"><ModelInstance><Scale>3</Scale></ModelInstance></Item></Models>
            </Effect>
            """);
        AddText("animation.xdb", "<BasicSkelAnim><Effect href=\"Fire.(Effect).xdb#xpointer(/Effect)\"/></BasicSkelAnim>");
        var library = _game.Load();

        var blocks = library.ReadEffect(library.ReadObject(library.GetFile("animation.xdb")!), "idle00")!;

        Assert.Equal("Fire", blocks.Name);
        Assert.Equal([(EffectPartKind.Particles, "Head", "Head", 1f, 2f), (EffectPartKind.Light, "Światło 1", "Effect2", 1f, 1f), (EffectPartKind.Model, "Model 1", "", 3f, 1f)],
            blocks.Parts.Select(part => (part.Kind, part.Name, part.Place.Bone, part.Place.Scale, part.Speed)));
        Assert.Equal(["Nie odczytano części efektu: brak.xdb."], blocks.Problems);
        var single = library.ReadEffect(library.ReadObject(library.GetFile("Head.(ParticleInstance).xdb")!), "Head")!;
        Assert.Equal("Head", Assert.Single(single.Parts).Place.Bone);
        Assert.Null(library.ReadEffect(library.ReadObject(library.GetFile("particle.xdb")!), "x"));

        // Zmieniony klocek gra z nowymi ustawieniami, a reszta pochodzi z pliku.
        var changed = blocks.Parts[0] with { Speed = 0.5f, Place = blocks.Parts[0].Place with { Bone = "", Position = new(1, 2, 3) } };
        var effect = new EffectReader((ResourceLibrary)library).Read([changed, changed])!;
        Assert.Equal(2, effect.Emitters.Count);
        Assert.Equal((new Vector3(1, 2, 3), "", new EffectTiming(0.5f, 1, 0, 1)), (effect.Emitters[0].Place.Position, effect.Emitters[0].Place.Bone, effect.Emitters[0].Timing));
        Assert.Null(new EffectReader((ResourceLibrary)library).Read([]));
    }

    [Fact]
    public void Effect_opened_alone_plays_from_start_to_end()
    {
        _game.AddLoose(ParticleFile, CreateParticles());
        _game.AddLoose(LightFile, CreateLight());
        AddText("particle.xdb", "<Particle><uid>00000000-0000-0000-0000-000000000003</uid></Particle>");
        AddText("light.xdb", "<AnimLight><uid>00000000-0000-0000-0000-000000000004</uid></AnimLight>");
        AddText("Fire.(Effect).xdb", """
            <Effect>
              <Instances><Item href="#n:inline(ParticleInstance)" id="a"><ParticleInstance>
                <Particle href="particle.xdb#xpointer(/Particle)"/><Offset>1</Offset><Position><x>10</x></Position><Scale>2</Scale>
              </ParticleInstance></Item></Instances>
              <Lights><Item href="#n:inline(LightInstance)" id="b"><LightInstance>
                <Light href="light.xdb#xpointer(/AnimLight)"/><CycleCount>0</CycleCount><EndCycle>9</EndCycle><Speed>2</Speed><GlueToBone>1</GlueToBone>
              </LightInstance></Item></Lights>
            </Effect>
            """);
        AddText("empty.xdb", "<Effect><Duration>4</Duration></Effect>");
        AddText("lamp.xdb", "<LightInstance><Light href=\"light.xdb#xpointer(/AnimLight)\"/></LightInstance>");

        var (stage, animation) = Open("Fire.(Effect).xdb");

        // Nagranie trwa 2,5 s po opóźnieniu, a jeden obieg światła bez końca 4,5 s.
        Assert.Equal((4.5f, 1f, 0f), (animation.Clip.Duration, animation.SpeedFactor, animation.MovementSpeed));
        Assert.Equal((1, 1), (animation.Effect!.Emitters.Count, animation.Effect.Lights.Count));
        Assert.StartsWith("W grze części tego efektu trzymają się kości", Assert.Single(animation.Problems));
        // Cząsteczka idzie od 1, 2, 3 do 4, 5, 6 i ma bok 8.
        Assert.Empty(stage.Parts);
        Assert.InRange(10 + 2 * 1, stage.Min.X, stage.Max.X);
        Assert.Equal((4f, 2.5f), (Open("empty.xdb").Animation.Clip.Duration, new EffectReader((ResourceLibrary)_game.Load()).ReadAlone(new("Effect", default, null, [])).Clip.Duration));
        Assert.StartsWith("To samo światło", Assert.Single(Open("lamp.xdb").Animation.Problems));

        (ModelContent Stage, AnimationContent Animation) Open(string path)
        {
            var library = _game.Load();
            var (file, root) = (library.GetFile(path)!, library.ReadObject(library.GetFile(path)!));
            return (library.ReadModel(file, root)!, library.ReadAnimation(Assert.Single(library.FindAnimations(file, root))));
        }
    }

    [Fact]
    public void Model_of_an_effect_is_read_once_and_reports_its_missing_motion()
    {
        ModelTests.AddTriangle(_game);
        AddText("model.xdb", "<Model><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        const string item = "<Model href=\"/model.xdb#xpointer(/Model)\"/>";
        AddText("effect.xdb", $"""
            <Effect><Models>
              <Item href="#n:inline(ModelInstance)" id="a"><ModelInstance>{item}<Offset>2</Offset><CycleCount>3</CycleCount></ModelInstance></Item>
              <Item href="#n:inline(ModelInstance)" id="b"><ModelInstance>{item}<Scale>4</Scale></ModelInstance></Item>
              <Item href="#n:inline(ModelInstance)" id="c"><ModelInstance><Model href="/brak.xdb#xpointer(/Model)"/></ModelInstance></Item>
            </Models></Effect>
            """);

        var (effect, problems) = Read("effect.xdb");

        Assert.Equal(["Nie odczytano modelu efektu: brak.xdb."], problems);
        Assert.Equal([(new EffectTiming(1, 2, 0, 3), 1f), (new(1, 0, 0, 0), 4f)], effect!.Models.Select(model => (model.Timing, model.Place.Scale)));
        Assert.Same(effect.Models[0].Model, effect.Models[1].Model);
    }

    [Fact]
    public void Object_without_an_animation_set_plays_the_motion_deep_in_its_effect()
    {
        using var game = new ExchangeFixture();
        const string id = "00000000-0000-0000-0000-000000000009", sign = "Map/Flag.(AdvMapStaticShared).xdb";
        var strange = ExchangeFixture.CreateClip("strange", 2);
        game.Game.AddLoose($"bin/Animations/{id}", GrannyWriter.WriteClip(null, strange with { Tracks = [strange.Tracks[0] with { Bone = "Tail" }] }, "Root"));
        game.AddText("Units/Anims/strange.xdb", $"<BasicSkelAnim><uid>{id}</uid></BasicSkelAnim>");
        game.AddText("Units/Flag.(Effect).xdb", $"""
            <Effect><Models><Item href="#n:inline(ModelInstance)" id="a"><ModelInstance>
              <Model href="/{ExchangeFixture.Model}#xpointer(/Model)"/><SkelAnim href="/Units/Anims/move.xdb#xpointer(/BasicSkelAnim)"/>
            </ModelInstance></Item></Models></Effect>
            """);
        game.AddText(sign, "<AdvMapStaticShared><Model/><AnimSet/><Effect href=\"/Units/Flag.(Effect).xdb#xpointer(/Effect)\"/></AdvMapStaticShared>");
        var library = game.Load();
        var design = MapObjectDesign.Open(library, library.GetFile(sign)!) with { Name = "Chorągiew" };

        Assert.Equal(("move", 0), Play(library, design));

        // Podmiana ruchu w głębi efektu zmienia to, co gra obiekt.
        var place = Assert.Single(MapObjectMotion.Read(library, design)).Node;
        (design, var view) = design.SetLink(library, library, place, library.GetFile("Units/Anims/strange.xdb")).Attach(library);

        Assert.Equal(("strange", 1), Play(view, design));

        static (string Clip, int Problems) Play(IResourceLibrary library, MapObjectDesign design)
        {
            var look = design.ReadLook(library);
            Assert.True(Assert.Single(look.Motions).Plays);
            Assert.DoesNotContain(design.FindProblems(look), problem => problem.Text.Contains("ruch"));
            var content = library.ReadAnimation(Assert.Single(look.Animations));
            return (Assert.Single(content.Effect!.Models).Clip!.Name, content.Problems.Count(problem => problem.Contains("nie porusza żadnej kości")));
        }
    }

    [Theory]
    [InlineData("", ParticleShadow.None)]
    [InlineData("<DoesCastShadow>true</DoesCastShadow>", ParticleShadow.Shape)]
    [InlineData("<DoesCastShadow>true</DoesCastShadow><Static>P_DYNAMIC</Static>", ParticleShadow.Square)]
    public void Particles_say_whether_they_cast_a_shadow(string fields, ParticleShadow shadow)
    {
        _game.AddLoose(ParticleFile, CreateParticles());
        AddText("effect.xdb", $"""
            <Effect><Instances><Item href="#n:inline(ParticleInstance)" id="a"><ParticleInstance>
              <Particle href="particle.xdb#xpointer(/Particle)"/>{fields}
            </ParticleInstance></Item></Instances></Effect>
            """);

        Assert.Equal(shadow, Assert.Single(Read("effect.xdb").Effect!.Emitters).Shadow);
    }

    private (EffectContent? Effect, IReadOnlyList<string> Problems) Read(string path)
    {
        AddText("particle.xdb", "<Particle><uid>00000000-0000-0000-0000-000000000003</uid></Particle>");
        AddText("light.xdb", "<AnimLight><uid>00000000-0000-0000-0000-000000000004</uid></AnimLight>");
        AddText("animation.xdb", $"<BasicSkelAnim><Effect href=\"/{path}#xpointer(/Effect)\"/></BasicSkelAnim>");
        var library = (ResourceLibrary)_game.Load();
        var reader = new EffectReader(library);
        var effect = reader.Read(library.ReadObject(library.GetFile("animation.xdb")!).Find("Effect"));
        return (effect, [.. reader.Problems]);
    }

    private void AddText(string path, string content) => _game.AddLoose(path, content, GameFixture.New);

    /// <summary>Nagranie z jedną cząsteczką. Położenia kluczy liczą się od czwartego bajtu pliku.</summary>
    internal static byte[] CreateParticles()
    {
        byte[][] keys =
        [
            [.. Key(3, Floats(1, 2, 3)), .. Key(8, Floats(4, 5, 6))], Key(3, Floats(0.5f)), Key(3, Floats(7, 8)), Key(3, [1, 2, 3, 4]), Key(3, [1, 0]),
        ];
        var lists = new List<byte>();
        var at = 12 + 34;
        for (var i = 0; i < keys.Length; i++)
        {
            lists.AddRange([(byte)(i == 0 ? 2 : 1), 0, .. BitConverter.GetBytes(at)]);
            at += keys[i].Length;
        }
        byte[] content = [.. Floats(2.5f, 30), 1, 0, 0, 0, 3, 0, 9, 0, .. lists, .. keys.SelectMany(key => key)];
        return [.. BitConverter.GetBytes(content.Length), .. content];
    }

    internal static byte[] CreateLight() => Envelope(
    [
        .. Block(1, Floats(30)), .. Block(2, Floats(0.5f)), .. Block(3, Floats(2)),
        .. Block(4, Vector(2, 1, Key(0, Floats(1, 2, 3)))), .. Block(5, Vector(2, 1, Key(0, Floats(0.1f, 0.2f, 0.3f)))), .. Block(6, Vector(2, 1, Key(0, Floats(6)))),
    ]);

    private static byte[] Key(short frame, byte[] value) => [.. BitConverter.GetBytes(frame), .. value];
}
