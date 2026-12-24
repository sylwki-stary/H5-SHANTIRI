using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Animation.Clips;

/// <summary>Rusza modelami sceny i kamerą, która przez nią przejeżdża.</summary>
internal static class SceneAnimator
{
    /// <summary>Dokłada do pozy efektów modele sceny, razem z ich własnymi efektami, i nieruchome światła.</summary>
    /// <param name="seconds">Sekundy od początku odtwarzania.</param>
    public static ModelPose AddActors(ModelPose pose, SceneContent scene, float seconds, IAnimator animator)
    {
        PosedModel[] actors = [.. scene.Actors.Select(actor => new PosedModel(actor.Model, Matrix4x4.Identity, GetPose(actor, seconds, animator)))];
        return pose with
        {
            Models = [.. actors, .. actors.SelectMany(actor => actor.Pose.Models), .. pose.Models],
            Sprites = [.. actors.SelectMany(actor => actor.Pose.Sprites), .. pose.Sprites],
            Lights = [.. scene.Lights, .. actors.SelectMany(actor => actor.Pose.Lights), .. pose.Lights],
            Trails = [.. actors.SelectMany(actor => actor.Pose.Trails), .. pose.Trails],
        };
    }

    // Każdy model powtarza swój klip we własnym rytmie, a nie razem ze sceną.
    private static ModelPose GetPose(SceneActor actor, float seconds, IAnimator animator)
    {
        if (actor.Animation is not { Clip.Duration: > 0 and var duration } animation)
            return new([], [.. actor.Model.Parts.Select(_ => 1f)]);
        var time = Math.Max(0, seconds * animation.SpeedFactor);
        return animator.GetPose(actor.Model, animation, time % duration, time - time % duration);
    }

    /// <summary>Miejsce kamery w przejeździe.</summary>
    // H5-Render: docs/engine/16-camera.md §7, VA 007D2460: kąt widzenia zostaje z kamery sceny.
    // Kamera patrzy wzdłuż osi +Y kości, a Z jest nad nią: docs/pseudocode/camera.md §5. Przechyłu na bok podgląd nie pokazuje.
    public static SceneCamera GetCamera(CameraFlight flight, float seconds)
    {
        var length = flight.Clip.Duration - flight.Start;
        var time = flight.Start + (length > 0 ? Math.Max(0, seconds * flight.Speed) % length : 0);
        var bone = new BoneMotion(flight.Skeleton, flight.Clip, speed: 0).Find("camera", time);
        var forward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, bone));
        var (yaw, pitch) = (MathF.Atan2(-forward.X, forward.Y), MathF.Asin(Math.Clamp(forward.Z, -1, 1)));
        return flight.View with
        {
            Target = bone.Translation + forward * flight.View.Distance,
            Yaw = yaw * 180 / MathF.PI,
            Pitch = pitch * 180 / MathF.PI,
        };
    }
}
