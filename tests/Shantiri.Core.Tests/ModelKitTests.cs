using System.Numerics;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class ModelKitTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    private static readonly ModelKit Kit = new("Chłop", "_(Model)/Peasant.xdb")
    {
        Shape = "abc",
        Slots = [new("head", "Głowa"), new("torso", "Tułów"), new("mesh-1", "Broń", IsWhole: true)],
        Cut = [0, 0, 1, 1, 1, 2],
        Parts = [new("a", "Kaptur", "head", "a.glb", 100), new("b", "Kapelusz", null, "b.glb", 20), new("c", "Kosa", "mesh-1", "c.glb", 30)],
    };

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Look_remembers_only_what_differs_from_the_game()
    {
        var look = new KitLook().Choose("head", "a").Toggle("b");

        Assert.False(look.IsOriginal);
        Assert.True(look.Choose("head", null).Toggle("b").IsOriginal);
        Assert.True(look.IsSame(new KitLook().Toggle("b").Choose("head", "a")));
        Assert.False(look.IsSame(look.Choose("torso", KitLook.None)));
        Assert.False(look.IsSame(look with { Proportions = new(Head: 1.2f) }));
        Assert.False((new KitLook() { Proportions = new(Head: 1.2f) }).IsOriginal);
        Assert.True(look.Without("a").IsSame(new KitLook().Toggle("b")));
    }

    [Fact]
    public void Removed_part_disappears_from_every_variant()
    {
        var kit = (Kit with { Look = new KitLook().Choose("head", "a").Toggle("b") }).WithVariant(" Żniwiarz ");
        Assert.Equal("Żniwiarz", Assert.Single(kit.Variants).Name);
        Assert.Single((kit with { Look = new() }).WithVariant("żniwiarz").Variants);

        kit = kit.WithoutPart("a");
        Assert.Equal(2, kit.Parts.Count);
        Assert.True(kit.Look.IsSame(new KitLook().Toggle("b")));
        Assert.True(kit.Variants[0].Look.IsSame(kit.Look));
    }

    [Fact]
    public void Copy_of_an_addition_has_its_own_place_and_bone()
    {
        string[] bones = ["Spine", "L_Hand", "R_Hand"];
        var kit = Kit.WithPart(Kit.Parts[1] with { Place = new(X: 2, Z: 1, TurnX: 10, TurnY: 20, TurnZ: 30), Motion = new(KitMotionKind.Bone, "L_Hand"), Group = KitGroup.Arms });

        kit = kit.WithCopy("b", isMirrored: true, bones, out var copy);
        Assert.Equal((4, "Kapelusz 2", "b.glb", true, KitGroup.Arms, "R_Hand"), (kit.Parts.Count, copy.Name, copy.File, copy.IsMirrored, copy.Group, copy.Motion.Bone));
        Assert.Equal(new(X: -2, Z: 1, TurnX: 10, TurnY: -20, TurnZ: -30), copy.Place);
        Assert.NotEqual("b", copy.Id);

        kit = kit.WithCopy(copy.Id, isMirrored: true, bones, out var back).WithCopy("b", isMirrored: false, bones, out var same);
        Assert.Equal((false, kit.Parts[1].Place, kit.Parts[1].Motion), (back.IsMirrored, back.Place, back.Motion));
        Assert.Equal((false, "Kapelusz 4", kit.Parts[1].Place), (same.IsMirrored, same.Name, same.Place));
    }

    [Fact]
    public void Empty_places_are_known()
    {
        Assert.Empty(Kit.EmptySlots);
        Assert.Equal("Broń", Assert.Single((Kit with { Look = new KitLook().Choose("head", "a").Choose("mesh-1", KitLook.None) }).EmptySlots).Name);
    }

    [Theory]
    [InlineData("Arrow_joint", true)]
    [InlineData("Bow_root", true)]
    [InlineData("L_Elbow", false)]
    [InlineData("Belt", false)]
    public void Arrow_is_held_like_a_weapon(string bone, bool isHeld) => Assert.Equal(isHeld, BoneNames.IsWeapon(bone));

    [Theory]
    [InlineData("L_Hand", "R_Hand", true, "Lewa dłoń (L_Hand)")]
    [InlineData("R_Hand", "L_Hand", false, "Prawa dłoń (R_Hand)")]
    [InlineData("L_ForeArm_Twist", "R_ForeArm_Twist", true, "Lewe przedramię, skręt (L_ForeArm_Twist)")]
    [InlineData("Bip Left Thigh", "Bip Right Thigh", true, "Lewe udo (Bip Left Thigh)")]
    [InlineData("L_Finger2", "R_Finger2", true, "Lewy palec 2 (L_Finger2)")]
    [InlineData("Spine", "Spine", null, "Kręgosłup (Spine)")]
    [InlineData("L_Leg", "L_Leg", null, "Goleń (L_Leg)")]
    [InlineData("Arrow_joint", "Arrow_joint", null, "Strzała (Arrow_joint)")]
    [InlineData("r1", "r1", null, "r1")]
    public void Bones_have_sides_and_polish_names(string bone, string pair, bool? isLeft, string name)
    {
        string[] all = ["L_Hand", "R_Hand", "L_ForeArm_Twist", "R_ForeArm_Twist", "Bip Left Thigh", "Bip Right Thigh", "L_Finger2", "R_Finger2", "Spine", "L_Leg", "Arrow_joint", "r1"];
        Assert.Equal((pair, isLeft, name), (BoneSides.FindPair(bone, all), BoneSides.IsLeft(bone, all), BoneNames.Describe(bone, all)));
    }

    [Fact]
    public void Lines_lock_only_for_parts_that_end_on_them()
    {
        Assert.True(Kit.IsCutLocked);
        Assert.False(Kit.WithoutPart("a").IsCutLocked); // Kosa i kapelusz nie mają krawędzi cięcia.
        Assert.Equal(8, Kit.Combinations);
        Assert.Equal("kaptur 2", Kit.FindFreeName("kaptur"));
    }

    [Fact]
    public void Only_an_empty_place_can_be_removed()
    {
        var kit = Kit.WithSlot("Kaptur", out var id);
        Assert.Equal(0, kit.CountTriangles(id));
        Assert.Equal(3, kit.CountTriangles("torso"));
        Assert.Same(kit, kit.WithoutSlot("head"));

        kit = (kit with { Cut = [1, 1, 1, 1, 1, 2] }).WithoutSlot("head");
        Assert.Equal(["torso", "mesh-1", id], kit.Slots.Select(slot => slot.Id));
        Assert.Equal([0, 0, 0, 0, 0, 1], kit.Cut);
    }

    [Fact]
    public void Random_look_uses_only_parts_of_the_place()
    {
        for (var seed = 0; seed < 20; seed++)
            Assert.All(Kit.Shuffle(new(seed)).Choices, choice => Assert.Equal(choice.Key, Kit.FindPart(choice.Value)?.Slot));
    }

    [Fact]
    public void Random_look_leaves_what_is_locked()
    {
        var kit = (Kit with { Look = new KitLook().Choose("head", KitLook.None).Toggle("b") }).ToggleLock("head", null).ToggleLock(null, KitGroup.Other);
        Assert.True(kit.IsLocked("head", null) && kit.IsLocked(null, KitGroup.Other) && !kit.IsLocked("torso", null));

        KitLook[] looks = [.. Enumerable.Range(0, 20).Select(seed => kit.Shuffle(new(seed)))];
        Assert.All(looks, look => Assert.Equal((KitLook.None, "b"), (look.Choices["head"], Assert.Single(look.Additions))));
        Assert.Equal(2, looks.Select(look => look.Choices.GetValueOrDefault("mesh-1")).Distinct().Count());
        Assert.False(kit.ToggleLock("head", null).IsLocked("head", null));
    }

    [Theory]
    [InlineData("#1c5674")]
    [InlineData("#701f1a")]
    [InlineData("#33502a")]
    [InlineData("#808080")]
    public void Color_comes_back_from_hue_saturation_and_value(string color)
    {
        var (hue, saturation, value) = KitDye.ToHsv(KitDye.Parse(color));
        Assert.Equal(color, KitDye.Format(KitDye.FromHsv(hue, saturation, value)));
    }

    [Fact]
    public void Every_kit_has_its_own_folder()
    {
        var store = new ModelKitStore(_folder.Path);
        var (first, second) = (store.Add(Kit), store.Add(Kit with { Name = "Chłop" }));
        store.WriteFile(second, "a.glb", [1, 2, 3]);
        File.WriteAllText(Path.Combine(store.GetFolder(second), "szkic.blend"), "moje");

        Assert.Equal(("Chłop", "Chłop 2"), (first.Folder, second.Folder));
        Assert.Equal(2, store.Load(out _).Count);
        store.Remove(first);
        store.Remove(second);
        Assert.False(Directory.Exists(store.GetFolder(first)));
        // Obcy plik zostaje.
        Assert.Equal(["szkic.blend"], Directory.GetFiles(store.GetFolder(second)).Select(Path.GetFileName));
        Assert.Empty(store.Load(out _));
    }

    [Fact]
    public void New_part_is_kept_in_the_folder_of_the_kit()
    {
        var store = new ModelKitStore(_folder.Path);
        var kit = store.AddPart(store.Add(Kit), "Kaptur", "head", 7, [1, 2, 3], out var part);
        var texture = store.AddTexture(kit, "Skóra", [4, 5, 6]);
        Assert.True(KitTexture.IsNameOf(texture.File));
        Assert.False(KitTexture.IsNameOf(part.File));
        var changed = part with { Textures = [texture], Finish = new(Gloss: 0.5f, IsGlowing: true), Removed = KitOrigin.Pack([1, 9]), Motion = new(KitMotionKind.Bone, "Head"), IsMirrored = true, HidesBody = true, Group = KitGroup.Head, Dyes = [new("#14506e", "#701f1a")],
            Paint = [new("Skóra", "Kaptur.tekstura-1.png")], Decals = [new("herb", "Lew", "Lew.tekstura-2.png", 3, 0.2f, 0.3f, 0.5f, 45, 0.8f) { IsFlipped = true }],
            Shape = new KitShape(2, 1.5f, -0.5f, 30, 90, 0.2f).WithAxis(KitAxis.Height, new(1, 2, 3), new(0, 0, 4)),
            Effects = [new("ogien", "Ogień", "Fx/Fire.(Effect).xdb", 0.5f) { Triangle = 7, Spots = 3, From = 0.4f, Speed = 2, X = 1, TurnZ = 90 }] };
        store.Save(kit.WithPart(changed));

        Assert.Equal(("Kaptur 2", "head", "Kaptur 2.glb", 7), (part.Name, part.Slot, part.File, part.Triangles));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(store.GetFolder(kit), part.File)));
        var loaded = Assert.Single(store.Load(out _)).FindPart(part.Id)!;
        Assert.Equal(changed.Dyes, loaded.Dyes);
        Assert.Equal(changed.Textures, loaded.Textures);
        Assert.Equal([1, 9], Enumerable.Range(0, 20).Where(triangle => KitOrigin.Has(loaded.Removed, triangle)));
        Assert.Equal(changed.Effects, loaded.Effects);
        Assert.Equal(changed.Paint, loaded.Paint);
        Assert.Equal(changed.Decals, loaded.Decals);
        Assert.Equal((true, new System.Numerics.Vector3(0, 0, 4)), (loaded.HasLayers, loaded.Shape.Along));
        Assert.Equal(changed, loaded with { Paint = changed.Paint, Decals = changed.Decals, Effects = changed.Effects, Dyes = changed.Dyes, Textures = changed.Textures, Removed = changed.Removed });
        // Ten sam plik drugi raz już jest, ale na innym miejscu to inna część.
        Assert.Equal(part.Id, store.FindSame(kit, "head", [1, 2, 3])?.Id);
        Assert.Null(store.FindSame(kit, null, [1, 2, 3]));
        Assert.Null(store.FindSame(kit, "head", [1, 2, 4]));
    }

    [Fact]
    public void Part_from_the_library_remembers_its_source_and_old_versions_disappear()
    {
        var store = new ModelKitStore(_folder.Path);
        var piece = new LibraryPiece("Kaptur", "head", null, 7, 0, 0, [], [1, 2, 3]) { Key = "head" };
        var kit = store.AddPart(store.Add(Kit), piece, new("element", "wersja-1", piece.Key, 5000), out var part);
        Assert.True(KitSource.IsNameOf(part.File));
        Assert.False(KitSource.IsNameOf("Kaptur.glb"));

        // Druga wersja leży obok pierwszej, żeby „Cofnij” miało do czego wrócić.
        var file = store.WriteVersion(kit, part.Name, [4, 5, 6]);
        var old = Path.Combine(store.GetFolder(kit), part.File);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(old));
        store.Save(kit.WithPart(part with { File = file, Source = part.Source! with { Stamp = "wersja-2" } }));
        var loaded = Assert.Single(store.Load(out _));
        Assert.Equal(new KitSource("element", "wersja-2", "head", 5000), loaded.FindPart(part.Id)!.Source);
        store.RemoveOldTextures(loaded);
        Assert.Equal((false, true), (File.Exists(old), File.Exists(Path.Combine(store.GetFolder(kit), file))));
    }

    [Fact]
    public void Recording_belongs_to_the_look_and_disappears_when_nothing_uses_it()
    {
        var store = new ModelKitStore(_folder.Path);
        var kit = store.Add(Kit);
        var (cry, old) = (store.AddSound(kit, "Okrzyk: 1", [.. "OggS"u8, 1]), store.AddSound(kit, "Stary", [.. "RIFF"u8, 1]));
        Assert.EndsWith(".ogg", cry.File, StringComparison.Ordinal);
        Assert.EndsWith(".wav", old.File, StringComparison.Ordinal);
        Assert.True(KitSound.IsNameOf(cry.File));
        Assert.False(KitSound.IsNameOf("Kaptur.wav"));
        Assert.Equal(cry.File, store.AddSound(kit, "Okrzyk: 1", [.. "OggS"u8, 1]).File);

        kit = kit with { Look = kit.Look.WithMove(new("cios") { Sound = cry with { Volume = 0.5f } }).WithMove(new("marsz") { Sound = new("cisza") }), MapLimit = null };
        store.Save(kit);
        var loaded = Assert.Single(store.Load(out _));
        Assert.Equal(kit.Look.Moves, loaded.Look.Moves);
        Assert.Equal((true, null), (loaded.Look.FindMove("marsz").Sound!.IsSilent, loaded.MapLimit));
        Assert.Contains(cry.File, loaded.Files);
        store.RemoveOldTextures(loaded);
        Assert.Equal([true, false], new[] { cry, old }.Select(sound => File.Exists(Path.Combine(store.GetFolder(kit), sound.File))));
        // Animacja, która wróciła do dźwięku z gry, niczego już nie zmienia.
        Assert.Empty(new KitLook().WithMove(new("cios") { Sound = cry }).WithMove(new("cios")).Moves);
    }

    [Fact]
    public void Place_of_a_part_is_kept_in_the_kit_and_an_older_kit_has_none()
    {
        var store = new ModelKitStore(_folder.Path);
        var place = new KitPlace(X: 0.5f, TurnY: 30, SizeZ: 1.2f, Pull: 0.75f);
        var kit = store.Add(Kit).WithPlace("b", place);
        store.Save(kit);

        Assert.Equal([KitPlace.Original, place, KitPlace.Original], Assert.Single(store.Load(out _)).Parts.Select(part => part.Place));
        var path = Path.Combine(store.GetFolder(kit), "zestaw.json");
        var old = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var part in old["Parts"]!.AsArray())
            Assert.True(part!.AsObject().Remove("Place"));
        File.WriteAllText(path, old.ToJsonString());
        Assert.All(Assert.Single(store.Load(out _)).Parts, part => Assert.True(part.Place.IsOriginal));
    }

    [Theory]
    [InlineData(20, 30, 40)]
    [InlineData(-170, 60, 175)]
    [InlineData(0, 90, 25)]
    [InlineData(35, -90, 0)]
    public void Turn_can_be_read_back_from_the_rotation(float x, float y, float z)
    {
        var rotation = new KitPlace(TurnX: x, TurnY: y, TurnZ: z).Rotation;
        var again = KitPlace.Original.WithRotation(rotation).Rotation;

        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            Assert.InRange(Vector3.Distance(Vector3.TransformNormal(axis, rotation), Vector3.TransformNormal(axis, again)), 0, 1e-3f);
    }

    [Fact]
    public void Damaged_kit_is_reported_and_left_alone()
    {
        var store = new ModelKitStore(_folder.Path);
        var kit = store.Add(Kit);
        var path = Path.Combine(store.GetFolder(kit), "zestaw.json");
        File.WriteAllText(path, "{");
        store.Add(Kit with { Name = "Dobry" });

        Assert.Equal("Dobry", Assert.Single(store.Load(out var problems)).Name);
        Assert.Contains("Chłop", Assert.Single(problems), StringComparison.Ordinal);
        Assert.Equal("{", File.ReadAllText(path));
    }

    [Fact]
    public void Changed_motion_belongs_to_the_look()
    {
        var loan = new KitLoan("attack00", "Units/Giant/attack.xdb", "Units/Giant.(Model).xdb");
        var look = new KitLook().WithMove(new("a#") { Speed = 1.5f }).WithMove(new("b#") { Loan = loan });

        Assert.Equal((1.5f, null, loan), (look.FindMove("a#").Speed, look.FindMove("a#").Loan, look.FindMove("b#").Loan));
        Assert.True(look.FindMove("c#").IsOriginal);
        // Kolejność zmian nic nie znaczy, a wrócenie do ruchu z gry nie zostawia śladu.
        Assert.True(look.IsSame(new KitLook().WithMove(new("b#") { Loan = loan }).WithMove(new("a#") { Speed = 1.5f })));
        Assert.False(look.IsSame(new()));
        Assert.True(look.WithMove(new("a#")).WithMove(new("b#")).IsSame(new()));
        Assert.True(look.IsOriginal);
    }

    [Fact]
    public void Mirrored_copy_has_its_effect_on_the_other_side()
    {
        var kit = new ModelKit("Rycerz", "a.xdb") { Parts = [new("bark", "Bark", null, "bark.glb", 1) { Effects = [new("e", "Blask", "glow.xdb", 1) { Bone = "L_Hand", X = 2, Y = 3, TurnX = 10, TurnZ = 40, Size = 1.5f }] }] };

        kit.WithCopy("bark", isMirrored: true, ["L_Hand", "R_Hand"], out var copy);

        var effect = Assert.Single(copy.Effects);
        Assert.Equal((-2f, 3f, 10f, -40f, 1.5f), (effect.X, effect.Y, effect.TurnX, effect.TurnZ, effect.Size));
        Assert.Equal("R_Hand", effect.Bone);
    }

    [Fact]
    public void Effect_is_either_on_the_part_or_at_a_bone()
    {
        var spread = new KitEffect("e", "Ogień", "fire.xdb", 1) { Spots = 3, X = 1, TurnZ = 40 };
        Assert.Equal(spread, spread.PutOn(null)); // Leży już wzdłuż części, więc dopasowanie zostaje.

        var pinned = (spread with { Triangle = 7 }).PinTo("Head");
        Assert.Equal((false, (string?)"Head", (int?)null, Vector3.Zero, 40f, 3), (pinned.IsSpread, pinned.Bone, pinned.Triangle, pinned.Move, pinned.TurnZ, pinned.Spots));
        var back = pinned.WithMove(new(1, 2, 3)).PutOn(5);
        Assert.Equal((false, (string?)null, (int?)5, Vector3.Zero), (back.IsSpread, back.Bone, back.Triangle, back.Move));
        Assert.True(back.PutOn(null).IsSpread);
    }

    [Theory]
    [InlineData(0, 0, 90)]
    [InlineData(1, 90, 0)]
    public void Effect_turns_around_the_axis_of_the_world(int axis, float turnZ, float turned)
    {
        // Efekt obrócony wcześniej w poziomie dalej pochyla się dokładnie tak, jak pokazuje pierścień.
        var around = axis == 0 ? Vector3.UnitX : Vector3.UnitY;
        var effect = (new KitEffect("e", "Ogień", "fire.xdb", 1) { TurnZ = turnZ }).WithTurn(around, MathF.PI / 2);

        var up = Vector3.Transform(Vector3.UnitZ, effect.Rotation);
        Assert.Equal(axis == 0 ? new(0, -1, 0) : new Vector3(1, 0, 0), up, (a, b) => Vector3.Distance(a, b) < 1e-3f);
        Assert.Equal(turned, axis == 0 ? effect.TurnX : 0, 0.01f);
    }

    [Fact]
    public void Only_a_part_apart_from_the_body_chooses_its_motion()
    {
        var kit = new ModelKit("Rycerz", "a.xdb") { Slots = [new("body", "Tułów"), new("sword", "Broń", IsWhole: true)] };

        Assert.Equal([false, true, true], new[] { "body", "sword", null }.Select(slot => kit.CanChooseMotion(new("p", "Część", slot, "p.glb", 1))));
    }
}
