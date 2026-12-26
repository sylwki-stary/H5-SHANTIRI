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

    [Fact]
    public void Same_actors_share_a_pose_and_take_their_effects_with_them()
    {
        var actor = new ModelContent("actor", [new(new([], [], []), new())], default, default, []) { Skeleton = CreateSkeleton("Root") };
        var walk = new AnimationContent(CreateClip("Root", new(4, 0, 0)), 1, 0, []);
        var place = Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(10, 0, 0);
        var spark = new ParticleSprite(null!, new(1, 0, 0), new(1, 1), default, 0, 0, 0, 0, 0);
        var lamp = new PointLight(new(0, 1, 0), 3, Vector3.One);
        SceneActor[] actors = [new(actor, walk), new(actor, walk) { Place = place, Outline = OutlineColors.Object, Source = new(1, new("Item", "", [])) }, new(actor with { Parts = [] }, walk) { Place = place }];
        var scene = new SceneContent(actors, [], new(default, 10, 0, 0, 40), null);
        var animator = new FixedAnimator(new([], [1]) { Sprites = [spark], Lights = [lamp] });

        var pose = SceneAnimator.AddActors(new([], []), scene, 0, animator);

        Assert.Equal(2, animator.Calls); // drugi model ma tę samą pozę co pierwszy, a trzeci jest inny
        Assert.Equal([Matrix4x4.Identity, place], pose.Models.Select(model => model.Place)); // model bez części to sam efekt
        Assert.Equal([null, OutlineColors.Object], pose.Models.Select(model => model.Outline));
        Assert.Equal([null, actors[1].Source], pose.Models.Select(model => model.Source));
        Assert.Same(pose.Models[0].Pose, pose.Models[1].Pose);
        Assert.Equal([new(1, 0, 0), new(12, 0, 0), new(12, 0, 0)], pose.Sprites.Select(sprite => sprite.Position));
        Assert.Equal(new(2, 2), pose.Sprites[1].Size);
        Assert.Equal((new Vector3(10, 2, 0), 6), (pose.Lights[1].Position, pose.Lights[1].Radius));
    }

    [Fact]
    public void Battle_units_blend_the_last_move_and_stand_in_their_places()
    {
        var model = new ModelContent("unit", [new(new([], [], []), new())], default, default, []) { Skeleton = CreateSkeleton("Root") };
        var (idle, walk) = (new AnimationContent(CreateClip("Root", new(4, 0, 0)), 1, 0, []), new AnimationContent(CreateClip("Root", new(0, 4, 0)), 1, 2, []));
        var unit = new BattleUnit("unit", model, new Dictionary<string, AnimationContent>(), 1, 5, false);
        var place = Matrix4x4.CreateTranslation(10, 0, 0);

        // Klip trwa 2 sekundy, więc w połowie kość jest 2 jednostki od początku. Marsz cofa model o 2 na sekundę.
        var pose = new ClipAnimator().GetPose([new(unit, place, walk, 1, 0) { Last = idle, LastTime = 1, Weight = 0.25f }, new(unit, place, walk, 1, 0), new(unit, place, null, 0, 0)], 7);

        Assert.Equal(7, pose.Seconds);
        Assert.Empty(pose.Opacity);
        Assert.All(pose.Models, found => Assert.Equal(place, found.Place));
        AssertNear(new(2 * 0.75f, (2 + 2) * 0.25f, 0), pose.Models[0].Pose.Bones[0].Translation);
        AssertNear(new(0, 4, 0), pose.Models[1].Pose.Bones[0].Translation);
        Assert.Equal((0, 1), (pose.Models[2].Pose.Bones.Length, pose.Models[2].Pose.Opacity.Length));

        static void AssertNear(Vector3 expected, Vector3 actual) => Assert.Equal(0, Vector3.Distance(expected, actual), 0.001f);
    }

    [Fact]
    public void Actors_may_start_later_and_travel()
    {
        var actor = new ModelContent("actor", [new(new([], [], []), new())], default, default, []) { Skeleton = CreateSkeleton("Root") };
        var walk = new AnimationContent(CreateClip("Root", new(4, 0, 0)), 1, 0, []);
        // Odcinek trwa 2 sekundy. Na początku sceny minęła już jedna.
        var route = new SceneRoute([new(100, 0, 0), new(200, 0, 0)], new(0, 3, 0), 2, 1);
        SceneActor[] actors = [new(actor, walk) { Delay = 0.5f }, new(actor, walk) { Route = route }];
        var scene = new ModelContent("scene", [], default, default, []) { Scene = new(actors, [], new(default, 10, 0, 0, 40), null) };
        var animation = new AnimationContent(new("", 0, 0, [], [], []), 1, 0, []);

        var pose = new ClipAnimator().GetPose(scene, animation, 1.5f, 1.5f);

        Assert.Equal([2, 3], pose.Models.Select(model => MathF.Round(model.Pose.Bones[0].Translation.X, 3)));
        Assert.Equal([default, new(200, 1.5f, 0)], pose.Models.Select(model => model.Place.Translation));
        Assert.Equal([new(100, 3, 0), new(200, 0, 0), new(100, 0, 0)], new[] { 0f, 1, 3 }.Select(route.Find));
    }

    [Fact]
    public void Camera_leans_with_its_bone()
    {
        var camera = new SceneCamera(default, 10, 0, 0, 40);
        // Obrót o 30 stopni wokół osi patrzenia Y opuszcza prawą stronę.
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 6);
        var clip = new ClipContent("", 2, 0.1f, [new("camera", Empty, new(1, [0, 2], [turn.X, turn.Y, turn.Z, turn.W, turn.X, turn.Y, turn.Z, turn.W]), Empty)], [], []);
        var flight = new CameraFlight(CreateSkeleton("camera"), clip, 0, 1, camera);

        var view = SceneAnimator.GetCamera(flight, 0.5f);

        Assert.True(Vector3.Transform(Vector3.UnitX, turn).Z < 0);
        Assert.Equal((0, 0, 30), (MathF.Round(view.Yaw, 2), MathF.Round(view.Pitch, 2), MathF.Round(view.Roll, 2)));
    }

    private sealed class FixedAnimator(ModelPose pose) : IAnimator
    {
        public int Calls { get; private set; }

        public ModelPose GetPose(ModelContent model, AnimationContent animation, float time, float passed)
        {
            Calls++;
            return pose;
        }

        public ModelPose GetPose(IReadOnlyList<BattleActor> actors, float seconds) => throw new NotSupportedException();

        public BoneTransform GetTransform(ClipContent clip, BoneTrack track, float time) => throw new NotSupportedException();
    }

    private static SkeletonContent CreateSkeleton(string bone) => new("", [new(bone, -1, new(default, Quaternion.Identity, Matrix4x4.Identity), Matrix4x4.Identity)]);

    private static ClipContent CreateClip(string bone, Vector3 end) =>
        new("", 2, 0.1f, [new(bone, new(1, [0, 2], [0, 0, 0, end.X, end.Y, end.Z]), Empty, Empty)], [], []);
}
