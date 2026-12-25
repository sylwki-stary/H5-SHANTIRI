using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Kits;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Proporcje stojącej postaci z rozłożonymi rękami. Barki są na wysokości 8, a biodra na 4.</summary>
public sealed class BodyShapeTests
{
    private const int Chest = 2, Head = 3, LeftArm = 4, LeftForearm = 5, LeftHand = 6, LeftLeg = 8, LeftKnee = 9, LeftFoot = 10, Sword = 12;

    private readonly BodyShape _shape = new(new("Human",
    [
        Bone("Root", -1, 0, 0, 0), Bone("Hip", 0, 0, 0, 4), Bone("Chest", 1, 0, 0, 7), Bone("Head", 2, 0, 0, 9),
        Bone("L_Shoulder", 2, 1, 0, 8), Bone("L_ForeArm", 4, 3, 0, 8), Bone("L_Hand", 5, 5, 0, 8), Bone("L_Finger", 6, 5.5f, 0, 8),
        Bone("L_Thigh", 1, 0.5f, 0, 4), Bone("L_Knee", 8, 0.5f, 0, 2), Bone("L_Foot", 9, 0.5f, 0, 0.5f),
        Bone("R_Shoulder", 2, -1, 0, 8), Bone("Sword", 0, 5, -1, 8), Bone("R_ForeArm", 11, -3, 0, 8), Bone("R_Thigh", 1, -0.5f, 0, 4), Bone("R_Knee", 14, -0.5f, 0, 2),
    ]), 10);

    private static Bone Bone(string name, int parent, float x, float y, float z) => new(name, parent, ExchangeFixture.Place(x, y, z), Matrix4x4.CreateTranslation(-x, -y, -z));

    [Fact]
    public void Standing_body_has_every_region() => Assert.Equal(new(true, true, true, true, true, true), _shape.Regions);

    [Fact]
    public void Head_and_hands_grow_from_their_joints()
    {
        Assert.Equal(new(0, -1.5f, 10.5f), Move(new(Head: 1.5f), new(0, -1, 10), Head));
        Assert.Equal(new(7, 0, 8), Move(new(Hands: 2), new(6, 0, 8), LeftHand));
        Assert.Equal(new(0, -1, 10), Move(new(Hands: 2, Arms: 2, Legs: 2), new(0, -1, 10), Head));
    }

    [Fact]
    public void Limbs_get_thicker_but_not_longer_and_feet_stay()
    {
        Assert.Equal(new(4, 1, 8), Move(new(Arms: 2), new(4, 0.5f, 8), LeftForearm));
        Assert.Equal(new(1.5f, 0, 1), Move(new(Legs: 2), new(1, 0, 1), LeftKnee));
        Assert.Equal(new(0.5f, -1, 0.2f), Move(new(Legs: 2), new(0.5f, -1, 0.2f), LeftFoot));
    }

    [Fact]
    public void Wider_shoulders_take_the_arm_along_but_leave_the_hand_on_the_weapon()
    {
        var wide = new KitProportions(Shoulders: 1.2f);

        Assert.Equal(new(1.2f, 0, 8), Move(wide, new(1, 0, 8), Chest));
        Assert.Equal(new(1.2f, 0, 8), Move(wide, new(1, 0, 8), LeftArm));
        Assert.Equal(new(3, 0, 8), Move(wide, new(3, 0, 8), LeftArm));
        Assert.Equal(new(5, 0, 8), Move(wide, new(5, 0, 8), LeftHand));
        Assert.Equal(new(5, -1, 9), Move(wide with { Hands = 2, Arms = 2 }, new(5, -1, 9), Sword));
    }

    [Fact]
    public void Thicker_torso_ends_where_the_limbs_begin()
    {
        var thick = new KitProportions(Torso: 1.4f);

        Assert.True(Move(thick, new(0, -1, 5.5f), Chest).Y < -1.35f);
        Assert.Equal(new(1, -1, 8), Move(thick, new(1, -1, 8), Chest));
        Assert.Equal(new(1, -1, 4), Move(thick, new(1, -1, 4), Chest));
    }

    [Fact]
    public void Vertex_between_two_bones_moves_with_both_and_its_normal_stays_across_the_surface()
    {
        var (position, normal) = _shape.Move(new(Arms: 2), new(4, 0.5f, 8), Vector3.UnitY, [new(LeftForearm, 0.5f), new(Sword, 0.5f)]);

        Assert.Equal(new(4, 0.75f, 8), Vector3.Round(position * 1000) / 1000);
        Assert.Equal(1, Vector3.Dot(normal, Vector3.UnitY), 1e-3f);
        Assert.Equal((new Vector3(1, 2, 3), Vector3.UnitX), _shape.Move(new(Head: 2), new(1, 2, 3), Vector3.UnitX, []));
    }

    [Fact]
    public void Model_without_a_skeleton_has_no_proportions() => Assert.False(new BodyShape(null, 10).Regions.HasAny);

    private Vector3 Move(KitProportions change, Vector3 place, int bone) => Vector3.Round(_shape.Move(change, place, Vector3.UnitZ, [new(bone, 1)]).Position * 1000) / 1000;
}
