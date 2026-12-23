using System.Numerics;
using Shantiri.Assets.Content;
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
              <Models><Item href="/brak.xdb#xpointer(/ModelInstance)"/></Models>
            </Effect>
            """);

        var (effect, problems) = Read("effect.xdb");

        Assert.Empty(effect!.Emitters);
        Assert.Equal(3, problems.Count);
        Assert.Contains("Nie odczytano cząsteczek efektu: brak.xdb.", problems);
        Assert.Equal((null, 1), (Read("brak.xdb").Effect, Read("brak.xdb").Problems.Count));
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
    private static byte[] CreateParticles()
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

    private static byte[] CreateLight() => Envelope(
    [
        .. Block(1, Floats(30)), .. Block(2, Floats(0.5f)), .. Block(3, Floats(2)),
        .. Block(4, Vector(2, 1, Key(0, Floats(1, 2, 3)))), .. Block(5, Vector(2, 1, Key(0, Floats(0.1f, 0.2f, 0.3f)))), .. Block(6, Vector(2, 1, Key(0, Floats(6)))),
    ]);

    private static byte[] Key(short frame, byte[] value) => [.. BitConverter.GetBytes(frame), .. value];
}
