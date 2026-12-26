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
        Assert.Equal(new MoveAbilities(true, true, true, true), _shaper.Check(Model));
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

    [Fact]
    public void Trimmed_and_joined_moves_keep_their_poses_and_hits()
    {
        var original = CreateBend();
        var mixed = _shaper.Compose(Model, Key("attack00"), original, new() { From = 0.2f, Next = ["attack01"] }, _ => ("attack01", original));
        var clip = mixed.Content.Clip;

        // Przejście trwa 0,2 s, więc drugi cios zaczyna się w 0,6 s.
        Assert.Equal(1.6f, clip.Duration, 1e-4f);
        Assert.Equal([0.3f, 1.1f], clip.Markers.Select(marker => marker.Time), (a, b) => Math.Abs(a - b) < 1e-4f);
        Assert.Equal([(Key("attack00").Key, 0, 0.2f), ("attack01", 0.6f, 0)], mixed.Segments.Select(segment => (segment.Move, MathF.Round(segment.Start, 4), MathF.Round(segment.SourceStart, 4))));
        Assert.All(mixed.Segments, segment => Assert.Equal(0.5f, segment.Hit!.Value.Time));
        Compare(Pose(original, 0.4f), Pose(mixed.Content, 0.2f), 0.01f);
        Compare(Pose(original, 0.5f), Pose(mixed.Content, 1.1f), 0.01f);
        Compare(Pose(original, 1), Pose(mixed.Content, 1.6f), 0.01f);
        Assert.Same(original, _shaper.Compose(Model, Key("attack00"), original, new(), _ => default).Content);
    }

    [Fact]
    public void Legs_can_walk_while_the_body_strikes()
    {
        var (strike, walk) = (CreateBend(), CreateWalk());
        var mixed = _shaper.Compose(Model, Key("attack00"), strike, new() { Layer = new("move", MovePart.Legs) }, _ => ("move", walk)).Content;

        Assert.Equal((1, 0), (mixed.Clip.Duration, mixed.MovementSpeed));
        var (before, stepped, after) = (Pose(strike, 0.5f), Pose(walk, 0.25f), Pose(mixed, 0.5f));
        // Dwa kroki po pół sekundy: w połowie ciosu zaczyna się drugi.
        Assert.InRange(Vector3.Distance(before[LeftHand], after[LeftHand]), 0, 0.01f);
        Assert.InRange(Vector3.Distance(after[Spear], after[RightHand]), 0, 0.01f);
        var (foot, quarter) = (Array.IndexOf(Names, "L_Foot"), Pose(mixed, 0.625f));
        Assert.True(Vector3.Distance(quarter[foot], before[foot]) > 0.1f);
        Assert.True(stepped.Length == after.Length);
        // Na brzegach zostaje sam cios, więc gra nie skoczy przy cięciu.
        Compare(Pose(strike, 0), Pose(mixed, 0), 0.001f);
        Compare(Pose(strike, 1), Pose(mixed, 1), 0.001f);
    }

    [Fact]
    public void Strike_on_the_march_keeps_the_march_going()
    {
        var (strike, walk) = (CreateBend(), CreateWalk());
        var mixed = _shaper.Compose(Model, Key("move"), walk, new() { Layer = new("attack00", MovePart.Torso) }, _ => ("attack00", strike)).Content;

        // Cios trwa tyle, co dwa kroki, więc jednostka idzie tak samo szybko.
        Assert.Equal((1, 3), (mixed.Clip.Duration, MathF.Round(mixed.MovementSpeed, 3)));
        Assert.Equal(0.5f, Assert.Single(mixed.Clip.Markers).Time, 1e-4f);
        Assert.InRange(Vector3.Distance(Pose(strike, 0.5f)[LeftHand], Pose(mixed, 0.5f)[LeftHand]), 0, 0.01f);
    }

    [Fact]
    public void Posed_arm_blends_with_the_move_and_takes_the_spear_along()
    {
        var original = CreateBend();
        var pose = Turn(0.5f, "R_Shoulder", Vector3.UnitX, 0.8f) with { Blend = 0.2f };
        var changed = _shaper.Shape(Model, "attack00", original, new() { Poses = [pose] });

        Assert.Equal(original.Clip.Duration, changed.Clip.Duration);
        foreach (var time in new[] { 0, 0.25f, 0.75f, 1 })
            Compare(Pose(original, time), Pose(changed, time), 0.005f);
        var (before, after) = (Pose(original, 0.5f), Pose(changed, 0.5f));
        Assert.InRange(Vector3.Distance(before[LeftHand], after[LeftHand]), 0, 0.001f);
        var shoulder = Array.IndexOf(Names, "R_Shoulder");
        var expected = before[shoulder] + Vector3.Transform(before[RightHand] - before[shoulder], Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.8f));
        Assert.InRange(Vector3.Distance(expected, after[RightHand]), 0, 0.005f);
        foreach (var time in new[] { 0.35f, 0.45f, 0.5f, 0.6f })
            Assert.InRange(Vector3.Distance(Pose(changed, time)[Spear], Pose(changed, time)[RightHand]), 0, 0.02f);
    }

    [Fact]
    public void Lowered_hips_keep_the_feet_on_the_ground()
    {
        var original = CreateBend();
        var lower = new MovePose(0.5f, [new PosedBone("Hip") { Move = new(0, 0, -0.2f) }]);
        var (before, after) = (Pose(original, 0.5f), Pose(_shaper.Shape(Model, "attack00", original, new() { Poses = [lower] }), 0.5f));

        Assert.Equal(-0.2f, after[1].Z - before[1].Z, 0.001f);
        foreach (var foot in new[] { "L_Foot", "R_Foot" })
            Assert.InRange(Vector3.Distance(before[Array.IndexOf(Names, foot)], after[Array.IndexOf(Names, foot)]), 0, 0.005f);
        var free = Pose(_shaper.Shape(Model, "attack00", original, new() { Poses = [lower], HoldsFeet = false }), 0.5f);
        Assert.Equal(-0.2f, free[Array.IndexOf(Names, "L_Foot")].Z, 0.005f);
    }

    [Fact]
    public void Moved_hand_and_foot_pull_their_limbs()
    {
        var original = CreateBend();
        var move = new Vector3(0.05f, -0.05f, 0.1f);
        var pose = new MovePose(0, [new("L_Hand") { Move = move }, new("R_Foot") { Move = move }]);
        var (before, after) = (Pose(original, 0), Pose(_shaper.Shape(Model, "attack00", original, new() { Poses = [pose] }), 0));

        foreach (var bone in new[] { "L_Hand", "R_Foot" }.Select(name => Array.IndexOf(Names, name)))
        {
            Assert.InRange(Vector3.Distance(before[bone] + move, after[bone]), 0, 0.005f);
            // Kości się nie rozciągają.
            Assert.Equal(Vector3.Distance(Places[bone], Places[Parents[bone]]), Vector3.Distance(after[bone], after[Parents[bone]]), 0.005f);
        }
        Assert.InRange(Vector3.Distance(before[RightHand], after[RightHand]), 0, 0.001f);
    }

    [Fact]
    public void Hand_turned_by_the_user_stays_turned_and_the_leg_too()
    {
        var original = CreateBend();
        var pose = Turn(0, "L_Thigh", Vector3.UnitX, -0.6f);
        var (before, after) = (Pose(original, 0), Pose(_shaper.Shape(Model, "attack00", original, new() { Poses = [pose] }), 0));

        var foot = Array.IndexOf(Names, "L_Foot");
        Assert.True(Vector3.Distance(before[foot], after[foot]) > 0.3f);
        Assert.InRange(Vector3.Distance(before[^4], after[^4]), 0, 0.001f);
    }

    [Fact]
    public void Turned_weapon_stays_in_the_hand()
    {
        var original = CreateBend();
        var changed = _shaper.Shape(Model, "attack00", original, new() { Poses = [Turn(0.5f, "Spear", Vector3.UnitZ, 1)] });

        Assert.InRange(Vector3.Distance(Pose(original, 0.5f)[RightHand], Pose(changed, 0.5f)[RightHand]), 0, 0.001f);
        Assert.InRange(Vector3.Distance(Pose(changed, 0.5f)[Spear], Pose(changed, 0.5f)[RightHand]), 0, 0.02f);
        var (before, after) = (_animator.GetPose(Model with { Parts = [] }, original, 0.5f).Bones[Spear], _animator.GetPose(Model with { Parts = [] }, changed, 0.5f).Bones[Spear]);
        Assert.Equal(MathF.Cos(1), Vector3.Dot(Vector3.TransformNormal(Vector3.UnitY, before), Vector3.TransformNormal(Vector3.UnitY, after)), 0.01f);
    }

    [Fact]
    public void Poses_can_be_set_on_bones_of_the_body_and_the_weapon()
    {
        var bones = _shaper.FindPoseBones(Model).ToDictionary(bone => Names[bone.Bone], bone => bone.CanMove);

        // Siatka w tym teście to sama włócznia, więc tylko ona coś zmienia w wyglądzie.
        Assert.Equal([new("Spear", true)], bones);
    }

    [Fact]
    public void Borrowed_strike_keeps_the_bones_and_the_weapon_of_the_unit()
    {
        var (giant, stance) = (CreateGiant(), CreateStance());
        var bend = CreateBend().Clip.Tracks[0];
        // Olbrzym pochyla się z rękami rozłożonymi na boki i bez broni.
        var strike = stance with { Clip = stance.Clip with { Markers = [new(0.4f, MoveTiming.Hit)], Tracks = [bend with { Position = new(1, [0, 1], [0, 0, 0.8f, 0, 0, 0.8f]) }] } };

        var borrowed = _shaper.Transfer(Model, stance, giant, stance, "attack00", strike);

        Assert.Equal((1, 0.4f), (borrowed.Clip.Duration, Assert.Single(borrowed.Clip.Markers).Time));
        Compare(Places, Pose(borrowed, 0), 0.001f);
        Compare(Places, Pose(borrowed, 1), 0.001f);
        foreach (var time in new[] { 0.1f, 0.3f, 0.5f, 0.9f })
        {
            var pose = Pose(borrowed, time);
            for (var bone = 1; bone < Names.Length - 1; bone++)
                Assert.Equal(Vector3.Distance(Places[bone], Places[Parents[bone]]), Vector3.Distance(pose[bone], pose[Parents[bone]]), 0.002f);
            foreach (var foot in new[] { Array.IndexOf(Names, "L_Foot"), Array.IndexOf(Names, "R_Foot") })
                Assert.InRange(Vector3.Distance(Places[foot], pose[foot]), 0, 0.01f);
            Assert.InRange(Vector3.Distance(pose[Spear], pose[RightHand]), 0, 0.01f);
        }
        // Ręce są rozłożone i pochylone razem z tułowiem, tak jak u olbrzyma.
        var middle = Pose(borrowed, 0.5f);
        Assert.True(middle[LeftHand].X > 0.65f && middle[RightHand].X < -0.65f, $"{middle[LeftHand]} {middle[RightHand]}");
        Assert.True(middle[LeftHand].Y < Places[2].Y - 0.03f, $"{middle[LeftHand]}");
    }

    [Fact]
    public void Borrowed_march_takes_steps_that_fit_the_legs()
    {
        var walk = CreateWalk();
        // Olbrzym ma nogi dwa razy dłuższe, więc ten sam krok przenosi go dwa razy dalej.
        var steps = walk with { MovementSpeed = 6, Clip = walk.Clip with { Tracks = [.. walk.Clip.Tracks.Select(track => track with { Position = track.Position with { Points = [.. track.Position.Points.Select(value => value * 2)] } })] } };

        var borrowed = _shaper.Transfer(Model, CreateStance(), CreateModel(Names, Places, 2), CreateStance(), "move", steps);

        Assert.Equal(3, borrowed.MovementSpeed, 1e-3f);
        foreach (var time in new[] { 0, 0.125f, 0.3f })
            Compare(Pose(walk, time), Pose(borrowed, time), 0.02f);
        var replaced = _shaper.Compose(Model, Key("move"), walk with { SpeedFactor = 2 }, new() { Base = "giant>move" }, _ => ("move", borrowed));
        Assert.Equal(replaced.Base, replaced.Content);
        Assert.Throws<InvalidDataException>(() => _shaper.Compose(Model, Key("attack00"), CreateBend(), new() { Base = "giant>move" }, _ => ("move", borrowed)));
    }

    [Fact]
    public void Replaced_move_keeps_its_own_hit_for_the_sound()
    {
        var (own, other) = (CreateBend(), CreateBend());
        other = other with { Clip = other.Clip with { Duration = 1, Markers = [new(0.8f, MoveTiming.Hit)] } };

        var mixed = _shaper.Compose(Model, Key("attack00"), own, new() { Base = "giant>attack00", Next = ["attack01"] }, key => (key, key == "attack01" ? own : other));

        Assert.Equal(1, mixed.Base!.Clip.Duration);
        Assert.Equal([0.8f, 1.3f], mixed.Content.Clip.Markers.Select(marker => marker.Time), (a, b) => Math.Abs(a - b) < 1e-4f);
        Assert.Equal([0.5f, 0.5f], mixed.Segments.Select(segment => segment.Hit!.Value.Time));
    }

    [Fact]
    public void Still_stance_holds_the_first_frame_and_takes_poses()
    {
        var stance = CreateBend(end: 0.6f);
        stance = stance with { Clip = stance.Clip with { Numbers = [new("Opacity", new(1, [0, 1], [0.5f, 1]))] } };

        var still = _shaper.Stand(Model, stance, new() { Length = 3, HasHit = true });

        Assert.Equal((3, 1, 0), (still.Clip.Duration, still.SpeedFactor, still.MovementSpeed));
        Assert.Equal(new(1.5f, MoveTiming.Hit), Assert.Single(still.Clip.Markers));
        Assert.All(Assert.Single(still.Clip.Numbers).Curve.Points, value => Assert.Equal(0.5f, value));
        foreach (var time in new[] { 0, 1.3f, 3 })
            Compare(Pose(stance, 0), Pose(still, time), 1e-3f);
        var posed = _shaper.Shape(Model, "victory", still, new() { Poses = [new(1.5f, [new PosedBone("Spine") { Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f) }])] });
        Assert.InRange(Vector3.Distance(Pose(posed, 1.5f)[LeftHand], Pose(still, 1.5f)[LeftHand]), 0.1f, 0.5f);
        Compare(Pose(still, 0.5f), Pose(posed, 0.5f), 1e-3f);
        Assert.Empty(_shaper.Stand(Model, stance, new() { Length = 1 }).Clip.Markers);
    }

    [Theory]
    [InlineData(2.2f, 0.55f, 0.5f)] // Dwa trochę wolniejsze oddechy.
    [InlineData(0.8f, 0.4f, 0.5f)] // Jeden szybszy.
    [InlineData(0.4f, 0.2f, 0.2f)] // Tylko początek i z powrotem.
    public void Living_stance_breathes_and_ends_the_way_it_starts(float length, float time, float source)
    {
        var stance = CreateBend();

        var alive = _shaper.Stand(Model, stance, new() { Length = length, Breathes = true });

        Assert.Equal(length, alive.Clip.Duration);
        Compare(Pose(stance, source), Pose(alive, time), 0.03f);
        Compare(Pose(stance, 0), Pose(alive, 0), 1e-3f);
        Compare(Pose(stance, 0), Pose(alive, length), 1e-3f);
    }

    [Fact]
    public void Move_cannot_come_from_a_unit_without_arms()
    {
        var snake = CreateModel(Names[..3], Places[..3], 1);
        Assert.Throws<InvalidDataException>(() => _shaper.Transfer(Model, CreateStance(), snake, CreateStance(), "attack00", CreateStance()));
    }

    /// <summary>Dwa razy większy człowiek z rękami na boki, bez włóczni i z innymi nazwami tułowia.</summary>
    private static ModelContent CreateGiant()
    {
        Vector3[] places = [.. Places[..^1]];
        foreach (var (first, side) in new[] { (3, 1), (6, -1) })
            (places[first + 1], places[first + 2]) = (places[first] + new Vector3(0.3f * side, 0, 0), places[first] + new Vector3(0.6f * side, 0, 0));
        return CreateModel([.. Names[..^1].Select(name => name == "Hip" ? "Pelvis" : name)], places, 2);
    }

    /// <summary>Bez ścieżek w klipie każda kość stoi tam, gdzie w siatce.</summary>
    private static AnimationContent CreateStance() => new(new("idle00", 1, 0.05f, [], [], []), 1, 0, []);

    private static MovePose Turn(float time, string bone, Vector3 axis, float angle) => new(time, [new PosedBone(bone) { Turn = Quaternion.CreateFromAxisAngle(axis, angle) }]);

    private static ModelAnimation Key(string name) => new(name, "", new("", name, []));

    /// <summary>Krok trwa pół sekundy: nogi wychylają się raz w przód i raz w tył, a cały szkielet idzie w stronę -Y.</summary>
    private static AnimationContent CreateWalk()
    {
        float[] times = [.. Enumerable.Range(0, 21).Select(i => i / 40f)];
        return new(new("move", 0.5f, 0.025f, [new("Global", new(1, [0, 0.5f], [0, 0, 0, 0, -1.5f, 0]), Empty, Empty), Swing("L_Thigh", 1), Swing("R_Thigh", -1), .. Names.Where(name => name is not ("Global" or "L_Thigh" or "R_Thigh")).Select(Stay)], [], []), 1, 3, []);

        BoneTrack Swing(string bone, int side) => Stay(bone) with { Rotation = new(1, times, [.. times.Select(time => Quaternion.CreateFromAxisAngle(Vector3.UnitX, side * 0.5f * MathF.Sin(time * 4 * MathF.PI))).SelectMany(turn => (float[])[turn.X, turn.Y, turn.Z, turn.W])]) };

        static BoneTrack Stay(string bone) => Skeleton.Bones.First(known => known.Name == bone).Rest.Position is var place ? new(bone, new(1, [0, 0.5f], [place.X, place.Y, place.Z, place.X, place.Y, place.Z]), Empty, Empty) : null!;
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

    private static ModelContent CreateModel(string[] names, Vector3[] places, float size) => new("Dawca", [], default, default, [])
    {
        Skeleton = new("Dawca", [.. names.Select((name, i) => new Bone(name, Parents[i],
            new((Parents[i] < 0 ? places[i] : places[i] - places[Parents[i]]) * size, Quaternion.Identity, Matrix4x4.Identity), Matrix4x4.CreateTranslation(-places[i] * size)))]),
    };
}
