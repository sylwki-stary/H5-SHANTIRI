using System.Numerics;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class ObjectDesignTests
{
    private static readonly SkeletonContent Skeleton = new("s", [Bone("Root"), Bone("Head"), Bone("Effect2"), Bone("Effects")]);

    private static readonly ObjectDesign Design = new(ObjectDesign.FindClips([Animation("idle00", "idle"), Animation("move", "move"), Animation("run", "MOVE")]), []);

    [Fact]
    public void Names_of_the_same_animation_are_one_clip() =>
        Assert.Equal([("idle00", "idle#"), ("move, run", "move#")], Design.Clips.Select(clip => (clip.Name, clip.Key)));

    [Fact]
    public void Merged_effects_keep_every_part_and_the_clip_of_the_first()
    {
        var design = Design.Add("A", "idle#", [Part("a", "Head")]).Add("B", "move#", [Part("b"), Part("c")]).Add("C", "move#", [Part("d")]);

        var merged = design.Merge([3, 1]);

        Assert.Equal([1, 2], merged.Effects.Select(effect => effect.Id));
        Assert.Equal(("A + C", "idle#"), (merged.Effects[0].Name, merged.Effects[0].Clip));
        Assert.Equal([("a", "Head"), ("d", "")], merged.GetParts("IDLE#").Select(part => (part.Name, part.Place.Bone)));
        Assert.Equal(3, design.Effects.Count); // Poprzedni opis się nie zmienia, więc można do niego wrócić.
        Assert.Same(design, design.Merge([1]));
    }

    [Fact]
    public void Only_one_effect_fits_an_animation()
    {
        var design = Design.Add("A", "move#", [Part("a")]).Add("B", "move#", [Part("b")]);

        var problem = Assert.Single(design.FindProblems(Skeleton));

        Assert.Equal((1, true, true), (problem.Effect, problem.IsBlocking, problem.IsConflict));
        Assert.Empty(design.MergeClip(2).FindProblems(Skeleton));
        Assert.Empty(design.SetClip(2, "idle#").FindProblems(Skeleton));
        Assert.True(Assert.Single(design.Remove(1).SetClip(2, "brak#").FindProblems(Skeleton)).IsBlocking);
    }

    [Fact]
    public void Effect_added_to_all_clips_joins_the_ones_already_there()
    {
        var design = Design.Add("A", "idle#", [Part("a")]).Add("B", "move#", [Part("b")]).AddToAllClips(2);

        Assert.Equal(["a", "b"], design.GetParts("idle#").Select(part => part.Name));
        Assert.Equal(["b"], design.GetParts("move#").Select(part => part.Name));
        Assert.Equal(2, Design.Add("A", "idle#", [Part("a")]).AddToAllClips(1).Effects.Count);
    }

    [Fact]
    public void Last_part_takes_the_effect_with_it()
    {
        var design = Design.Add("A", "idle#", [Part("a"), Part("b")]).RemovePart(1, 0);

        Assert.Equal("b", Assert.Single(design.GetParts("idle#")).Name);
        Assert.Empty(design.RemovePart(1, 0).Effects);
    }

    [Fact]
    public void Bone_must_have_exactly_the_same_name()
    {
        var design = Design.Add("A", "idle#", [Part("a", "head"), Part("b", "Head"), Part("c")]);

        var problem = Assert.Single(design.FindProblems(Skeleton));

        Assert.Contains("head", problem.Text);
        Assert.False(problem.IsBlocking);
        Assert.Empty(design.SetPart(1, 0, Part("a", "Root")).FindProblems(Skeleton));
    }

    [Fact]
    public void Only_animations_with_a_changed_effect_are_saved()
    {
        var part = Part("a");
        var original = new ObjectDesign([Animation("idle", "idle.xdb"), Animation("move", "move.xdb"), Animation("death", "death.xdb")], [])
            .Add("ogień", "idle.xdb#", [part]).Add("dym", "move.xdb#", [part]);

        Assert.Empty(original.FindChanges(original));
        Assert.Empty(original.SetPart(1, 0, part with { }).FindChanges(original));
        var changes = original.SetPart(1, 0, part with { Speed = 2 }).Remove(2).FindChanges(original);
        Assert.Equal([("idle", 1), ("move", 0)], changes.Select(change => (change.Clip.Name, change.Parts.Count)));
    }

    [Fact]
    public void Light_can_hold_only_a_numbered_bone()
    {
        Assert.Equal(["Effect2"], (Part("a") with { Kind = EffectPartKind.Light }).FindBones(Skeleton));
        Assert.Equal(4, Part("a").FindBones(Skeleton).Count());
        Assert.Empty(Part("a").FindBones(null));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(30, -40, 170)]
    [InlineData(-120, 15, -60)]
    [InlineData(20, 90, 0)]
    [InlineData(20, -90, 0)]
    public void Angles_survive_the_change_to_rotation_and_back(float x, float y, float z)
    {
        var angles = RotationAngles.FromRotation(RotationAngles.ToRotation(new(x, y, z)));

        Assert.True(Vector3.Distance(new(x, y, z), angles) < 0.1f, angles.ToString());
    }

    [Fact]
    public void Rotation_goes_around_x_then_y_then_z()
    {
        var turned = Vector3.Transform(Vector3.UnitY, RotationAngles.ToRotation(new(90, 90, 0)));

        Assert.True(Vector3.Distance(Vector3.UnitX, turned) < 0.001f, turned.ToString());
        Assert.Equal(default, RotationAngles.FromRotation(default));
    }

    private static Bone Bone(string name) => new(name, -1, default, Matrix4x4.Identity);

    private static ModelAnimation Animation(string name, string path) =>
        new(name, "Arena", new("Anim", path, []) { Link = new(path, null, null, false) });

    private static EffectPart Part(string name, string bone = "") => new(EffectPartKind.Particles, name,
        new("ParticleInstance", ResourceKind.Particles, null, []), new(default, Quaternion.Identity, 1, bone), 1);
}
