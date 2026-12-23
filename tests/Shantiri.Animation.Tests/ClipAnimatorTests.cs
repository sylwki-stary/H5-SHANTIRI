using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Animation.Tests;

public sealed class ClipAnimatorTests
{
    private static readonly MotionCurve Empty = new(0, [], []);
    private static readonly float[] Knots = [0, 1, 2.5f, 3, 4];

    // Oczekiwane liczby policzył wzór z badań: research/reproduction/rn21a.py w H5-Render, sprawdzony tam z kodem granny2.dll.
    [Theory]
    [InlineData(0, new float[] { 2, 2, 2, -1, 4, 1 })]
    [InlineData(1, new float[] { 0, 0.8f, 2, 0.6f, 2, 1 })]
    [InlineData(2, new float[] { 0, 0.128f, 0.8f, 1.16867f, -0.28f, 1 })]
    [InlineData(3, new float[] { 0, 0.01707f, 0.26667f, 0.96713f, 0.24267f, 1 })]
    public void Curve_of_each_degree_matches_the_research(int degree, float[] expected)
    {
        var curve = new MotionCurve(degree, Knots, [0, 2, -1, 4, 1]);
        float[] times = [0, 0.4f, 1, 1.7f, 2.8f, 4];
        var value = new float[1];

        for (var i = 0; i < times.Length; i++)
        {
            Assert.True(CurveSampler.TryRead(curve, times[i], 0, value));
            Assert.Equal(expected[i], value[0], 0.0001f);
        }
    }

    [Theory]
    [InlineData(0.5f, 0, 0, 0.0767f, 0.99705f)]
    [InlineData(1.6f, 0, 0, -0.45829f, -0.8888f)]
    [InlineData(2.9f, 0, -0.50258f, -0.86452f, -0.00414f)]
    public void Rotations_match_the_research(float time, float x, float y, float z, float w)
    {
        var curve = new MotionCurve(2, [0, 1, 2, 3], [0, 0, 0, 1, 0, 0, -0.6f, -0.8f, 0, 0, 1, 0, 0, 0.6f, 0.8f, 0]);
        var value = new float[4];

        CurveSampler.TryRead(curve, time, 0, value);

        Assert.InRange(Vector4.Distance(new(x, y, z, w), Vector4.Normalize(new(value))), 0, 0.0001f);
    }

    [Fact]
    public void Constant_empty_and_frame_curves_are_not_blended()
    {
        var value = new float[1];
        Assert.False(CurveSampler.TryRead(Empty, 1, 0, value));
        CurveSampler.TryRead(new(2, [0], [5]), 3, 9, value);
        Assert.Equal(5, value[0]);
        CurveSampler.TryRead(new(0, [], [1, 2, 3]), 0, 1, value);
        Assert.Equal(2, value[0]);
        CurveSampler.TryRead(new(0, [], [1, 2, 3]), 0, 9, value);
        Assert.Equal(3, value[0]);
    }

    [Fact]
    public void Bones_follow_their_parents_and_tracks_match_by_name()
    {
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        Bone[] bones =
        [
            CreateBone("Root", -1, Vector3.Zero, Vector3.Zero),
            CreateBone("Arm", 0, new(1, 0, 0), new(1, 0, 0)),
            CreateBone("hand", 1, new(1, 0, 0), new(2, 0, 0)),
        ];
        BoneTrack[] tracks =
        [
            new("Hand", Constant(9, 9, 9), Empty, Empty),                       // inna wielkość liter to inna kość
            new("Root", Constant(0, 0, 5), Constant(turned.X, turned.Y, turned.Z, turned.W), Empty),
        ];

        var pose = new ClipAnimator().GetPose(CreateModel(bones), CreateAnimation(tracks, []), 0.5f);

        // Dłoń na końcu ręki, a cały korzeń obrócony o 90 stopni i podniesiony.
        AssertNear(new(0, 2, 5), Vector3.Transform(new(2, 0, 0), pose.Bones[2]));
        AssertNear(new(-1, 2, 5), Vector3.Transform(new(2, 1, 0), pose.Bones[2]));
    }

    [Fact]
    public void Empty_curve_is_neutral_and_missing_track_is_the_rest_pose()
    {
        Bone[] bones = [CreateBone("a", -1, new(3, 0, 0), new(3, 0, 0)), CreateBone("b", -1, new(3, 0, 0), new(3, 0, 0))];
        BoneTrack[] tracks = [new("a", Empty, Empty, Constant(2, 0, 0, 0, 1, 0, 0, 0, 1))];

        var pose = new ClipAnimator().GetPose(CreateModel(bones), CreateAnimation(tracks, []), 0);

        AssertNear(new(2, 0, 0), Vector3.Transform(new(4, 0, 0), pose.Bones[0]));
        AssertNear(new(4, 0, 0), Vector3.Transform(new(4, 0, 0), pose.Bones[1]));
    }

    [Fact]
    public void Opacity_comes_from_the_track_named_after_the_mesh()
    {
        var model = CreateModel([], "Flag", "Body") with { Skeleton = null };
        NumberTrack[] numbers = [new("Flag.Transparency", new(1, [0, 1], [0, 1.5f])), new("Transparency", Constant(1))];
        var animator = new ClipAnimator();
        var clip = CreateAnimation([], numbers);

        Assert.Equal([0.25f, 1], animator.GetPose(model, clip, 0.5f).Opacity);
        Assert.Equal([0, 1], animator.GetPose(model, clip, 7).Opacity);
        Assert.Empty(animator.GetPose(model, clip, 0).Bones);
    }

    [Fact]
    public void Walking_clip_stays_in_place()
    {
        BoneTrack[] tracks = [new("Root", new(1, [0, 1], [0, 0, 0, 0, -6, 0]), Empty, Empty)];
        var model = CreateModel([CreateBone("Root", -1, Vector3.Zero, Vector3.Zero)]);

        var pose = new ClipAnimator().GetPose(model, CreateAnimation(tracks, []) with { MovementSpeed = 6 }, 0.75f);

        AssertNear(Vector3.UnitX, Vector3.Transform(Vector3.UnitX, pose.Bones[0]));
    }

    private static AnimationContent CreateAnimation(BoneTrack[] tracks, NumberTrack[] numbers) =>
        new(new("", 1, 0.1f, tracks, numbers, []), 1, 0, []);

    private static MotionCurve Constant(params float[] values) => new(0, [0], values);

    /// <param name="place">Miejsce kości w siatce.</param>
    private static Bone CreateBone(string name, int parent, Vector3 rest, Vector3 place) =>
        new(name, parent, new(rest, Quaternion.Identity, Matrix4x4.Identity), Matrix4x4.CreateTranslation(-place));

    private static ModelContent CreateModel(Bone[] bones, params string[] meshes) =>
        new("test", [.. meshes.Select(name => new ModelPart(new([], [], []), new()) { MeshName = name })], default, default, [])
        {
            Skeleton = new("test", bones),
        };

    private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.InRange(Vector3.Distance(expected, actual), 0, 0.0001f);
}
