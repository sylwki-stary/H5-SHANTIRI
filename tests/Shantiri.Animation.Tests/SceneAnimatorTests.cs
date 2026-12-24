using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Animation.Tests;

public sealed class SceneAnimatorTests
{
    private static readonly MotionCurve Empty = new(0, [], []);

    [Fact]
    public void Actors_repeat_their_own_clips_and_the_camera_its_shot()
    {
        // Model jedzie wzdłuż osi X, a kamera wzdłuż Y. Oba klipy trwają po 2 sekundy.
        var actor = new ModelContent("actor", [new(new([], [], []), new())], default, default, []) { Skeleton = CreateSkeleton("Root") };
        var camera = new SceneCamera(default, 10, 0, 0, 40);
        var lamp = new PointLight(Vector3.One, 3, Vector3.One) { IsStill = true };
        var scene = new ModelContent("scene", [], default, default, [])
        {
            Scene = new([new(actor, new(CreateClip("Root", new(4, 0, 0)), 1, 0, [])), new(actor, null)], [lamp], camera, null),
        };
        // Ujęcie zaczyna się w połowie klipu, więc trwa sekundę.
        var flight = new CameraFlight(CreateSkeleton("camera"), CreateClip("camera", new(0, 4, 0)), 1, 1, camera);
        var animation = new AnimationContent(new("", flight.Duration, 0, [], [], []), 1, 0, []) { Flight = flight };

        var pose = new ClipAnimator().GetPose(scene, animation, 0.5f, 2);

        Assert.Equal(1, flight.Duration);
        Assert.Equal(2, pose.Models.Count);
        Assert.Equal(1, pose.Models[0].Pose.Bones[0].Translation.X, 0.001f); // sekunda 2,5 to pół sekundy w drugim powtórzeniu
        Assert.Empty(pose.Models[1].Pose.Bones);
        Assert.Equal([lamp], pose.Lights);
        // Oko jest w miejscu kości, a punkt patrzenia 10 jednostek dalej.
        Assert.Equal(new(0, 3 + 10, 0), pose.Camera!.Target);
        Assert.Equal((0, 0, 40), (pose.Camera.Yaw, pose.Camera.Pitch, pose.Camera.FieldOfView));
    }

    private static SkeletonContent CreateSkeleton(string bone) => new("", [new(bone, -1, new(default, Quaternion.Identity, Matrix4x4.Identity), Matrix4x4.Identity)]);

    private static ClipContent CreateClip(string bone, Vector3 end) =>
        new("", 2, 0.1f, [new(bone, new(1, [0, 2], [0, 0, 0, end.X, end.Y, end.Z]), Empty, Empty)], [], []);
}
