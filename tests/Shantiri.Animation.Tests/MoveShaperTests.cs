using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Animation.Moves;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Animation.Tests;

/// <summary>Zmiana ruchu na prostym człowieku z włócznią. Włócznia ma własną kość obok ciała, tak jak w grze.</summary>
public sealed class MoveShaperTests
{
    private static readonly MotionCurve Empty = new(0, [], []);
    private static readonly string[] Names = ["Global", "Hip", "Spine", "L_Shoulder", "L_ForeArm", "L_Hand", "R_Shoulder", "R_ForeArm", "R_Hand", "L_Thigh", "L_Leg", "L_Foot", "R_Thigh", "R_Leg", "R_Foot", "Spear"];
    private static readonly int[] Parents = [-1, 0, 1, 2, 3, 4, 2, 6, 7, 1, 9, 10, 1, 12, 13, 0];
    private static readonly Vector3[] Places =
    [
        new(0, 0, 0), new(0, 0, 1), new(0, 0, 1.4f), new(0.2f, 0, 1.5f), new(0.25f, -0.05f, 1.2f), new(0.25f, -0.3f, 1.1f), new(-0.2f, 0, 1.5f), new(-0.25f, -0.05f, 1.2f), new(-0.25f, -0.3f, 1.1f),
        new(0.12f, 0, 0.95f), new(0.12f, -0.03f, 0.5f), new(0.12f, 0, 0), new(-0.12f, 0, 0.95f), new(-0.12f, -0.03f, 0.5f), new(-0.12f, 0, 0), new(-0.25f, -0.3f, 1.1f),
    ];

    private static readonly SkeletonContent Skeleton = new("Czlowiek", [.. Names.Select((name, i) => new Bone(name, Parents[i],
        new(Parents[i] < 0 ? Places[i] : Places[i] - Places[Parents[i]], Quaternion.Identity, Matrix4x4.Identity), Matrix4x4.CreateTranslation(-Places[i])))]);

    // Włócznia: cienki pręt wzdłuż Y, z jednym punktem ostrza z boku, żeby miała przód i tył.
    private static readonly ModelContent Model = CreateModel();
    private static readonly int Spear = Array.IndexOf(Names, "Spear"), RightHand = Array.IndexOf(Names, "R_Hand"), LeftHand = Array.IndexOf(Names, "L_Hand");

    private readonly MoveShaper _shaper = new();
    private readonly ClipAnimator _animator = new();

    [Fact]
    public void Rig_finds_legs_and_weapon()
    {
        Assert.Equal(new MoveAbilities(true, true, true), _shaper.Check(Model));
        var original = CreateBend();
        Assert.Same(original, _shaper.Shape(Model, "attack00", original, new()));
    }

    [Fact]
    public void Tempo_moves_the_hit_and_the_poses_together()
    {
        var original = CreateBend();
        var edit = new MoveEdit { Windup = 0.5f, Strike = 2 };
        var changed = _shaper.Shape(Model, "attack00", original, edit);
        var timing = new MoveTiming(original.Clip, edit);

        Assert.Equal(timing.Duration, changed.Clip.Duration, 1e-4f);
        Assert.Equal(timing.ToNew(0.5f), Assert.Single(changed.Clip.Markers).Time, 1e-4f);
        foreach (var time in new[] { 0, 0.2f, 0.5f, 0.8f, 1 })
            Compare(Pose(original, time), Pose(changed, timing.ToNew(time)), 0.01f);
    }

    [Fact]
    public void Reversed_move_ends_where_it_started()
    {
        var original = CreateBend(end: 0.6f);
        var changed = _shaper.Shape(Model, "attack00", original, new() { IsReversed = true });

        Compare(Pose(original, 0), Pose(changed, 1), 0.001f);
        Compare(Pose(original, 0.7f), Pose(changed, 0.3f), 0.01f);
    }

    [Fact]
    public void Stronger_move_bends_more_with_feet_on_the_ground_and_the_spear_in_the_hand()
    {
        var original = CreateBend();
        var changed = _shaper.Shape(Model, "attack00", original, new() { Power = 1.5f });
        var (before, after) = (Pose(original, 0.5f), Pose(changed, 0.5f));

        var start = Pose(original, 0)[LeftHand];
        Assert.InRange(Vector3.Distance(after[LeftHand], start) / Vector3.Distance(before[LeftHand], start), 1.3f, 1.6f);
        foreach (var foot in new[] { "L_Foot", "R_Foot" })
            Assert.InRange(Vector3.Distance(before[Array.IndexOf(Names, foot)], after[Array.IndexOf(Names, foot)]), 0, 0.01f);
        foreach (var time in new[] { 0, 0.25f, 0.5f, 0.75f, 1 })
            Assert.InRange(Vector3.Distance(Pose(changed, time)[Spear], Pose(changed, time)[RightHand]), 0, 0.02f);
        // Cios zaczyna się i kończy w tej samej postawie, więc gra nie skoczy przy cięciu.
        Compare(Pose(original, 0), Pose(changed, 0), 0.01f);
        Compare(Pose(original, 1), Pose(changed, 1), 0.01f);
    }

