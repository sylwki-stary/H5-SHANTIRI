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
    public void Library_forgets_moves_that_went_back_to_the_original()
    {
        var edits = new MoveLibrary().Find(Unit).Set("attack", new() { Power = 1.4f }).Set("move", new());
        Assert.Equal(["attack"], edits.Moves.Keys);

        var library = new MoveLibrary().Set(edits);
        Assert.Equal(1.4f, library.Find(Unit.ToUpperInvariant()).Find("attack").Power);
        Assert.Empty(library.Set(edits.Set("attack", new() { HoldsFeet = false })).Units);
    }

    [Fact]
    public void Moves_are_remembered_and_a_damaged_file_is_kept_aside()
    {
        var edit = new MoveEdit { Tempo = 1.5f, IsMirrored = true, HoldsWeapon = false }.MoveMarker(2, 0.75f);
        var session = CreateSession();
        session.Moves = session.Moves.Set(session.Moves.Find(Unit).Set("attack", edit));
        Assert.Equal(edit, CreateSession().Moves.Find(Unit).Find("attack"));

        var file = Path.Combine(_folder.Path, "Data", "moves.json");
        File.WriteAllText(file, "{ zepsute");
        session = CreateSession();
        Assert.Empty(session.Moves.Units);
        Assert.Equal("{ zepsute", File.ReadAllText(Path.Combine(_folder.Path, "Data", "moves.damaged.json")));
        Assert.Contains(session.Messages.Items, message => message.Text.Contains("moves.damaged.json", StringComparison.Ordinal));
    }

    [Fact]
    public void Joined_moves_are_remembered_and_older_recipes_still_work()
    {
        var edit = new MoveEdit { Mix = new() { From = 0.2f, To = 1, Layer = new("move", MovePart.Legs), Next = ["attack01"] }, FollowsHit = false, SoundShift = -0.1f, EffectShift = 0.3f };
        var session = CreateSession();
        session.Moves = session.Moves.Set(session.Moves.Find(Unit).Set("attack", edit));
        Assert.Equal(edit, CreateSession().Moves.Find(Unit).Find("attack"));
        Assert.NotEqual(edit, edit with { Mix = edit.Mix with { Next = ["hit"] } });
        Assert.False(new MoveEdit { Mix = new() { Next = ["attack01"] } }.IsOriginal);

        // Przepis z etapu 15a nie zna składania ani przesuwania dźwięku.
        File.WriteAllText(Path.Combine(_folder.Path, "Data", "moves.json"), """{"Units":[{"Path":"UNIT","Moves":{"attack":{"Tempo":1.5}}}]}""".Replace("UNIT", Unit, StringComparison.Ordinal));
        Assert.Equal(new MoveEdit { Tempo = 1.5f }, CreateSession().Moves.Find(Unit).Find("attack"));
    }

    private static ClipContent CreateClip(float duration, params (float Time, string Text)[] markers) =>
        new("ruch", duration, 0.04f, [new("Root", Empty, Empty, Empty)], [], [.. markers.Select(marker => new ClipMarker(marker.Time, marker.Text))]);

    private CoreSession CreateSession() => new([], new SettingsStore(Path.Combine(_folder.Path, "Data")));
}
