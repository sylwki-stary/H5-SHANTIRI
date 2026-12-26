using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Kits;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ExchangeFixture;

namespace Shantiri.Assets.Tests;

/// <summary>Efekt przy części, tempo i pożyczony ruch. Bohater ma wspólny zestaw animacji z inną jednostką, tak jak Chłop z Milicjantem.</summary>
public sealed class UnitMovesTests : IDisposable
{
    private const string Fire = "Fx/Fire.(Effect).xdb", Attack = "Units/Anims/attack.xdb", Walk = "Units/Anims/move.xdb";
    private const string Other = "Units/Other.(Character).xdb", OtherModel = "Units/Other.(Model).xdb";
    private const string Giant = "Units/Giant.(Character).xdb", GiantModel = "Units/Giant.(Model).xdb", GiantWalk = "Units/Giant/walk.xdb";
    private const string Id = "00000000-0000-0000-0000-00000000000";

    private readonly ExchangeFixture _game = new();
    private readonly ModelDesigner _designer = new(new LinearAnimator());

    public UnitMovesTests()
    {
        _game.AddText(Set, "<AnimSet><animations><Item><Kind>move</Kind><Anim href=\"Anims/move.xdb#xpointer(/BasicSkelAnim)\"/></Item><Item><Kind>attack00</Kind><Anim href=\"Anims/attack.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        // Cios ma w grze własny błysk przy ręce.
        _game.AddText(Attack, $"""
            <BasicSkelAnim><uid>{Id}3</uid><MovementSpeed>7</MovementSpeed><SpeedFactor>2</SpeedFactor><Effect href="#n:inline(Effect)" id="flash"><Effect><Instances>
              <Item href="#n:inline(ParticleInstance)" id="spark"><ParticleInstance><Particle href="/Fx/particle.xdb#xpointer(/Particle)"/><GlueToNamedBone>Arm</GlueToNamedBone><Speed>1</Speed></ParticleInstance></Item>
            </Instances></Effect></Effect></BasicSkelAnim>
            """);
        _game.AddText("Fx/particle.xdb", $"<Particle><uid>{Id}4</uid></Particle>");
        _game.AddText("Fx/light.xdb", $"<AnimLight><uid>{Id}5</uid></AnimLight>");
        _game.Game.AddLoose($"bin/Effects/{Id}4", EffectTests.CreateParticles());
        _game.Game.AddLoose($"bin/Lights/{Id}5", EffectTests.CreateLight());
        _game.AddText(Fire, """
            <Effect><Instances>
              <Item href="#n:inline(ParticleInstance)" id="a"><ParticleInstance><Particle href="particle.xdb#xpointer(/Particle)"/><Position><x>0</x><y>0</y><z>1</z></Position><Scale>1</Scale><Speed>1</Speed><EndCycle>2</EndCycle><CycleCount>0</CycleCount></ParticleInstance></Item>
              <Item href="#n:inline(ParticleInstance)" id="b"><ParticleInstance><Particle href="particle.xdb#xpointer(/Particle)"/><Scale>0.5</Scale><Speed>2</Speed></ParticleInstance></Item>
            </Instances><Lights><Item href="#n:inline(LightInstance)" id="c"><LightInstance><Light href="light.xdb#xpointer(/AnimLight)"/></LightInstance></Item></Lights></Effect>
            """);
        AddUnit(Other, OtherModel, "Hero.(AnimSet).xdb", $"{Id}2");
        AddUnit(Giant, GiantModel, "Giant.(AnimSet).xdb", $"{Id}8");
        // Te same kości, ale ręka jest dwa razy wyżej.
        _game.Game.AddLoose($"bin/Skeletons/{Id}8", GrannyWriter.WriteSkeleton(null, new("Giant", [new("Root", -1, Place(0, 0, 0), Matrix4x4.Identity), new("Arm", 0, Place(0, 0, 2), Matrix4x4.CreateTranslation(0, 0, -2))])));
        _game.AddText("Units/Giant.(AnimSet).xdb", "<AnimSet><animations><Item><Kind>move</Kind><Anim href=\"Giant/walk.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        _game.AddText(GiantWalk, $"<BasicSkelAnim><uid>{Id}7</uid><MovementSpeed>4</MovementSpeed><SpeedFactor>1.5</SpeedFactor><Effect href=\"#n:inline(Effect)\" id=\"dust\"><Effect><Instances/></Effect></Effect></BasicSkelAnim>");
        var clip = CreateClip("walk", 2);
        _game.Game.AddLoose($"bin/Animations/{Id}7", GrannyWriter.WriteClip(null, clip with { Tracks = [clip.Tracks[0] with { Position = new(0, [], [0, 0, 2]) }] }, "Root"));
    }

    public void Dispose() => _game.Dispose();

    [Theory]
    [InlineData(KitReach.OnlyHere)]
    [InlineData(KitReach.Everywhere)]
    public void Saved_unit_plays_exactly_what_the_preview_shows(KitReach reach)
    {
        var (library, kit, workshop) = Open();
        (kit, var part) = AddEffect(kit, workshop, effect => effect with { Spots = 2, Speed = 2, X = 0.25f, TurnZ = 90 });
        kit = kit.WithPart(kit.FindPart(part)! with { Effects = [.. kit.FindPart(part)!.Effects, kit.FindPart(part)!.Effects[0].PinTo("Arm") with { Id = "arm", Z = 1 }] });
        kit = kit with { Reach = reach };
        var look = kit.Look.WithMove(new(Find(workshop, "attack00").Key) { Speed = 1.5f }).WithMove(new(Find(workshop, "move").Key) { Loan = new("move", GiantWalk, GiantModel) });

        var import = workshop.Compose(kit, look);
        Assert.Equal(reach == KitReach.Everywhere ? [Other] : [], import.Users);
        _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere);

        var saved = _game.Load();
        foreach (var owner in new[] { Hero, Twin })
            foreach (var animation in workshop.Animations)
            {
                var (shown, read) = (workshop.ShowMove(kit, look, animation), Read(saved, owner, animation.Name));
                Assert.All(read.Problems, problem => Assert.StartsWith("Efekt trwa dłużej", problem));
                Assert.Equal((shown.SpeedFactor, shown.MovementSpeed, shown.Clip.Duration), (read.SpeedFactor, read.MovementSpeed, read.Clip.Duration));
                Assert.Equal(shown.Clip.Tracks[0].Position.Points, read.Clip.Tracks[0].Position.Points);
                Assert.Equal(shown.Effect!.Emitters.Count, read.Effect!.Emitters.Count);
                Assert.Empty(read.Effect.Lights);
                foreach (var (one, other) in shown.Effect.Emitters.Zip(read.Effect.Emitters))
                {
                    Assert.Equal(one.Place.Bone, other.Place.Bone);
                    Assert.Equal(one.Place.Position, other.Place.Position, (a, b) => Vector3.Distance(a, b) < 1e-4f);
                    Assert.Equal(1, Math.Abs(Quaternion.Dot(Quaternion.Normalize(one.Place.Rotation), Quaternion.Normalize(other.Place.Rotation))), 1e-4f);
                    Assert.Equal(one.Place.Scale, other.Place.Scale, 1e-4f);
                    Assert.Equal((one.Timing.Speed, one.Timing.EndCycle, one.Timing.CycleCount), (other.Timing.Speed, other.Timing.EndCycle, other.Timing.CycleCount));
                    Assert.Equal(one.Timing.Offset, other.Timing.Offset, 1e-4f);
                }
            }
        // Inna jednostka ma nowy ruch tylko wtedy, gdy użytkownik tego chciał.
        Assert.Equal(reach == KitReach.Everywhere ? 3 : 2, Read(saved, Other, "attack00").SpeedFactor);
        Assert.Equal(ReadBytes(library, Set), ReadBytes(saved, Set));
        Assert.Equal(reach == KitReach.Everywhere, !ReadBytes(library, Attack).AsSpan().SequenceEqual(ReadBytes(saved, Attack)));

        _game.Exchange.Restore(saved, saved.GetFile(Model)!);
        var restored = _game.Load();
        Assert.All(new[] { Hero, Twin, Attack, Walk }, path => Assert.Equal(ReadBytes(library, path), ReadBytes(restored, path)));
        Assert.Equal(1, Read(restored, Hero, "move").SpeedFactor);
    }

