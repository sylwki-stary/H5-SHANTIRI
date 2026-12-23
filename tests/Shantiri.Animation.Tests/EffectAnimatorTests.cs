using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Animation.Effects;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Animation.Tests;

public sealed class EffectAnimatorTests
{
    private static readonly EffectPicture Picture = new(new([new(1, 1, new byte[4])], false, false), false);
    private static readonly EffectPlace Origin = new(Vector3.Zero, Quaternion.Identity, 1, "");
    private static readonly EffectTiming Once = new(1, 0, 0, 1);
    private static readonly MotionCurve Empty = new(0, [], []);

    [Fact]
    public void Values_between_keys_are_blended_like_in_the_game()
    {
        KeyTrack<float> numbers = new([0, 10, 20], [0, 1, 5]);

        Assert.Equal([0, 0.5f, 3, 5], new[] { -3, 5, 15f, 25 }.Select(frame => KeySampler.Read(numbers, frame)));
        // Światło po ostatnim kluczu idzie dalej.
        Assert.Equal(7, KeySampler.Read(numbers, 25, clamps: false), 0.001f);
        Assert.Equal([0, 0, 7], new[] { 0, 9.9f, 10 }.Select(frame => KeySampler.Read(new KeyTrack<ushort>([0, 10, 20], [0, 7, 9]), frame)));
        Assert.Equal(0xFF7F0000, KeySampler.Read(new KeyTrack<uint>([0, 10], [0xFF000000, 0xFFFF0000]), 5));
    }

    [Fact]
    public void Particle_lives_from_birth_to_death()
    {
        var emitter = CreateEmitter(Once, new ParticleTrack[] { CreateParticle(3, 6) });

        Assert.Equal([0, 1, 1, 0], new[] { 0.29f, 0.3f, 0.59f, 0.6f }.Select(time => GetSprites(emitter, time).Length));
        // Ujemne opóźnienie zaczyna od środka nagrania, a prędkość skraca też opóźnienie.
        Assert.Single(GetSprites(emitter with { Timing = Once with { Offset = -0.3f } }, 0));
        Assert.Single(GetSprites(emitter with { Timing = Once with { Speed = 2, Offset = 0.1f } }, 0.25f));
        Assert.Empty(GetSprites(emitter with { Timing = Once with { Offset = 1 } }, 0.5f));
    }

    [Fact]
    public void Faded_particles_and_missing_pictures_are_skipped()
    {
        ParticleTrack[] particles = [CreateParticle(0, 9), CreateParticle(0, 9, color: 0x07070707), CreateParticle(0, 9, picture: 1), CreateParticle(0, 9, picture: 2)];
        var emitter = CreateEmitter(Once, particles) with { Pictures = [Picture, null] };

        Assert.Equal(0, Assert.Single(GetSprites(emitter, 0)).Number);
    }

    [Fact]
    public void Repeats_overlap_and_only_the_youngest_starts_new_particles()
    {
        // Nagranie trwa sekundę i rusza co pół sekundy, najwyżej trzy razy.
        var timing = new EffectTiming(1, 0, 0.5f, 3);
        var emitter = CreateEmitter(timing, [CreateParticle(0, 9), CreateParticle(6, 9)]);

        Assert.Equal([(0, 1)], Find(0.2f));
        Assert.Equal([(0, 2), (0, 1)], Find(0.7f));
        Assert.Equal([(0, 3), (1, 3)], Find(1.6f + 0.05f));
        Assert.Empty(Find(1.95f));

        // Bez końca liczy się cały czas odtwarzania, a z końcem tylko bieżące powtórzenie.
        var endless = emitter with { Timing = timing with { CycleCount = 0 } };
        Assert.Equal([(0, 21), (0, 20)], Find(0.2f, 10, endless));
        Assert.Equal([(0, 1)], Find(0.2f, 10));

        (int, int)[] Find(float time, float passed = 0, ParticleEmitter? source = null) =>
            [.. GetSprites(source ?? emitter, time, passed).Select(sprite => (sprite.Number, sprite.Copy))];
    }

    [Fact]
    public void Still_effect_shows_its_first_frame_all_the_time()
    {
        var emitter = CreateEmitter(new(1, 0, 0, 0), [CreateParticle(0, 1)]);

        Assert.Single(GetSprites(emitter, 1.9f, 100));
    }

    [Fact]
    public void Particle_follows_its_bone_or_stays_where_it_started()
    {
        // Kość idzie w bok, cząsteczka pojawia się w 0,5 s, a cały model idzie z prędkością 6.
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        var emitter = CreateEmitter(Once, [CreateParticle(5, 9, position: Vector3.UnitX)])
            with { Place = new(new(0, 0, 1), turn, 2, "Hand") };

        // Z klipu wynika bok 8 w drugiej połowie, a chód jest cofnięty przez przesunięcie wzdłuż osi Y.
        AssertNear(new(8, 2 + 6 * 0.8f, 1), Assert.Single(GetSprites(emitter, 0.8f, speed: 6)).Position);
        AssertNear(new(5, 2 + 6 * 0.8f, 1), Assert.Single(GetSprites(emitter with { KeepsPlace = true }, 0.8f, speed: 6)).Position);
        Assert.Equal(new(4, 4), GetSprites(emitter, 0.8f)[0].Size);
        // Nie ma takiej kości, więc zostaje pierwsza, która stoi.
        AssertNear(new(0, 2, 1), GetSprites(emitter with { Place = emitter.Place with { Bone = "hand" } }, 0.8f)[0].Position);
    }

