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
        Assert.Equal(1, _studio.Show(library, unit, Find(unit, "move"), new()).Content.Clip.Duration);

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

    [Theory]
    [InlineData(KitReach.OnlyHere)]
    [InlineData(KitReach.Everywhere)]
    public void Sound_and_effect_move_with_the_hit(KitReach reach)
    {
        AddSoundAndEffect();
        var (library, unit) = Open();
        // Trafienie wypadało w 1 s, a przy połowie tempa wypada w 2 s.
        var edits = Create(reach).Set(Key(unit, "attack00"), new() { Tempo = 0.5f, EffectShift = 0.25f });
        var shown = _studio.Show(library, unit, Find(unit, "attack00"), edits.Find(Key(unit, "attack00"))).Content;
        Assert.Equal((1.1f, 1.45f), (FindPulse(shown.Sound!), shown.Effect!.Lights.Single().Timing.Offset));

        _studio.Save(library, unit, edits, _game.Mod);
        (library, unit) = Open();
        var saved = Read(library, "attack00");
        Assert.Equal((1.1f, 1.45f), (FindPulse(saved.Sound!), saved.Effect!.Lights.Single().Timing.Offset));
        Assert.Equal((0.5f, 30), (saved.Sound!.Volume, saved.Sound.MaxDistance));
        Assert.True(_studio.Check(library, unit, edits).IsInGame);
        Assert.Equal(reach == KitReach.OnlyHere ? 0.1f : 1.1f, FindPulse(Read(library, "attack00", Twin).Sound!));

        // Bez przesuwania zostaje dźwięk z gry, a po przywróceniu znikają też nowe pliki.
        edits = edits.Set(Key(unit, "attack00"), new() { Tempo = 0.5f, FollowsHit = false });
        _studio.Save(library, unit, edits, _game.Mod);
        (library, unit) = Open();
        Assert.Equal((0.1f, 0.2f), (FindPulse(Read(library, "attack00").Sound!), Read(library, "attack00").Effect!.Lights.Single().Timing.Offset));
        _studio.Restore(library, unit);
        Assert.DoesNotContain(_game.Load().Files, file => file.Path.StartsWith("Shantiri/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Joined_moves_play_both_sounds()
    {
        AddSoundAndEffect();
        var (library, unit) = Open();
        var attack = Key(unit, "attack00");
        var shown = _studio.Show(library, unit, Find(unit, "attack00"), new() { Mix = new() { Next = [attack] } }).Content;

        Assert.Equal(4, shown.Clip.Duration);
        // Drugi cios zaczyna się po dwóch sekundach.
        var samples = shown.Sound!.Content.Samples;
        Assert.Equal([100, 2100], samples.Index().Where(sample => sample.Item > 1000).Select(sample => sample.Index));
        Assert.Equal([0.2f, 2.2f], shown.Effect!.Lights.Select(light => light.Timing.Offset));
    }

    [Fact]
    public void Borrowed_move_brings_its_sound_but_not_its_effect()
    {
        AddSoundAndEffect();
        const string donor = "Units/Donor.(Character).xdb";
        _game.AddText(donor, $"<Character><Model href=\"Hero.(Model).xdb#xpointer(/Model)\"/><ArenaAnimSet href=\"Donor.(AnimSet).xdb#xpointer(/AnimSet)\"/></Character>");
        _game.AddText("Units/Donor.(AnimSet).xdb", "<AnimSet><animations><Item><Kind>cast</Kind><Anim href=\"Anims/cast.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        AddSoundAndEffect("Units/Anims/cast.xdb");
        var (library, unit) = Open();
        var cast = new BorrowedMove(donor, _studio.OpenDonor(library, unit, donor).Animations.Single().Key).ToString();
        var edit = new MoveEdit { Mix = new() { Next = [cast] } };

        var shown = _studio.Show(library, unit, Find(unit, "attack00"), edit).Content;

        Assert.Equal([100, 2100], shown.Sound!.Content.Samples.Index().Where(sample => sample.Item > 1000).Select(sample => sample.Index));
        Assert.Equal(0.2f, Assert.Single(shown.Effect!.Lights).Timing.Offset);
        var edits = Create(KitReach.OnlyHere).Set(Key(unit, "attack00"), edit);
        _studio.Save(library, unit, edits, _game.Mod);
        (library, unit) = Open();
        Assert.True(_studio.Check(library, unit, edits).IsInGame);
        Assert.Equal((4, 0), Play(library, "attack00"));
        Assert.Single(Read(library, "attack00").Effect!.Lights);

        // Zniknął dawca, więc jest powód zamiast błędu.
        Assert.Contains("Nobody", Assert.Throws<InvalidDataException>(() => _studio.OpenDonor(library, unit, "Units/Nobody.(Character).xdb")).Message);
    }

    [Theory]
    [InlineData(KitReach.OnlyHere)]
    [InlineData(KitReach.Everywhere)]
    public void New_move_joins_the_set_of_the_unit(KitReach reach)
    {
        var (library, unit) = Open();
        Assert.True(unit.CanAdd);
        var victory = NewMove.Create("victory");
        var edits = Create(reach).Set(victory.Key, NewMove.Start with { Mix = NewMove.Start.Mix with { Length = 3, HasHit = true } }).Set(Key(unit, "attack00"), new() { Tempo = 2 });
        Assert.Equal(["Twin"], _studio.Check(library, unit, edits).Sharers);

        var files = _studio.Save(library, unit, edits, _game.Mod);

        for (var i = 0; i < 2; i++)
        {
            (library, unit) = Open();
            Assert.Empty(unit.Added);
            Assert.Equal((3, 0), Play(library, "victory"));
            Assert.Equal((1, 0), Play(library, "attack00"));
            Assert.Equal((1, 4), Play(library, "move"));
            var clip = Read(library, "victory").Clip;
            Assert.Equal(new(1.5f, "action"), Assert.Single(clip.Markers));
            Assert.Equal("Opacity", Assert.Single(clip.Numbers).Name);
            var twin = library.GetFile(Twin)!;
            Assert.Equal(reach == KitReach.Everywhere, library.FindAnimations(twin, library.ReadObject(twin)).Any(animation => animation.Name == "victory"));
            Assert.True(_studio.Check(library, unit, edits) is { IsInGame: true, IsSaved: true, Blocked.Count: 0 });
            Assert.Equal(files, _studio.Save(library, unit, edits, _game.Mod));
        }

        _studio.Save(library, unit, edits.Remove(victory.Key), _game.Mod);
        Assert.DoesNotContain(_game.Load().Files, file => file.Path.Contains("victory", StringComparison.Ordinal));
        (library, unit) = Open();
        _studio.Restore(library, unit);
        Assert.Equal(["move", "attack00"], Open().Item2.Animations.Select(animation => animation.Name));
        Assert.DoesNotContain(_game.Load().Files, file => file.Path.StartsWith("Shantiri/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void New_move_made_from_another_one_takes_its_sound_and_effect()
    {
        AddSoundAndEffect();
        var (library, unit) = Open();
        var edits = Create(KitReach.OnlyHere).Set(NewMove.Create("attack01").Key, new() { Tempo = 0.5f, Mix = new() { Base = Key(unit, "attack00") } });

        _studio.Save(library, unit, edits, _game.Mod);

        (library, unit) = Open();
        var saved = Read(library, "attack01");
        Assert.Equal((4, 1.1f, 1.2f), (saved.Clip.Duration, FindPulse(saved.Sound!), saved.Effect!.Lights.Single().Timing.Offset));
        Assert.Equal((2, 0), Play(library, "attack00"));
        Assert.True(_studio.Check(library, unit, edits).IsInGame);
    }

    /// <summary>Zestaw może znać nazwę bez pliku, a gra bierze pierwszy wpis o danej nazwie.</summary>
    [Fact]
    public void New_move_replaces_a_dead_entry_of_the_same_name()
    {
        _game.AddText(Set, "<AnimSet><animations><Item><Kind>happy</Kind><Anim href=\"Anims/none.xdb#xpointer(/BasicSkelAnim)\"/></Item><Item><Kind>move</Kind><Anim href=\"Anims/move.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        var (library, unit) = Open();
        _studio.Save(library, unit, Create(KitReach.Everywhere).Set(NewMove.Create("happy").Key, NewMove.Start), _game.Mod);

        (library, _) = Open();
        Assert.Equal((1.5f, 0), Play(library, "happy"));
        Assert.Equal(2, library.FindAnimations(library.GetFile(Set)!, library.ReadObject(library.GetFile(Set)!)).Count);
    }

    /// <summary>Dźwięk z jednym stuknięciem po 0,1 s i światło po 0,2 s.</summary>
    private void AddSoundAndEffect(string animation = Attack)
    {
        _game.AddText(animation, $"""
            <BasicSkelAnim><uid>{Id}4</uid>
              <Sound href="hit.(Sound).xdb#xpointer(/Sound)"/>
              <Effect href="#n:inline(Effect)" id="effect"><Effect><Lights><Item href="#n:inline(LightInstance)" id="light"><LightInstance>
                <Light href="#n:inline(AnimLight)" id="recording"><AnimLight><uid>{Id}8</uid></AnimLight></Light><Scale>1</Scale><Speed>1</Speed><Offset>0.2</Offset><CycleCount>1</CycleCount>
              </LightInstance></Item></Lights></Effect></Effect>
            </BasicSkelAnim>
            """);
        _game.AddText("Units/Anims/hit.(Sound).xdb", $"<Sound><uid>{Id}7</uid><VolumeBase>0.5</VolumeBase><MaxDistance>30</MaxDistance></Sound>");
        var samples = new short[400];
        samples[100] = 20000;
        const int rate = 1000;
        _game.Game.AddLoose($"bin/Sounds/{Id}7", [.. "RIFF"u8, .. BitConverter.GetBytes(36 + 800), .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0, .. BitConverter.GetBytes(rate), .. BitConverter.GetBytes(rate * 2), 2, 0, 16, 0,
            .. "data"u8, .. BitConverter.GetBytes(800), .. samples.SelectMany(BitConverter.GetBytes)]);
        _game.Game.AddLoose($"bin/Lights/{Id}8", EffectTests.CreateLight());
    }

    private static float FindPulse(GameSound sound) => MathF.Round((float)Array.IndexOf(sound.Content.Samples, sound.Content.Samples.Max()) / sound.Content.Rate, 2);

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
        public MoveAbilities Check(ModelContent model) => new(true, true, true, true);

        public AnimationContent Transfer(ModelContent model, AnimationContent stance, ModelContent donor, AnimationContent donorStance, string name, AnimationContent content) => content;

        public AnimationContent Stand(ModelContent model, AnimationContent stance, float length, bool hasHit) => stance with
        {
            Clip = stance.Clip with { Duration = length, Markers = hasHit ? [new(length / 2, MoveTiming.Hit)] : [], Numbers = [new("Opacity", new(0, [0], [1]))] },
            MovementSpeed = 0,
            Sound = null,
            Effect = null,
        };

        public IReadOnlyList<PoseBone> FindPoseBones(ModelContent model) => [];

        /// <summary>Tylko dołącza ruchy, bez przejścia między nimi.</summary>
        public MixedMove Compose(ModelContent model, ModelAnimation animation, AnimationContent original, MoveMix mix, Func<string, (string Name, AnimationContent Content)> find)
        {
            var (length, markers, segments) = (0f, new List<ClipMarker>(), new List<MoveSegment>());
            foreach (var (key, content) in mix.Next.Select(key => (key, find(key).Content)).Prepend((animation.Key, original)))
            {
                (int, float)? hit = content.Clip.Markers.FirstOrDefault(marker => marker.Text == MoveTiming.Hit) is { } marker ? (markers.Count, marker.Time) : null;
                segments.Add(new(key, length, 0, hit));
                markers.AddRange(content.Clip.Markers.Select(marker => marker with { Time = marker.Time + length }));
                length += content.Clip.Duration;
            }
            return new(mix.IsEmpty ? original : original with { Clip = original.Clip with { Duration = length, Markers = markers } }, segments);
        }

        public AnimationContent Shape(ModelContent model, string name, AnimationContent original, MoveEdit edit)
        {
            if (!edit.ChangesPoses)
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