    [Theory]
    [InlineData(KitReach.OnlyHere)]
    [InlineData(KitReach.Everywhere)]
    public void Saved_unit_makes_exactly_the_sounds_of_the_preview(KitReach reach)
    {
        const string step = "Sounds/Step.(Sound).xdb", hit = "Sounds/Hit.(Sound).xdb";
        AddSound(step, $"{Id}a", 100, "<VolumeBase>0.8</VolumeBase><MinDistance>7</MinDistance>");
        AddSound(hit, $"{Id}b", 200, "<VolumeBase>1</VolumeBase>");
        _game.AddText(Walk, $"<BasicSkelAnim><uid>{Id}3</uid><MovementSpeed>3</MovementSpeed><SpeedFactor>1</SpeedFactor><Sound href=\"/{step}#xpointer(/Sound)\"/></BasicSkelAnim>");
        var (library, kit, workshop) = Open();
        var (walk, attack) = (Find(workshop, "move"), Find(workshop, "attack00"));
        Assert.Null(workshop.FindSound(attack, null));
        Assert.Equal(new("Step", step) { Volume = 0.8f }, workshop.FindSound(walk, null));

        var own = SoundTests.CreateWave(1, 1, 8000, 2, 16, [], SoundTests.Bytes(300, 300));
        workshop.CheckRecording(own);
        Assert.Throws<InvalidDataException>(() => workshop.CheckRecording([1, 2, 3, 4]));
        var folder = new ModelKitStore(Path.Combine(_game.Game.Path, "Kits"));
        kit = folder.Add(kit with { Reach = reach });
        workshop = _designer.Open(library, kit, folder.GetFolder(kit));
        var recording = folder.AddSound(kit, "Mój cios", own);

        // Dźwięk z gry bez zmian, z inną głośnością, własny i cisza.
        Check(new("Hit", hit), new("Hit", hit) { Volume = 0.25f }, (200, 1), (200, 0.25f));
        Check(recording with { Volume = 0.5f }, recording, (300, 0.5f), (300, 0.8f));
        Check(new("cisza"), null, null, null);

        void Check(KitSound first, KitSound? second, (short Sample, float Volume)? walks, (short, float)? attacks)
        {
            var look = kit.Look.WithMove(new(walk.Key) { Sound = first }).WithMove(new(attack.Key) { Sound = second });
            var import = workshop.Compose(kit, look);
            Assert.True(import.CanSave);
            Assert.Equal(reach == KitReach.Everywhere ? [Other] : [], import.Users);
            _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere);
            var saved = _game.Load();
            foreach (var owner in new[] { Hero, Twin })
            {
                foreach (var (animation, expected) in new[] { (walk, walks), (attack, attacks) })
                {
                    var (shown, read) = (workshop.ShowMove(kit, look, animation), Read(saved, owner, animation.Name));
                    Assert.Equal(shown.Problems, read.Problems);
                    Assert.Equal<(short, float)?>(expected, Describe(shown.Sound));
                    Assert.Equal<(short, float)?>(expected, Describe(read.Sound));
                    // Własne nagranie słychać z tak samo daleka jak dźwięk, który zastąpiło.
                    if (first == recording with { Volume = 0.5f })
                        Assert.Equal(7, read.Sound!.MinDistance);
                }
            }
            Assert.Equal<(short, float)?>(reach == KitReach.Everywhere ? walks : (100, 0.8f), Describe(Read(saved, Other, "move").Sound));
            foreach (var path in new[] { step, hit, Set })
                Assert.Equal(ReadBytes(library, path), ReadBytes(saved, path));
            _game.Exchange.Restore(saved, saved.GetFile(Model)!);
            Assert.Equal<(short, float)?>((100, 0.8f), Describe(Read(_game.Load(), Hero, "move").Sound));
        }

