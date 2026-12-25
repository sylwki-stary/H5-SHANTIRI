using System.Numerics;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class PreviewTests
{
    [Fact]
    public void Surface_has_one_choice_at_a_time()
    {
        var options = new PreviewOptions();
        var changes = 0;
        options.PropertyChanged += (_, _) => changes++;

        options.IsPlain = true;
        options.IsTextured = false; // Przycisk zgłasza, że przestał być wybrany.
        Assert.Equal((SurfaceView.Plain, 1), (options.Surface, changes));
        options.IsWires = true;
        Assert.Equal((false, false, true, false), (options.IsTextured, options.IsPlain, options.IsWires, options.HasSurface));
        options.IsWires = true;
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Bones_stand_where_the_mesh_has_them_and_unused_ones_are_hooks()
    {
        Bone Create(string name, int parent, Vector3 place) => new(name, parent, default, Matrix4x4.CreateTranslation(-place));
        var skeleton = new SkeletonContent("test", [Create("Global", -1, default), Create("Head", 0, new(0, 0, 5)), Create("r1", 1, new(1, 0, 5)), Create("Hand", 0, new(2, 0, 3))]);
        SkinWeights[] skin =
        [
            new(Vector4.Zero, 255, 1),                               // jedna kość: waga się nie liczy
            new(new(0.5f, 0.5f, 0, 0), 128 | 127 << 8, 1 | 2 << 8),
            new(new(1, 0, 0, 0), 128 | 127 << 8, 1 | 3 << 8),        // druga kość ma wagę zero
        ];

        var bones = ModelBones.Find(skeleton, [new([], [], skin)]);

        Assert.Equal(new Vector3(1, 0, 5), bones[2].Place);
        Assert.Equal([true, false, false, true], bones.Select(bone => bone.IsFree));
        Assert.Equal("Głowa (Head)", ModelBones.Describe(bones, 1));
        Assert.Equal("r1, idzie za: Głowa (Head)", ModelBones.Describe(bones, 2));
        Assert.Throws<InvalidDataException>(() => ModelBones.Find(new("test", [new("Flat", -1, default, default)]), []));
    }
}