    [Fact]
    public void Light_moves_with_the_effect_and_goes_out()
    {
        var recording = new LightRecording(10, 0.1f, 1, new([0, 10], [Vector3.Zero, Vector3.UnitZ]), Constant(Vector3.One), Constant(3f));
        var light = new EffectLight(Origin with { Scale = 2 }, Once, recording);

        Assert.Equal([0, 1, 0], new[] { 0.05f, 0.5f, 1 }.Select(time => GetLights(light, time).Length));
        var point = GetLights(light, 0.5f)[0];
        AssertNear(new(0, 0, 1), point.Position);
        Assert.Equal((6f, Vector3.One), (point.Radius, point.Color));
        Assert.Single(GetLights(light with { Timing = new(1, 0, 1, 0) }, 0.5f, 7));
    }

    [Fact]
    public void Model_of_an_effect_moves_with_its_own_clip()
    {
        // Własny klip trwa 2 s: kość przesuwa się o 5 na sekundę, a część powoli znika.
        NumberTrack[] numbers = [new("Shape.Transparency", new(1, [0, 2], [0, 1]))];
        BoneTrack[] tracks = [new("Tip", new(1, [0, 2], [0, 0, 0, 10, 0, 0]), Empty, Empty)];
        var model = new ModelContent("wave", [new(new([], [], []), new()) { MeshName = "Shape" }], default, default, [])
        {
            Skeleton = new("wave", [CreateBone("Tip")]),
        };
        var item = new EffectModel(Origin with { Position = Vector3.UnitZ, Scale = 2 }, new(1, 0.5f, 0, 1), model, new("", 2, 0.1f, tracks, numbers, []));

        // Przed opóźnieniem pierwsza klatka, potem ruch, a po końcu ostatnia klatka.
        Assert.Equal([0, 5, 10], new[] { 0.2f, 1.5f, 4 }.Select(time => Find(item, time).Pose.Bones[0].Translation.X));
        Assert.Equal([1, 0], new[] { 0.2f, 4 }.Select(time => Find(item, time).Pose.Opacity[0]));
        AssertNear(new(2, 0, 1), Vector3.Transform(Vector3.UnitX, Find(item, 0).Place));
        // Dwa powtórzenia idą jedno po drugim, a bez końca liczy się cały czas odtwarzania.
        Assert.Equal([2.5f, 10], new[] { 3, 9f }.Select(time => Find(item with { Timing = item.Timing with { CycleCount = 2 } }, time).Pose.Bones[0].Translation.X));
        Assert.Equal(2.5f, Find(item with { Timing = new(1, 0, 0, 0) }, 0.5f, 6).Pose.Bones[0].Translation.X);
        // Bez klipu stoi i jest widoczny.
        Assert.Equal((0, 1f), (Find(item with { Clip = null }, 3).Pose.Bones.Length, Find(item with { Clip = null }, 3).Pose.Opacity[0]));

        static PosedModel Find(EffectModel item, float time, float passed = 0) =>
            Assert.Single(GetPose(new([], []) { Models = [item] }, time, passed, 0, duration: 10).Models);
    }

    private static ParticleSprite[] GetSprites(ParticleEmitter emitter, float time, float passed = 0, float speed = 0) =>
        [.. GetPose(new([emitter], []), time, passed, speed).Sprites];

    private static PointLight[] GetLights(EffectLight light, float time, float passed = 0) => [.. GetPose(new([], [light]), time, passed, 0).Lights];

    private static ModelPose GetPose(EffectContent effect, float time, float passed, float speed, float duration = 2)
    {
        Bone[] bones = [CreateBone("Root"), CreateBone("Hand")];
        BoneTrack[] tracks = [new("Hand", new(1, [0, 1, 2], [0, 0, 0, 10, 0, 0, 20, 0, 0]), Empty, Empty)];
        var animation = new AnimationContent(new("", duration, 0.1f, tracks, [], []), 1, speed, []) { Effect = effect };
        var model = new ModelContent("test", [], default, default, []) { Skeleton = new("test", bones) };
        return new ClipAnimator().GetPose(model, animation, time, passed);
    }

    private static Bone CreateBone(string name) => new(name, -1, new(Vector3.Zero, Quaternion.Identity, Matrix4x4.Identity), Matrix4x4.Identity);

    private static ParticleEmitter CreateEmitter(EffectTiming timing, ParticleTrack[] particles) =>
        new(Origin, timing, new(1, 10, particles), [Picture], Vector2.Zero, false, 0);

    private static ParticleTrack CreateParticle(int birth, int death, uint color = uint.MaxValue, ushort picture = 0, Vector3 position = default) =>
        new(birth, death, Constant(position), Constant(0f), Constant(new Vector2(2, 2)), Constant(color), Constant(picture));

    private static KeyTrack<T> Constant<T>(T value) => new([0], [value]);

    private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.InRange(Vector3.Distance(expected, actual), 0, 0.0005f);
}