        static (short, float)? Describe(GameSound? sound) => sound is null ? null : (sound.Content.Samples[0], sound.Volume);

        void AddSound(string path, string id, short sample, string fields)
        {
            _game.AddText(path, $"<Sound><Loop>false</Loop><Is3D>true</Is3D>{fields}<uid>{id}</uid></Sound>");
            _game.Game.AddLoose($"bin/Sounds/{id}", SoundTests.CreateWave(1, 1, 8000, 2, 16, [], SoundTests.Bytes(sample, sample)));
        }
    }

    [Fact]
    public void Effect_keeps_playing_through_every_animation()
    {
        var (_, kit, workshop) = Open();
        (kit, _) = AddEffect(kit, workshop, effect => effect with { Spots = 2 });

        var walk = workshop.ShowMove(kit, kit.Look, Find(workshop, "move")).Effect!.Emitters;
        Assert.Equal(4, walk.Count);
        // Marsz nie ma końca. Nagranie trwa 2,5 sekundy, więc od początku ma już wszystkie cząsteczki, a sąsiednie miejsca są przesunięte o pół obiegu.
        Assert.Equal([new(1, -2.5f, 2, 0), new(2, -1.25f, 2.5f, 0), new(1, -3.5f, 2, 0), new(2, -1.875f, 2.5f, 0)], walk.Select(emitter => emitter.Timing));

        // Cios trwa pół sekundy, bo gra przyspiesza go dwa razy, i ma jeszcze własny błysk.
        var attack = workshop.ShowMove(kit, kit.Look, Find(workshop, "attack00")).Effect!.Emitters;
        Assert.Equal(new(1, 0, 0, 1), attack[0].Timing);
        Assert.Equal([2, 2, 2, 2], attack.Skip(1).Select(emitter => emitter.Timing.CycleCount));
        Assert.All(attack.Skip(1), emitter => Assert.InRange(emitter.Timing.FindEnd(2.5f), 0.5f, 5));
    }

    [Fact]
    public void Effect_goes_with_the_part()
    {
        var (_, kit, workshop) = Open();
        (kit, var part) = AddEffect(kit, workshop, effect => effect with { Fit = 1 });
        var before = Emitters(kit)[1].Place;
        Assert.Equal(["Root", "Arm"], new[] { before.Bone, Emitters(Change(effect => effect with { From = 0.95f }))[1].Place.Bone });

        var moved = Emitters(kit.WithPlace(part, new KitPlace { X = 0.5f }))[1].Place;
        Assert.Equal(before.Position + new Vector3(0.5f, 0, 0), moved.Position, (a, b) => Vector3.Distance(a, b) < 1e-3f);
        Assert.Equal(3 * before.Scale, Emitters(Change(effect => effect with { Size = 3 }))[1].Place.Scale, 1e-4f);
        // Klocek, który w samym efekcie jest jednostkę wyżej, zostaje nad pozostałymi i odsuwa się razem z wielkością.
        var big = Emitters(Change(effect => effect with { Size = 3 }));
        Assert.Equal(new(0, 0, 3), big[0].Place.Position - big[1].Place.Position, (a, b) => Vector3.Distance(a, b) < 1e-3f);

        // Ukryta część nie ma efektu.
        Assert.Null(workshop.ShowMove(kit, new(), Find(workshop, "move")).Effect);

        IReadOnlyList<ParticleEmitter> Emitters(ModelKit kit) => workshop.ShowMove(kit, kit.Look, Find(workshop, "move")).Effect!.Emitters;
        ModelKit Change(Func<KitEffect, KitEffect> change) => kit.WithPart(kit.FindPart(part)! with { Effects = [change(kit.FindPart(part)!.Effects[0])] });
    }

    [Fact]
    public void Effect_pinned_to_a_bone_ignores_the_shape_of_the_part()
    {
        var (_, kit, workshop) = Open();
        (kit, var part) = AddEffect(kit, workshop, effect => effect.PinTo("Arm").WithMove(new(0.25f, 0, 0.5f)));
        var effect = kit.FindPart(part)!.Effects[0];
        var emitters = Emitters(kit);
        Assert.Equal(2, emitters.Count); // Mimo kilku miejsc na części przy kości jest jedno.
        Assert.All(emitters, emitter => Assert.Equal("Arm", emitter.Place.Bone));
        Assert.Equal(emitters.Select(emitter => emitter.Place), Emitters(kit.WithPlace(part, new KitPlace { X = 5, Size = 2 })).Select(emitter => emitter.Place));

        // Uchwyty na podglądzie stoją dokładnie tam, gdzie efekt.
        var spot = workshop.FindEffectSpot(kit, kit.Look, part, effect)!;
        Assert.Equal(1, spot.Bone);
        Assert.Equal(workshop.FindEffectSpot(kit, kit.Look, part, effect.PinTo("Arm"))!.Center + effect.Move, spot.Center, (a, b) => Vector3.Distance(a, b) < 1e-4f);

        // Kość, której ta jednostka nie ma, zabiera tylko ten efekt.
        var missing = kit.WithPart(kit.FindPart(part)! with { Effects = [effect with { Bone = "Ogon" }, effect with { Id = "b" }] });
        Assert.Equal(2, Emitters(missing).Count);
        Assert.Null(workshop.FindEffectSpot(missing, missing.Look, part, effect with { Bone = "Ogon" }));

        IReadOnlyList<ParticleEmitter> Emitters(ModelKit kit) => workshop.ShowMove(kit, kit.Look, Find(workshop, "move")).Effect!.Emitters;
    }

    [Fact]
    public void Handles_follow_the_effect_in_any_pose()
    {
        // Stojąca jednostka ma rękę obróconą i przesuniętą, a w innej chwili jest gdzie indziej.
        var skeleton = new SkeletonContent("", [new("Hand", -1, Place(1, 2, 3), Matrix4x4.CreateTranslation(-1, -2, -3))]);
        var standing = Matrix4x4.CreateRotationX(0.7f) * Matrix4x4.CreateTranslation(0.3f, 0, 1);
        var placer = new EffectPlacer(skeleton, [standing]);

        var place = placer.Pin(0, new(2, 2, 3), new KitEffect("a", "Ogień", Fire, 1).WithMove(new(0, 0, 1)));
        var spot = placer.Locate(place);

        Assert.Equal(Vector3.Transform(new(2, 2, 3), standing) + Vector3.UnitZ, spot.Center, (a, b) => Vector3.Distance(a, b) < 1e-4f);
        var later = Matrix4x4.CreateRotationZ(1.1f) * Matrix4x4.CreateTranslation(4, 5, 6);
        // Gra: miejsce względem kości razy kość w tej chwili.
        var inGame = Vector3.Transform(place.Position, Matrix4x4.CreateTranslation(1, 2, 3) * later);
        Assert.Equal(inGame, Vector3.Transform(spot.Center, spot.Frame * later), (a, b) => Vector3.Distance(a, b) < 1e-4f);
    }

    [Fact]
    public void Effect_recorded_far_away_still_lands_on_the_part()
    {
        // Ogień z tawerny ma w grze cząsteczki tam, gdzie w tawernie jest palenisko.
        var near = Middle(new(0, 0, 0));
        var far = Middle(new(40, -30, 20));
        Assert.Equal(near, far, (a, b) => Vector3.Distance(a, b) < 1e-3f);

        Vector3 Middle(Vector3 recorded)
        {
            _game.Game.AddLoose($"bin/Effects/{Id}4", CreateParticles(recorded));
            _game.AddText(Fire, "<Effect><Instances><Item href=\"#n:inline(ParticleInstance)\" id=\"a\"><ParticleInstance><Particle href=\"particle.xdb#xpointer(/Particle)\"/></ParticleInstance></Item></Instances></Effect>");
            var (_, kit, workshop) = Open();
            (kit, _) = AddEffect(kit, workshop, effect => effect with { TurnX = 50 });
            var emitter = workshop.ShowMove(kit, kit.Look, Find(workshop, "move")).Effect!.Emitters[0];
            Assert.Equal(recorded, emitter.Recording.Particles[0].Position.Values[0]);
            return Vector3.Transform(emitter.Recording.Particles[0].Position.Values[0] * emitter.Place.Scale, emitter.Place.Rotation) + emitter.Place.Position;
        }

        static byte[] CreateParticles(Vector3 place)
        {
            var content = EffectTests.CreateParticles();
            var at = content.AsSpan().IndexOf([.. BitConverter.GetBytes(1f), .. BitConverter.GetBytes(2f), .. BitConverter.GetBytes(3f)]);
            foreach (var key in new[] { at, content.AsSpan().IndexOf([.. BitConverter.GetBytes(4f), .. BitConverter.GetBytes(5f), .. BitConverter.GetBytes(6f)]) })
                foreach (var (axis, value) in new[] { place.X, place.Y, place.Z }.Index())
                    BitConverter.TryWriteBytes(content.AsSpan(key + axis * 4), value);
            return content;
        }
    }

    [Theory]
    [InlineData(0f, 0.35f, 3, 1)] // Miecz z kością w rękojeści.
    [InlineData(5f, 0.65f, 2, 1)] // Widły trzymane w środku płoną tam, gdzie mają zęby.
    [InlineData(10f, 0.35f, 3, -1)] // Miecz z kością po drugiej stronie.
    public void New_effect_starts_at_the_working_end(float hand, float from, int spots, int direction)
    {
        var placer = new EffectPlacer(new("", [new("Hand", -1, Place(0, 0, hand), Matrix4x4.CreateTranslation(0, 0, -hand))]), []);
        var vertices = new List<ImportedVertex>();
        for (var step = 0; step < 100; step++)
            for (var corner = 0; corner < 3; corner++)
                vertices.Add(new(new((step > 80 ? 0.5f : 0.1f) * (step % 2 == 0 ? 1 : -1) + corner * 0.02f, corner == 1 ? 0.05f : 0, step / 10f), Vector3.UnitX, default, default, [new(0, 1)]));
        var part = new ReadyPart([new("", "", 0, [.. vertices], [.. Enumerable.Range(0, vertices.Count)], true, false)], [], [], []);

        var effect = placer.Fit(part, new("a", "Ogień", Fire, 1), 1);
        Assert.Equal((from, 1f, spots), (effect.From, effect.To, effect.Spots));
        var places = placer.Find(part, effect);
        Assert.Equal(spots, places.Count);
        Assert.Equal(direction, Math.Sign(places[^1].Position.Z - places[0].Position.Z));
        Assert.True(direction * (places[^1].Position.Z + hand - 5) > 3);
    }

    [Fact]
    public void Effect_of_one_place_goes_with_the_detached_piece()
    {
        var (_, kit, workshop) = Open();
        (kit, var part) = AddEffect(kit, workshop, effect => effect);
        var whole = kit.FindPart(part)!.Effects[0];
        var view = workshop.Show(kit, kit.Look);
        var number = view.Pieces.Index().First(piece => piece.Item.Part == part).Item.Numbers[0];
        kit = kit.WithPart(kit.FindPart(part)! with { Effects = [whole, whole with { Id = "here", Triangle = number }] });

        var changed = workshop.DetachPiece(kit, part, new HashSet<int> { number }, "Kawałek", out var addition);

        Assert.Equal([whole], changed.FindPart(part)!.Effects);
        Assert.Equal("here", Assert.Single(changed.FindPart(addition.Id)!.Effects).Id);
        // Efekt z usuniętego miejsca nie ma się gdzie pokazać, ale wraca razem z nim.
        var removed = workshop.RemovePiece(kit, part, new HashSet<int> { number });
        Assert.Equal(2, workshop.ShowMove(removed, removed.Look, Find(workshop, "move")).Effect!.Emitters.Count);
        removed = workshop.RestorePieces(removed, part);
        Assert.Equal(4, workshop.ShowMove(removed, removed.Look, Find(workshop, "move")).Effect!.Emitters.Count);
    }

    [Fact]
    public void Speed_alone_changes_one_file_and_nothing_else_in_it()
    {
        var (library, kit, workshop) = Open();
        var look = new KitLook().WithMove(new(Find(workshop, "attack00").Key) { Speed = 0.5f });
        Assert.Equal([Other], workshop.FindSharers(kit, look));

        var import = workshop.Compose(kit with { Reach = KitReach.Everywhere }, look);

        Assert.Equal(Encoding.UTF8.GetString(ReadBytes(library, Attack)).Replace("<SpeedFactor>2<", "<SpeedFactor>1<"), Encoding.UTF8.GetString(Assert.Single(import.Files, file => file.Key == Attack).Value));
        Assert.Single(import.Files);
        Assert.True(import.CanSave);
        Assert.Empty(workshop.Compose(kit, new()).Files);
    }

    [Fact]
    public void Saving_again_uses_the_same_names()
    {
        var (_, kit, workshop) = Open();
        (kit, _) = AddEffect(kit, workshop, effect => effect);
        kit = kit with { Reach = KitReach.OnlyHere };
        var first = _game.Exchange.Save(workshop.Compose(kit, kit.Look), _game.Mod, ImportTarget.Everywhere).Files;

        var library = _game.Load();
        workshop = _designer.Open(library, kit, "");
        Assert.Equal(["move", "attack00"], workshop.Animations.Select(animation => animation.Name));
        Assert.Equal([Walk, Attack], workshop.Animations.Select(animation => animation.Field.Link!.Path));
        var import = workshop.Compose(kit, kit.Look);
        Assert.True(import.IsInGame);
        Assert.Equal(first, import.Files.Keys.Order(StringComparer.OrdinalIgnoreCase));
        // Sam efekt nie zostaje podwójny.
        _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere);
        Assert.Equal(2 * kit.Parts[0].Effects[0].Spots, Read(_game.Load(), Hero, "move").Effect!.Emitters.Count);

        // Po zmianie zdania druga jednostka dostaje to samo, a kopie znikają z moda.
        _game.Exchange.Save(_designer.Open(_game.Load(), kit, "").Compose(kit with { Reach = KitReach.Everywhere }, kit.Look), _game.Mod, ImportTarget.Everywhere);
        library = _game.Load();
        Assert.NotNull(Read(library, Other, "move").Effect);
        Assert.DoesNotContain(library.Files, file => file.Path.StartsWith("Shantiri/Units/Hero.(Character)", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Borrowed_motion_fits_shorter_bones()
    {
        var (_, _, workshop) = Open();
        var loan = Assert.Single(workshop.FindLoans(GiantModel));
        Assert.Equal(new("move", GiantWalk, GiantModel), loan);

        var shown = workshop.ShowMove(_designer.CreateKit(_game.Load(), _game.Load().GetFile(Model)!, "x"), new KitLook().WithMove(new(Find(workshop, "move").Key) { Loan = loan }), Find(workshop, "move"));

        Assert.Equal([0, 0, 1], shown.Clip.Tracks[0].Position.Points);
        Assert.Equal((2, 1.5f, 2), (shown.Clip.Duration, shown.SpeedFactor, shown.MovementSpeed));
        // Własny ruch z tego samego szkieletu zostaje bez zmian.
        Assert.Equal(2, workshop.FindLoans(OtherModel).Count);
        var kit = _designer.CreateKit(_game.Load(), _game.Load().GetFile(Model)!, "x") with { Reach = KitReach.Everywhere };
        Assert.Single(Compose(loan).Files.Keys, path => path.StartsWith("bin/Animations/", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([Walk], Compose(workshop.FindLoans(OtherModel).First(known => known.File == Attack)).Files.Keys);

        ModelImport Compose(KitLoan loan) => workshop.Compose(kit, new KitLook().WithMove(new(Find(workshop, "move").Key) { Loan = loan }));
    }

    [Fact]
    public void Unit_on_the_map_gets_the_effect_too()
    {
        _game.AddText("Units/Hero.(Creature).xdb", "<Creature><MonsterShared href=\"Hero.(Monster).xdb#xpointer(/AdvMapMonsterShared)\"/><Visual href=\"Hero.(Look).xdb#xpointer(/CreatureVisual)\"/></Creature>");
        _game.AddText("Units/Hero.(Look).xdb", "<CreatureVisual><AnimCharacter href=\"Hero.(Character).xdb#xpointer(/Character)\"/></CreatureVisual>");
        _game.AddText("Units/Hero.(Monster).xdb", "<AdvMapMonsterShared><Model href=\"Simple.(Model).xdb#xpointer(/Model)\"/><AnimSet href=\"Map.(AnimSet).xdb#xpointer(/AnimSet)\"/></AdvMapMonsterShared>");
        _game.AddText("Units/Simple.(Model).xdb", $"<Model><Materials/><Skeleton href=\"#n:inline(Skeleton)\" id=\"simple\"><Skeleton><uid>{Id}2</uid></Skeleton></Skeleton></Model>");
        _game.AddText("Units/Map.(AnimSet).xdb", "<AnimSet><animations><Item><Kind>idle00</Kind><Anim href=\"Map/idle.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        _game.AddText("Units/Map/idle.xdb", $"<BasicSkelAnim><uid>{Id}3</uid></BasicSkelAnim>");
        _game.AddText("Units/Scout.(Monster).xdb", "<AdvMapMonsterShared><AnimSet href=\"Map.(AnimSet).xdb#xpointer(/AnimSet)\"/></AdvMapMonsterShared>");
        var (library, kit, workshop) = Open();
        (kit, _) = AddEffect(kit, workshop, effect => effect);
        Assert.Equal([Other, "Units/Scout.(Monster).xdb"], workshop.FindSharers(kit, kit.Look));
        Assert.Equal([Other], workshop.FindSharers(kit with { IsOnMap = false }, kit.Look));

        _game.Exchange.Save(workshop.Compose(kit with { Reach = KitReach.OnlyHere }, kit.Look), _game.Mod, ImportTarget.Everywhere);

        var (saved, look) = _game.Open("Units/Hero.(Monster).xdb");
        Assert.Equal(Read(saved, Hero, "move").Effect!.Emitters.Count, Read(saved, "Units/Hero.(Monster).xdb", "idle00").Effect!.Emitters.Count);
        Assert.NotEmpty(look.Parts);
        Assert.Null(Read(saved, "Units/Scout.(Monster).xdb", "idle00").Effect);
        Assert.Equal(ReadBytes(library, "Units/Map/idle.xdb"), ReadBytes(saved, "Units/Map/idle.xdb"));
    }

    [Fact]
    public void Missing_effect_is_reported_and_the_rest_works()
    {
        var (_, kit, workshop) = Open();
        (kit, var part) = AddEffect(kit, workshop, effect => effect with { File = "Fx/Gone.(Effect).xdb" });

        Assert.Contains("Gone", Assert.Single(workshop.ShowMove(kit, kit.Look, Find(workshop, "move")).Problems));
        Assert.Contains(workshop.Compose(kit, kit.Look).Notes, note => note.Text.Contains("Gone") && !note.IsProblem);
        Assert.Equal((2, 1, 0), (workshop.CheckEffect(Fire).Emitters, workshop.CheckEffect(Fire).Lights, workshop.CheckEffect(Fire).Problems.Count));
    }

    private (IResourceLibrary Library, ModelKit Kit, IModelWorkshop Workshop) Open()
    {
        var library = _game.Load();
        var kit = _designer.CreateKit(library, library.GetFile(Model)!, "Bohater");
        return (library, kit, _designer.Open(library, kit, ""));
    }

    /// <summary>Przypina ogień do kopii ciała.</summary>
    private static (ModelKit Kit, string Part) AddEffect(ModelKit kit, IModelWorkshop workshop, Func<KitEffect, KitEffect> change)
    {
        var slot = kit.Slots[0].Id;
        kit = kit.WithPainted(slot, out var part);
        kit = kit with { Look = kit.Look.Choose(slot, part.Id) };
        var effect = workshop.CreateEffect(kit, part.Id, new(Fire, ResourceKind.Effect, []));
        return (kit.WithPart(part with { Effects = [change(effect)] }), part.Id);
    }

    private static ModelAnimation Find(IModelWorkshop workshop, string name) => workshop.Animations.First(animation => animation.Name == name);

    private static AnimationContent Read(IResourceLibrary library, string owner, string name)
    {
        var file = library.GetFile(owner)!;
        return library.ReadAnimation(library.FindAnimations(file, library.ReadObject(file)).First(animation => animation.Name == name && !animation.IsEffect));
    }

    private static byte[] ReadBytes(IResourceLibrary library, string path) => ((ResourceLibrary)library).Read(library.GetFile(path)!, bytes => bytes);

    private void AddUnit(string character, string model, string set, string skeleton)
    {
        _game.AddText(character, $"<Character><Model href=\"/{model}#xpointer(/Model)\"/><ArenaAnimSet href=\"{set}#xpointer(/AnimSet)\"/></Character>");
        _game.AddText(model, $"<Model><Materials/><Skeleton href=\"#n:inline(Skeleton)\" id=\"bones\"><Skeleton><uid>{skeleton}</uid></Skeleton></Skeleton></Model>");
    }
}