    [Fact]
    public void Mirrored_move_changes_sides_and_the_hand_with_the_spear()
    {
        var original = CreateBend();
        var changed = _shaper.Shape(Model, "attack00", original, new() { IsMirrored = true });

        foreach (var time in new[] { 0, 0.3f, 0.5f })
        {
            var (before, after) = (Pose(original, time), Pose(changed, time));
            for (var bone = 0; bone < Names.Length; bone++)
            {
                var pair = Array.IndexOf(Names, Names[bone] switch { ['L', .. var name] => "R" + name, ['R', .. var name] => "L" + name, var name => name });
                Assert.True(Vector3.Distance(before[pair] * new Vector3(-1, 1, 1), after[bone]) < 0.02f, $"{Names[bone]} {time}: {before[pair]} {after[bone]}");
            }
            Assert.InRange(Vector3.Distance(after[Spear], after[LeftHand]), 0, 0.02f);
        }
    }

    [Fact]
    public void Faster_march_covers_more_ground()
    {
        // Cały szkielet idzie w stronę -Y, jak w marszu z gry.
        var move = new ClipContent("move", 1, 0.04f, [new("Global", new(1, [0, 1], [0, 0, 0, 0, -3, 0]), Empty, Empty)], [], []);
        var changed = _shaper.Shape(Model, "move", new(move, 1, 3, []), new() { Tempo = 1.5f });

        Assert.Equal(4.5f, changed.MovementSpeed, 1e-4f);
        Assert.Equal(2 / 3f, changed.Clip.Duration, 1e-4f);
        Compare(Pose(new(move, 1, 3, []), 0.6f), Pose(changed, 0.4f), 0.01f);
    }

    /// <summary>Tułów pochyla się do przodu do połowy klipu i wraca. Włócznia idzie razem z prawą dłonią.</summary>
    // Pusta krzywa położenia znaczy zero, a nie spoczynek, więc tułów ma swoje miejsce zapisane w klipie.
    private static AnimationContent CreateBend(float end = 0)
    {
        float[] times = [.. Enumerable.Range(0, 21).Select(i => i / 20f)];
        var angles = times.Select(time => time <= 0.5f ? time * 1.2f : 0.6f + (end - 0.6f) * (time - 0.5f) * 2).ToArray();
        var turns = angles.Select(angle => Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle)).ToArray();
        float[] rotations = [.. turns.SelectMany(turn => (float[])[turn.X, turn.Y, turn.Z, turn.W])];
        var hand = Places[RightHand] - Places[2];
        var spear = turns.Select(turn => Places[2] + Vector3.Transform(hand, turn)).SelectMany(place => (float[])[place.X, place.Y, place.Z]).ToArray();
        return new(new("attack00", 1, 0.05f, [new("Spine", new(1, [0, 1], [0, 0, 0.4f, 0, 0, 0.4f]), new(1, times, rotations), Empty), new("Spear", new(1, times, spear), new(1, times, rotations), Empty)], [], [new(0.5f, MoveTiming.Hit)]), 1, 0, []);
    }

    private Vector3[] Pose(AnimationContent content, float time)
    {
        var world = _animator.GetPose(Model with { Parts = [] }, content, time).Bones;
        return [.. world.Select((matrix, bone) => Vector3.Transform(Places[bone], matrix))];
    }

    private static void Compare(Vector3[] expected, Vector3[] actual, float tolerance) =>
        Assert.All(expected.Zip(actual), pair => Assert.InRange(Vector3.Distance(pair.First, pair.Second), 0, tolerance));

    private static ModelContent CreateModel()
    {
        Vector3[] points = [.. Enumerable.Range(0, 11).SelectMany(i => (Vector3[])[new(-0.02f, i * 0.2f - 1, 0), new(0.02f, i * 0.2f - 1, 0), new(0, i * 0.2f - 1, 0.03f)]), new(0, -1, 0.2f)];
        var vertices = points.Select(point => new MeshVertex(Places[^1] + point, Vector3.UnitZ, default, default, 0)).ToArray();
        var skin = vertices.Select(_ => new SkinWeights(Vector4.UnitX, 255, (uint)Names.Length - 1)).ToArray();
        return new("Czlowiek", [new(new(vertices, [0, 1, 2], skin), new()) { MeshName = "Spear" }], default, default, []) { Skeleton = Skeleton };
    }
}
