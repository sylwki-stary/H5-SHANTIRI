using System.Numerics;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class BattleStageTests
{
    private static readonly BattleTile Home = new(3, 5), Foe = new(8, 5);

    [Fact]
    public void Tiles_and_points_match_both_ways()
    {
        Assert.Equal(12 * 10, BattleField.Tiles.Count());
        Assert.All(BattleField.Tiles, tile => Assert.Equal(tile, BattleField.FindTile(BattleField.FindCenter(tile))));
        Assert.Equal(new Vector2(-11, -9), BattleField.FindCenter(new(2, 1)));
        Assert.Equal(new Vector2(11, 9), BattleField.FindCenter(new(13, 10)));
        // Duża jednostka stoi na polu z największymi współrzędnymi, a jej środek jest na skrzyżowaniu czterech.
        Assert.Equal(new Vector2(-10, -8), BattleField.FindCenter(new(3, 2), 2));
        Assert.Equal(new BattleTile(3, 2), BattleField.Clamp(new(-5, 0), 2));
        Assert.False(BattleField.Fits(new(2, 2), 2));
    }

    [Theory]
    [InlineData(1, 1, 8)]
    [InlineData(1, 2, 12)]
    [InlineData(2, 1, 12)]
    [InlineData(2, 2, 16)]
    public void Ring_goes_around_the_target_without_overlapping_it(int targetSize, int size, int count)
    {
        var target = new BattleTile(7, 6);

        var ring = BattleField.GetRing(target, targetSize, size);

        Assert.Equal(count, ring.Distinct().Count());
        Assert.Equal(count, ring.Count);
        Assert.All(ring, tile => Assert.False(BattleField.Overlap(tile, size, target, targetSize)));
        Assert.All(ring, tile => Assert.Contains(BattleField.GetCells(tile, size), own => BattleField.GetCells(target, targetSize).Any(other => Math.Abs(own.X - other.X) <= 1 && Math.Abs(own.Y - other.Y) <= 1)));
    }

    [Theory]
    [InlineData(5, 0, true)]
    [InlineData(6, 0, false)]
    [InlineData(3, 3, true)]
    [InlineData(4, 4, false)]
    [InlineData(4, 2, true)]
    public void Speed_buys_straight_steps_for_two_and_diagonal_for_three(int x, int y, bool reaches)
    {
        var reach = BattleReach.Find(new(4, 4), 1, 5, false, null);

        Assert.Equal(reaches, reach.Contains(new(4 + x, 4 + y)));
    }

    [Fact]
    public void Walkers_go_around_the_enemy_and_flyers_over_him()
    {
        var walker = BattleReach.Find(new(5, 5), 1, 4, false, (new(6, 5), 1));
        var flyer = BattleReach.Find(new(5, 5), 1, 4, true, (new(6, 5), 1));

        Assert.False(walker.Contains(new(6, 5)));
        Assert.False(flyer.Contains(new(6, 5)));
        Assert.Equal([new(5, 5), new(6, 4), new(7, 5)], walker.GetPath(new(7, 5)));
        Assert.Equal([new(5, 5), new(7, 5)], flyer.GetPath(new(7, 5)));
        Assert.DoesNotContain(new(5, 5), walker.Tiles);
    }

    [Fact]
    public void March_turns_walks_and_faces_the_enemy_again()
    {
        var stage = CreateStage();

        Assert.True(stage.March(BattleSide.Left, new(3, 8)));

        // Trzy pola w głąb po 2 jednostki, prędkość 4 na sekundę: ćwierć obrotu 125 ms, droga 1500 ms, ćwierć obrotu 125 ms.
        Assert.Equal(["idle00"], stage.Advance(0.05f).Select(cue => cue.Name).Distinct());
        Assert.Equal("move", stage.Advance(0.1f).Single().Name);
        stage.Advance(0.725f);
        var walking = stage.GetActors()[0];
        AssertNear(new(-9, 2), walking.Place, 0.02f); // połowa drogi z (-9, -1) do (-9, 5)
        AssertFaces(new(0, 1), walking.Place);
        Assert.True(stage.IsBusy);
        Assert.False(stage.March(BattleSide.Left, Home));
        stage.Advance(0.9f);
        Assert.False(stage.IsBusy);
        Assert.Equal(new(3, 8), stage.GetTile(BattleSide.Left));
        AssertNear(new(-9, 5), stage.GetActors()[0].Place);
        AssertFaces(new(1, 0), stage.GetActors()[0].Place);
    }

    [Fact]
    public void Attack_hits_on_the_marker_and_gets_an_answer()
    {
        var stage = CreateStage();
        var tile = stage.FindStrikeTile(BattleSide.Left, BattleField.FindCenter(Foe) + new Vector2(-1, 0));
        Assert.Equal(new BattleTile(7, 5), tile);

        Assert.True(stage.Attack(BattleSide.Left, tile!.Value));

        var cues = Play(stage);
        // Cztery pola prosto przed siebie to 2 s, a obie jednostki już na siebie patrzą. Cios trafia po 0,4 s, a odwet rusza sekundę później.
        AssertCue(cues, BattleSide.Left, "attack00", 2);
        AssertCue(cues, BattleSide.Right, "hit", 2.4f);
        AssertCue(cues, BattleSide.Right, "attack00", 3.4f);
        AssertCue(cues, BattleSide.Left, "hit", 3.8f);
        Assert.All(stage.GetActors(), actor => Assert.Same(actor.Unit.Find("idle00"), actor.Move));
        AssertFaces(new(1, 0), stage.GetActors()[0].Place);
        AssertFaces(new(-1, 0), stage.GetActors()[1].Place);
    }

    [Fact]
    public void Only_the_last_of_many_hits_kills_and_the_body_stays()
    {
        var stage = CreateStage(hits: [0.2f, 0.5f]);
        stage.Put(BattleSide.Left, new(7, 5));

        stage.Attack(BattleSide.Left, new(7, 5), kills: true);

        var cues = Play(stage);
        AssertCue(cues, BattleSide.Right, "hit", 0.2f);
        AssertCue(cues, BattleSide.Right, "death", 0.5f);
        Assert.DoesNotContain(cues, cue => cue is { Side: BattleSide.Right, Name: "attack00" });
        Assert.True(stage.IsDead(BattleSide.Right));
        Assert.Equal(1, stage.GetActors()[1].Time); // ostatnia klatka
        Assert.False(stage.Attack(BattleSide.Left, new(7, 5)));
        Assert.True(stage.FindReach(BattleSide.Left).Contains(Foe));
        stage.Revive();
        Assert.False(stage.IsDead(BattleSide.Right));
    }

    [Fact]
    public void Strike_tile_follows_the_mouse_and_falls_back_to_one_within_reach()
    {
        var stage = CreateStage(speed: 4);

        // Z prawej strony celu jest za daleko, więc zostaje najbliższe ustawienie, do którego jednostka dojdzie.
        var tile = stage.FindStrikeTile(BattleSide.Left, BattleField.FindCenter(Foe) + new Vector2(1, 0.1f));

        Assert.NotNull(tile);
        Assert.True(stage.FindReach(BattleSide.Left).Contains(tile.Value));
        Assert.Null(CreateStage(speed: 2).FindStrikeTile(BattleSide.Left, default));
    }

    [Fact]
    public void Only_waiting_blends_with_walking_and_small_moves()
    {
        Assert.Equal((300, 300, 0, 0, 0), (BattleMoves.FindBlend("idle00", "move"), BattleMoves.FindBlend("hit", "idle00"), BattleMoves.FindBlend("idle00", "attack00"),
            BattleMoves.FindBlend("move", "attack00"), BattleMoves.FindBlend("idle00", "idle00")));
        var stage = CreateStage();
        stage.Play(BattleSide.Left, "hit");

        stage.Advance(1 + 0.15f);

        var actor = stage.GetActors()[0];
        Assert.Same(actor.Unit.Find("hit"), actor.Last);
        Assert.Equal(1, actor.LastTime);
        Assert.Equal(0.5f, actor.Weight, 0.01f);
        stage.Advance(0.2f);
        Assert.Null(stage.GetActors()[0].Last);
    }

    [Fact]
    public void Missing_moves_take_as_long_as_the_game_assumes()
    {
        Assert.Equal((2000, 1000), (BattleMoves.FindLength(null), BattleMoves.FindHits(null).Single()));
        // Bez znacznika trafienie jest w połowie, a tempo klipu skraca wszystko.
        var fast = CreateMove(2) with { SpeedFactor = 2 };
        Assert.Equal((1000, 500), (BattleMoves.FindLength(fast), BattleMoves.FindHits(fast).Single()));
        Assert.False(CreateStage().Play(BattleSide.Left, "victory"));
    }

    [Fact]
    public void Mouse_finds_the_unit_by_its_box_or_its_tile()
    {
        var stage = CreateStage();
        var enemy = BattleField.FindCenter(Foe);
        // Promień z góry i z przodu przechodzi przez pudełko nad sąsiednim polem.
        var chest = new SceneRay(new(enemy.X, enemy.Y - 10, 11), new(0, 1, -1));

        Assert.Equal(BattleSide.Right, stage.Point(chest)!.Side);
        Assert.Equal(enemy.Y - 0.5f, stage.Point(chest)!.Point.Y, 0.01f);
        Assert.Equal(BattleSide.Right, stage.Point(new(new(enemy.X + 0.9f, enemy.Y, 5), -Vector3.UnitZ))!.Side);
        Assert.Null(stage.Point(new(new(0, 0, 5), -Vector3.UnitZ))!.Side);
        Assert.Null(stage.Point(new(new(0, 0, 5), Vector3.UnitX)));
    }

    [Fact]
    public void Line_steps_sideways_as_late_as_possible_and_widens_for_big_units()
    {
        Assert.Equal([new(3, 2), new(4, 3)], BattleField.GetLine(new(2, 2), new(4, 3), 1).OrderBy(tile => tile.X));
        Assert.Equal([new(1, 5), new(1, 6), new(2, 5), new(2, 6)], BattleField.GetLine(new(2, 5), new(1, 5), 2).OrderBy(tile => (tile.X, tile.Y)));
        Assert.Empty(BattleField.GetLine(new(2, 2), new(2, 2), 1));
    }

    [Fact]
    public void Flyer_rises_above_the_enemy_on_its_way()
    {
        var stage = CreateStage(speed: 9, flies: true);

        Assert.True(stage.March(BattleSide.Left, new(12, 5)));

        stage.Advance(2.25f);
        Assert.Equal(2, stage.GetActors()[0].Place.Translation.Z, 0.05f);
        while (stage.IsBusy)
            stage.Advance(0.1f);
        AssertNear(BattleField.FindCenter(new(12, 5)), stage.GetActors()[0].Place);
    }

    [Fact]
    public void Teleporting_unit_vanishes_and_appears_beside_the_enemy()
    {
        var stage = CreateStage(jumps: true);
        var start = stage.GetActors()[0].Place.Translation;

        Assert.True(stage.Attack(BattleSide.Left, new(7, 5), retaliates: false));

        var cues = stage.Advance(0.3f);
        Assert.Equal("moveStart", Assert.Single(cues, cue => cue.Side == BattleSide.Left).Name);
        Assert.Equal(start, stage.GetActors()[0].Place.Translation);
        var later = Play(stage);
        AssertCue(later, BattleSide.Left, "moveEnd", 0.4f); // w chwili „action” ruchu moveStart
        AssertCue(later, BattleSide.Left, "attack00", 0.6f);
        Assert.DoesNotContain(later, cue => cue.Name == "move");
        AssertNear(BattleField.FindCenter(new(7, 5)), stage.GetActors()[0].Place);
    }

    private static List<(BattleSide Side, string Name, float Time)> Play(BattleStage stage)
    {
        var found = new List<(BattleSide, string, float)>();
        for (var i = 0; stage.IsBusy; i++)
        {
            Assert.True(i < 10000, "Rozkaz się nie kończy.");
            found.AddRange(stage.Advance(0.01f).Select(cue => (cue.Side, cue.Name, stage.Time - cue.Elapsed)));
        }
        stage.Advance(0.5f);
        return found;
    }

    private static void AssertCue(List<(BattleSide Side, string Name, float Time)> cues, BattleSide side, string name, float time) =>
        Assert.Equal(time, cues.Single(cue => cue.Side == side && cue.Name == name).Time, 0.02f);

    private static void AssertNear(Vector2 expected, Matrix4x4 place, float tolerance = 0.001f)
    {
        Assert.Equal(expected.X, place.Translation.X, tolerance);
        Assert.Equal(expected.Y, place.Translation.Y, tolerance);
    }

    /// <summary>Model bez obrotu patrzy w stronę ujemnych Y.</summary>
    private static void AssertFaces(Vector2 expected, Matrix4x4 place)
    {
        var front = Vector3.TransformNormal(-Vector3.UnitY, place);
        Assert.Equal(1, Vector2.Dot(expected, new(front.X, front.Y)), 0.001f);
    }

    private static BattleStage CreateStage(int speed = 5, bool flies = false, bool jumps = false, float[]? hits = null)
    {
        var model = new ModelContent("unit", [], new(-0.5f, -0.5f, 0), new(0.5f, 0.5f, 2), []);
        var moves = new Dictionary<string, AnimationContent>
        {
            ["idle00"] = CreateMove(2), ["move"] = CreateMove(1) with { MovementSpeed = 4 }, ["attack00"] = CreateMove(1, hits ?? [0.4f]), ["hit"] = CreateMove(1), ["moveStart"] = CreateMove(1, 0.4f), ["moveEnd"] = CreateMove(1, 0.2f), ["death"] = CreateMove(1),
        };
        var unit = new BattleUnit("unit", model, moves, 1, speed, flies, jumps);
        return new(unit, Home, unit, Foe, new(1));
    }

    private static AnimationContent CreateMove(float duration, params float[] hits) => new(new("", duration, 0, [], [], [.. hits.Select(time => new ClipMarker(time, "action"))]), 1, 0, []);
}
