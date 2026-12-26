using Shantiri.Assets.Exchange;
using Shantiri.Assets.Moves;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ExchangeFixture;

namespace Shantiri.Assets.Tests;

/// <summary>Zapis zmienionych ruchów. Sam ruch liczy moduł Animation i sprawdzają go jego testy.</summary>
public sealed class MoveStudioTests : IDisposable
{
    private const string Walk = "Units/Anims/move.xdb", Attack = "Units/Anims/attack.xdb";
    private const string Id = "00000000-0000-0000-0000-00000000000";

    private readonly ExchangeFixture _game = new();
    private readonly MoveStudio _studio = new(new FastShaper());

    public MoveStudioTests()
    {
        _game.AddText(Set, "<AnimSet><animations><Item><Kind>move</Kind><Anim href=\"Anims/move.xdb#xpointer(/BasicSkelAnim)\"/></Item><Item><Kind>attack00</Kind><Anim href=\"Anims/attack.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        _game.AddText(Walk, $"<BasicSkelAnim><uid>{Id}3</uid><MovementSpeed>4</MovementSpeed></BasicSkelAnim>");
        _game.AddText(Attack, $"<BasicSkelAnim><uid>{Id}4</uid></BasicSkelAnim>");
        _game.Game.AddLoose($"bin/Animations/{Id}4", GrannyWriter.WriteClip(ContentTests.CreateClip().ToArray(), CreateClip("attack", 2) with { Markers = [new(1, "action")] }, "Root"));
    }

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Saved_moves_are_what_the_preview_shows_and_always_start_from_the_original()
    {
        var (library, unit) = Open();
        var edits = Create(KitReach.Everywhere).Set(Key(unit, "move"), new() { Tempo = 2 }).Set(Key(unit, "attack00"), new() { Tempo = 0.5f });
        var check = _studio.Check(library, unit, edits);
        Assert.Equal(["Twin"], check.Sharers);
        Assert.Empty(check.Blocked);
        Assert.False(check.IsInGame || check.IsSaved);

        _studio.Save(library, unit, edits, _game.Mod);

        (library, unit) = Open();
        Assert.Equal((0.5f, 8), Play(library, "move"));
        Assert.Equal((4, 0), Play(library, "attack00"));
        Assert.Equal(2, ReadMarker(library));
        check = _studio.Check(library, unit, edits);
        Assert.True(check.IsInGame && check.IsSaved);
        // W zakładce oryginałem dalej jest plik z gry.
        Assert.Equal(1, _studio.Show(library, unit, Find(unit, "move"), new()).Clip.Duration);

        // Drugi zapis nie nakłada się na pierwszy, a ruch bez zmian znika z moda.
        edits = edits.Set(Key(unit, "move"), new()).Set(Key(unit, "attack00"), new() { Tempo = 2 });
        _studio.Save(library, unit, edits, _game.Mod);
        (library, unit) = Open();
        Assert.Equal((1, 4), Play(library, "move"));
        Assert.Equal((1, 0), Play(library, "attack00"));

        Assert.Single(_studio.Restore(library, unit));
        (library, unit) = Open();
        Assert.Equal((2, 0), Play(library, "attack00"));
        Assert.False(_studio.Check(library, unit, edits).IsSaved);
    }

    [Fact]
    public void Two_names_of_one_clip_cannot_differ()
    {
        _game.AddText(Attack, $"<BasicSkelAnim><uid>{Id}3</uid></BasicSkelAnim>");
        var (library, unit) = Open();
        var edits = Create(KitReach.Everywhere).Set(Key(unit, "move"), new() { Power = 2 }).Set(Key(unit, "attack00"), new() { Power = 3 });

        Assert.Contains("ten sam klip", Assert.Single(_studio.Check(library, unit, edits).Blocked));
        Assert.Throws<InvalidDataException>(() => _studio.Save(library, unit, edits, _game.Mod));
        Assert.Empty(_studio.Check(library, unit, edits.Set(Key(unit, "attack00"), new() { Power = 2 })).Blocked);
    }

    [Fact]
    public void Move_can_change_for_one_unit_only()
    {
        // Oba ruchy to w grze jeden klip, a własne kopie mogą się różnić.
        _game.AddText(Attack, $"<BasicSkelAnim><uid>{Id}3</uid></BasicSkelAnim>");
        var (library, unit) = Open();
        var edits = Create(KitReach.Ask).Set(Key(unit, "move"), new() { Tempo = 2 }).Set(Key(unit, "attack00"), new() { Tempo = 0.5f });
        Assert.Throws<InvalidDataException>(() => _studio.Save(library, unit, edits, _game.Mod));

        edits = edits with { Reach = KitReach.OnlyHere };
        Assert.Empty(_studio.Check(library, unit, edits).Blocked);
        var files = _studio.Save(library, unit, edits, _game.Mod);
        // Z plików gry zmienia się tylko postać, bo po jej ścieżce gra poznaje jednostkę.
        Assert.Equal([Hero], files.Where(file => library.GetFile(file) is not null));

        for (var i = 0; i < 2; i++)
        {
            (library, unit) = Open();
            Assert.Equal((0.5f, 8), Play(library, "move"));
            Assert.Equal((2, 0), Play(library, "attack00"));
            Assert.Equal((1, 4), Play(library, "move", Twin));
            Assert.Equal((1, 0), Play(library, "attack00", Twin));
            var check = _studio.Check(library, unit, edits);
            Assert.True(check.IsInGame && check.IsSaved);
            Assert.Equal(files, _studio.Save(library, unit, edits, _game.Mod));
        }

        // Po zmianie wyboru nie zostają stare kopie.
        edits = edits.Set(Key(unit, "attack00"), new()) with { Reach = KitReach.Everywhere };
        _studio.Save(library, unit, edits, _game.Mod);
        (library, unit) = Open();
        Assert.Equal((0.5f, 8), Play(library, "move"));
        Assert.Equal((0.5f, 8), Play(library, "move", Twin));
        Assert.All(files.Where(file => file != Hero), file => Assert.Null(library.GetFile(file)));
        Assert.Single(_studio.Restore(library, unit));
        Assert.Equal((1, 4), Play(Open().Item1, "move"));
    }

    [Fact]
    public void Copy_for_one_unit_never_drops_what_another_view_saved()
    {
        _game.Export();
        _game.Edit(scene => scene with { Animations = [.. scene.Animations, scene.Animations[0] with { Name = "happy" }] });
        _game.Exchange.Save(_game.Import(), _game.Mod, ImportTarget.Everywhere);
        var (library, unit) = Open();
        var edits = Create(KitReach.OnlyHere).Set(Key(unit, "attack00"), new() { Tempo = 2 });

        Assert.Contains("Hero.(AnimSet).xdb", Assert.Single(_studio.Check(library, unit, edits).Blocked));
        Assert.Empty(_studio.Check(library, unit, edits with { Reach = KitReach.Everywhere }).Blocked);
    }

    private static UnitMoveEdits Create(KitReach reach) => new(Hero, new Dictionary<string, MoveEdit>()) { Reach = reach };

    private (IResourceLibrary, MoveUnit) Open()
    {
        var library = _game.Load();
        return (library, _studio.Open(library, library.GetFile(Hero)!));
    }

    private static ModelAnimation Find(MoveUnit unit, string name) => unit.Animations.Single(animation => animation.Name == name);

    private static string Key(MoveUnit unit, string name) => Find(unit, name).Key;

    private static AnimationContent Read(IResourceLibrary library, string name, string unit = Hero)
    {
        var file = library.GetFile(unit)!;
        return library.ReadAnimation(library.FindAnimations(file, library.ReadObject(file)).First(animation => animation.Name == name));
    }

    /// <summary>Długość klipu i prędkość marszu tak, jak widzi je gra.</summary>
    private static (float, float) Play(IResourceLibrary library, string name, string unit = Hero) => Read(library, name, unit) is var content ? (content.Clip.Duration, content.MovementSpeed) : default;

    private static float ReadMarker(IResourceLibrary library) => Read(library, "attack00").Clip.Markers.Single(marker => marker.Text == "action").Time;

    /// <summary>Zmienia samo tempo, bez liczenia pozy.</summary>
    private sealed class FastShaper : IMoveShaper
    {
        public MoveAbilities Check(ModelContent model) => new(true, true, true);

        public AnimationContent Shape(ModelContent model, string name, AnimationContent original, MoveEdit edit)
        {
            if (edit.IsOriginal)
                return original;
            var clip = original.Clip;
            return original with
            {
                MovementSpeed = original.MovementSpeed * edit.Tempo,
                Clip = clip with
                {
                    Duration = clip.Duration / edit.Tempo,
                    Tracks = [.. clip.Tracks.Select(track => track with { Position = Scale(track.Position), Rotation = Scale(track.Rotation) })],
                    Markers = [.. clip.Markers.Select(marker => marker with { Time = marker.Time / edit.Tempo })],
                },
            };

            MotionCurve Scale(MotionCurve curve) => curve with { Knots = [.. curve.Knots.Select(knot => knot / edit.Tempo)] };
        }
    }
}
