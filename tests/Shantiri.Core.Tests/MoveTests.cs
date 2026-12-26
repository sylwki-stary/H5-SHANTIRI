using Shantiri.Core;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class MoveTests : IDisposable
{
    private const string Unit = "Characters/Peasant.(Character).xdb";
    private static readonly MotionCurve Empty = new(0, [], []);

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Each_phase_has_its_own_tempo_and_the_hit_stays_at_its_pose()
    {
        var clip = CreateClip(2, (0.2f, "B_cut"), (1, "action"));
        var timing = new MoveTiming(clip, new() { Windup = 0.5f, Strike = 2, Back = 4, Tempo = 2 });

        // 0,86 s zamachu, 0,24 s uderzenia i 0,9 s powrotu.
        Assert.Equal(0.86f / 1 + 0.24f / 4 + 0.9f / 8, timing.Duration, 1e-4f);
        Assert.Equal(0.86f + 0.14f / 4, timing.Markers.Single(marker => marker.Marker.Text == "action").Marker.Time, 1e-4f);
        Assert.Equal(0.2f, timing.Markers[0].Marker.Time, 1e-4f);
        Assert.Equal(1, timing.ToSource(timing.ToNew(1)), 1e-4f);
        Assert.True(timing.HasHit);
    }

    [Fact]
    public void Move_without_a_hit_ignores_the_phases()
    {
        var timing = new MoveTiming(CreateClip(1), new() { Windup = 3, Strike = 3, Back = 3 });

        Assert.False(timing.HasHit);
        Assert.Null(timing.StrikeRange);
        Assert.Equal(1, timing.Duration, 1e-5f);
    }

    [Fact]
    public void Reversed_move_swaps_its_cuts_and_moved_markers_follow_the_source_clip()
    {
        // Znacznik za końcem klipu zostaje za końcem, a po odwróceniu znika.
        var clip = CreateClip(2, (0.5f, "B_cut"), (1.5f, "action"), (3, "E_cut"));
        var edit = new MoveEdit().MoveMarker(1, 1.2f).MoveMarker(1, 1);

        Assert.Equal([0.5f, 1, 3], new MoveTiming(clip, edit).Markers.Select(marker => marker.Marker.Time));
        var reversed = new MoveTiming(clip, edit with { IsReversed = true });
        Assert.Equal(["action", "E_cut"], reversed.Markers.Select(marker => marker.Marker.Text));
        Assert.Equal([1, 1.5f], reversed.Markers.Select(marker => marker.Marker.Time), (a, b) => Math.Abs(a - b) < 1e-4f);
        Assert.Equal([1, 0], reversed.Markers.Select(marker => marker.Index));
    }

    [Fact]
    public void Bone_goes_smoothly_between_the_poses_that_set_it()
    {
        var track = new PoseTrack([Lift(0.8f, "Hand", 2), Lift(0.4f, "Hand", 1), Lift(0.6f, "Head", 1)], 2, isLooped: false);

        Assert.Equal([0, 0, 0.5f, 1, 1.5f, 2, 1, 0], new[] { 0, 0.15f, 0.275f, 0.4f, 0.6f, 0.8f, 0.925f, 1.05f }.Select(time => MathF.Round(track.Find("Hand", time).Move.Z, 3)));
        Assert.Equal(BoneOffset.None, track.Find("Foot", 0.4f));
        // Poza bez kości przywraca w tym miejscu ruch z gry.
        var stopped = new PoseTrack([Lift(0.4f, "Hand", 1), new(0.6f, []), Lift(0.8f, "Hand", 2)], 2, isLooped: false);
        Assert.Equal(0, stopped.Find("Hand", 0.6f).Share);
        // Dołożona poza niczego nie zmienia.
        Assert.Equal(1.5f, track.Read(0.6f).Bones.Single(bone => bone.Bone == "Hand").Move.Z, 1e-4f);
    }

    [Fact]
    public void Pose_at_the_edge_returns_before_it_unless_it_holds()
    {
        Assert.Equal(0, new PoseTrack([Lift(0.1f, "Hand", 1)], 1, isLooped: false).Find("Hand", 0).Share);
        Assert.Equal(1, new PoseTrack([Lift(0, "Hand", 1)], 1, isLooped: false).Find("Hand", 0).Share);
        var held = new PoseTrack([Lift(0.5f, "Hand", 1) with { Holds = true }], 1, isLooped: false);
        Assert.Equal((1, 1), (held.Find("Hand", 0).Share, held.Find("Hand", 1).Share));
        // Poza, która po przycięciu wypadła poza ruch, czeka.
        Assert.Empty(new PoseTrack([Lift(-0.1f, "Hand", 1), Lift(1.1f, "Hand", 1)], 1, isLooped: false).Bones);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Looped_move_ends_the_way_it_starts(bool holds)
    {
        var track = new PoseTrack([Lift(0.1f, "Hand", 1) with { Holds = holds }, Lift(0.9f, "Hand", 3)], 1, isLooped: true);

        Assert.Equal(track.Find("Hand", 0).Move.Z, track.Find("Hand", 1).Move.Z, 1e-4f);
        Assert.Equal(holds ? 2 : 0, track.Find("Hand", 0).Move.Z, 1e-4f);
        Assert.Equal(1, new PoseTrack([Lift(0.5f, "Hand", 1) with { Holds = true }], 1, isLooped: true).Find("Hand", 0.05f).Share, 1e-4f);
    }

    private static MovePose Lift(float time, string bone, float height) => new(time, [new PosedBone(bone) { Move = new(0, 0, height) }]);

    [Fact]
    public void Move_that_went_back_to_the_original_disappears()
    {
        var edits = Create().Set("attack", new() { Power = 1.4f }).Set("move", new());

        Assert.Equal(["attack"], edits.Moves.Keys);
        Assert.Equal(edits, Create().Set("attack", new() { Power = 1.4f }));
        Assert.NotEqual(edits, edits with { Reach = KitReach.OnlyHere });
        Assert.Equal(Create(), edits.Set("attack", new() { HoldsFeet = false }));
    }

    [Fact]
    public void New_move_stays_until_it_is_removed()
    {
        var key = NewMove.Create("victory").Key;
        Assert.True(NewMove.IsNew(key));
        Assert.Equal("victory", NewMove.FindName(key));
        var edits = Create().Set("attack", new() { Power = 2 }).Set(key, new());

        Assert.Equal(["victory"], edits.FindNew());
        Assert.Empty(edits.FindDonors());
        Assert.Equal(["attack"], edits.Remove(key).Moves.Keys);
        Assert.False(NewMove.IsNew("Units/attack.xdb#"));
        var start = edits.Set(key, NewMove.Start);
        Assert.Equal(start, System.Text.Json.JsonSerializer.Deserialize<UnitMoveEdits>(System.Text.Json.JsonSerializer.Serialize(start)));
        Assert.NotEqual(NewMove.Start.Mix, NewMove.Start.Mix with { Length = 2 });
    }

    [Theory]
    [InlineData("taunt_2", true)]
    [InlineData("", false)]
    [InlineData("pięść", false)]
    [InlineData("a/b", false)]
    public void New_move_has_a_name_that_is_safe_in_the_game(string name, bool isValid) => Assert.Equal(isValid, NewMove.IsValidName(name));

    [Fact]
    public void Unit_can_have_many_projects_but_only_one_is_in_the_mod()
    {
        var edits = Create().Set("attack", new() { Power = 1.4f });
        var projects = new MoveProjects().Add("Chłop", edits).Add("Chłop", edits with { Reach = KitReach.OnlyHere }).Add("Łucznik", edits with { Path = "Characters/Archer.(Character).xdb" });
        var (first, second, other) = (projects.Items[0].Id, projects.Items[1].Id, projects.Items[2].Id);

        Assert.Equal(["Chłop", "Chłop 2", "Łucznik"], projects.Open.Select(project => project.Name));
        Assert.All(projects.Items, project => Assert.True(project.IsChanged));
        Assert.Equal(second, projects.FindFor(Unit.ToUpperInvariant())?.Id);
        Assert.Equal(first, projects.Show(first).FindFor(Unit)?.Id);
        Assert.Equal(first, projects.Close(second).FindFor(Unit)?.Id);

        projects = projects.MarkSaved(other, projects.Items[2].Edits).MarkSaved(first, edits);
        Assert.Equal([false, true, false], projects.Items.Select(project => project.IsChanged));
        projects = projects.MarkSaved(second, projects.Items[1].Edits);
        Assert.Equal(second, projects.FindSaved(Unit)?.Id);
        Assert.Equal([true, false, false], projects.Items.Select(project => project.IsChanged));
        Assert.Null(projects.MarkSaved(first, null).FindSaved(Unit));

        // Kopia zapisanego projektu jest tym samym, co w modzie.
        var copied = projects.Add("Kopia", projects.Items[1].Edits);
        Assert.Equal([true, false, false, false], copied.MarkSaved(copied.CurrentId!, copied.Items[3].Edits).Items.Select(project => project.IsChanged));
    }

    [Fact]
    public void Moves_are_remembered_and_a_damaged_file_is_kept_aside()
    {
        var edit = new MoveEdit { Tempo = 1.5f, IsMirrored = true, HoldsWeapon = false, Poses = [Lift(0.3f, "Hand", 0.1f) with { Blend = 0.4f, Holds = true }, new(0.6f, [])] }.MoveMarker(2, 0.75f);
        var session = CreateSession();
        session.Moves = session.Moves.Add("Chłop", Create().Set("attack", edit));
        Assert.Equal(edit, CreateSession().Moves.Items.Single().Edits.Find("attack"));

        Assert.NotEqual(edit, edit.RemovePose(1));
        Assert.False(new MoveEdit { Poses = [new(0, [])] }.IsOriginal);

        var file = Path.Combine(_folder.Path, "Data", "moves.json");
        File.WriteAllText(file, "{ zepsute");
        session = CreateSession();
        Assert.Empty(session.Moves.Items);
        Assert.Equal("{ zepsute", File.ReadAllText(Path.Combine(_folder.Path, "Data", "moves.damaged.json")));
        Assert.Contains(session.Messages.Items, message => message.Text.Contains("moves.damaged.json", StringComparison.Ordinal));
    }

    [Fact]
    public void Joined_moves_are_remembered_and_older_recipes_still_work()
    {
        var edit = new MoveEdit { Mix = new() { From = 0.2f, To = 1, Layer = new("move", MovePart.Legs), Next = ["attack01"] }, FollowsHit = false, SoundShift = -0.1f, EffectShift = 0.3f };
        var session = CreateSession();
        session.Moves = session.Moves.Add("Chłop", Create().Set("attack", edit));
        Assert.Equal(edit, CreateSession().Moves.Items.Single().Edits.Find("attack"));
        Assert.NotEqual(edit, edit with { Mix = edit.Mix with { Next = ["hit"] } });
        Assert.False(new MoveEdit { Mix = new() { Next = ["attack01"] } }.IsOriginal);

        // Przepis z etapu 15a nie zna składania ani przesuwania dźwięku.
        File.WriteAllText(Path.Combine(_folder.Path, "Data", "moves.json"), """{"Units":[{"Path":"UNIT","Moves":{"attack":{"Tempo":1.5}}}]}""".Replace("UNIT", Unit, StringComparison.Ordinal));
        var old = CreateSession().Moves;
        Assert.Equal(new MoveEdit { Tempo = 1.5f }, old.Items.Single().Edits.Find("attack"));
        // Nie zna też projektów, więc każda jednostka dostaje swój, a widać ekran startowy.
        Assert.Equal(("Peasant", true, null, null), (old.Items[0].Name, old.Items[0].IsOpen, old.CurrentId, old.Units));
    }

    [Fact]
    public void Borrowed_moves_and_their_units_are_remembered()
    {
        const string archer = "Characters/Archer.(Character).xdb", footman = "Characters/Footman.(Character).xdb";
        var (strike, walk) = (new BorrowedMove(archer, "a/attack.xdb#1").ToString(), new BorrowedMove(footman, "f/move.xdb").ToString());
        Assert.Equal(new(archer, "a/attack.xdb#1"), BorrowedMove.Parse(strike));
        Assert.Null(BorrowedMove.Parse("a/attack.xdb#1"));

        var edits = Create().Set("attack", new() { Mix = new() { Base = strike, Layer = new(walk, MovePart.Legs), Next = ["hit", strike] } });
        Assert.Equal([archer, footman], edits.FindDonors());
        Assert.False(edits.Find("attack").IsOriginal);
        Assert.NotEqual(edits, Create().Set("attack", new() { Mix = new() { Layer = new(walk, MovePart.Legs), Next = ["hit", strike] } }));

        var session = CreateSession();
        var projects = session.Moves.Add("Chłop", edits);
        session.Moves = projects.Update(projects.CurrentId!, project => project with { Donors = [archer], Saved = edits });
        var read = CreateSession().Moves;
        Assert.Equal(edits, read.Items.Single().Edits);
        // Samo dodanie jednostki nie zmienia ruchów, a kopia projektu ma je pod ręką tak samo.
        Assert.False(read.Items[0].IsChanged);
        var copy = read.Copy(read.Items[0]).Items[1];
        Assert.Equal(("Chłop 2", archer, null), (copy.Name, Assert.Single(copy.Donors), copy.Saved));
    }

    private static ClipContent CreateClip(float duration, params (float Time, string Text)[] markers) =>
        new("ruch", duration, 0.04f, [new("Root", Empty, Empty, Empty)], [], [.. markers.Select(marker => new ClipMarker(marker.Time, marker.Text))]);

    private static UnitMoveEdits Create() => new(Unit, new Dictionary<string, MoveEdit>());

    private CoreSession CreateSession() => new([], new SettingsStore(Path.Combine(_folder.Path, "Data")));
}
