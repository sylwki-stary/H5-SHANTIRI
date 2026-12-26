using System.Numerics;
using Shantiri.Animation.Effects;
using Shantiri.Core;

namespace Shantiri.Animation.Clips;

/// <summary>Zamienia klip i czas na położenia kości i krycie części.</summary>
public sealed class ClipAnimator : IAnimator
{
    public ModelPose GetPose(ModelContent model, AnimationContent animation, float time, float passed = 0) => GetPose(model, animation, time, passed, null);

    public ModelPose GetPose(IReadOnlyList<BattleActor> actors, float seconds) => SceneAnimator.Merge(new([], []) { Seconds = seconds },
        [.. actors.Select(actor => new PosedModel(actor.Unit.Model, actor.Place, actor.Move is { } move ? GetPose(actor.Unit.Model, move, actor.Time, actor.Passed, FindBlend(actor))
            : new([], [.. actor.Unit.Model.Parts.Select(_ => 1f)])))], []);

    // Efekt poprzedniego ruchu znika od razu, a mieszają się tylko kości. H5-Render: docs/pseudocode/animation.md „Wymiana animacji na scenie”, VA 00B1A260
    private static MotionBlend? FindBlend(BattleActor actor) => actor is { Last: { } last, Weight: < 1, Unit.Model.Skeleton: { } skeleton }
        ? new(new(skeleton, last.Clip, last.MovementSpeed), Math.Clamp(actor.LastTime, 0, last.Clip.Duration), actor.Weight) : null;

    private ModelPose GetPose(ModelContent model, AnimationContent animation, float time, float passed, MotionBlend? blend)
    {
        var clip = animation.Clip;
        time = Math.Clamp(time, 0, clip.Duration);
        var motion = model.Skeleton is { } skeleton ? new BoneMotion(skeleton, clip, animation.MovementSpeed) { Blend = blend } : null;
        var effect = new EffectAnimator(animation, time, passed, (bone, moment) => motion?.Find(bone, moment) ?? Matrix4x4.Identity);
        var pose = GetPose(model, clip, motion, time) with
        {
            Sprites = [.. (animation.Effect?.Emitters ?? []).SelectMany(effect.GetSprites)],
            Lights = [.. (animation.Effect?.Lights ?? []).Select(effect.GetLight).OfType<PointLight>()],
            Trails = animation.Trail is { } trail && motion is not null
                ? [.. TrailAnimator.GetTrails(trail, model.Skeleton!, effect.ToSeconds(time), (bone, seconds) => motion.Find(bone, effect.ToClip(seconds)).Translation)] : [],
            Models = [.. (animation.Effect?.Models ?? []).Select(effect.GetModel)],
            Camera = animation.Flight is { } flight ? SceneAnimator.GetCamera(flight, effect.Seconds) : null,
            Seconds = effect.Seconds,
        };
        return model.Scene is { } scene ? SceneAnimator.AddActors(pose, scene, effect.Seconds, this) : pose;
    }

    public BoneTransform GetTransform(ClipContent clip, BoneTrack track, float time) =>
        BoneMotion.Sample(track, Math.Clamp(time, 0, clip.Duration), FindFrame(clip, time));

    /// <summary>Poza samego modelu, bez efektu.</summary>
    internal static ModelPose GetPose(ModelContent model, ClipContent clip, BoneMotion? motion, float time)
    {
        var frame = FindFrame(clip, time);
        return new(motion?.GetBones(time) ?? [], [.. model.Parts.Select(part => GetOpacity(part.MeshName, clip, time, frame))]);
    }

    // H5-Render: docs/pseudocode/attachments.md §7, VA 00B74C20, i docs/pseudocode/animation.md, VA 00891EA0 (średnia ścieżek o tej samej nazwie)
    private static float GetOpacity(string meshName, ClipContent clip, float time, int frame)
    {
        var (sum, count) = (0f, 0);
        Span<float> value = stackalloc float[1];
        foreach (var track in clip.Numbers)
            if (track.Name == meshName + ".Transparency" && CurveSampler.TryRead(track.Curve, time, frame, value))
                (sum, count) = (sum + value[0], count + 1);
        return count == 0 ? 1 : 1 - Math.Clamp(sum / count, 0, 1);
    }

    internal static int FindFrame(ClipContent clip, float time) => clip.TimeStep > 0 ? (int)(time / clip.TimeStep) : 0;
}
