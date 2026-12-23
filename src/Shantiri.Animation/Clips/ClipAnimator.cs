using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Animation.Clips;

/// <summary>Zamienia klip i czas na położenia kości i krycie części.</summary>
public sealed class ClipAnimator : IAnimator
{
    public ModelPose GetPose(ModelContent model, AnimationContent animation, float time)
    {
        var clip = animation.Clip;
        time = Math.Clamp(time, 0, clip.Duration);
        var frame = clip.TimeStep > 0 ? (int)(time / clip.TimeStep) : 0;
        // Klip chodu sam przesuwa model w stronę -Y. Gra cofa go o tyle samo, bo po mapie przesuwa cały obiekt, więc w podglądzie idzie w miejscu.
        // H5-Render: docs/pseudocode/animation.md, VA 00892080. W grze dzieje się tak tylko na trasie, a tu przy każdym klipie z tą prędkością.
        var root = Matrix4x4.CreateTranslation(0, time * animation.MovementSpeed, 0);
        return new(model.Skeleton is { } skeleton ? GetBones(skeleton, clip, root, time, frame) : [],
            [.. model.Parts.Select(part => GetOpacity(part.MeshName, clip, time, frame))]);
    }

    // H5-Render: docs/pseudocode/granny-sampling.md §1 i §5 (granny2.dll 50008820, 5003ECC0). Klip pasuje do kości modelu po dokładnej
    // nazwie. Kości bez ścieżki zostają w pozie spoczynkowej modelu, a ścieżki bez kości nic nie robią.
    private static Matrix4x4[] GetBones(SkeletonContent skeleton, ClipContent clip, Matrix4x4 root, float time, int frame)
    {
        var tracks = clip.Tracks.DistinctBy(track => track.Bone).ToDictionary(track => track.Bone);
        var bones = skeleton.Bones;
        var (world, result) = (new Matrix4x4[bones.Count], new Matrix4x4[bones.Count]);
        for (var i = 0; i < world.Length; i++)
        {
            var bone = bones[i];
            var local = ToMatrix(tracks.TryGetValue(bone.Name, out var track) ? Sample(track, time, frame) : bone.Rest);
            world[i] = local * (bone.Parent < 0 ? root : world[bone.Parent]);
            result[i] = bone.InverseBind * world[i];
        }
        return result;
    }

    // Pusta krzywa daje wartość neutralną, a nie pozę spoczynkową kości.
    // H5-Render: docs/pseudocode/granny-sampling.md §3 i §4 (granny2.dll 5003CE40, 50028B90). Jeden klip ma pełną wagę, więc nic nie jest mieszane.
    private static BoneTransform Sample(BoneTrack track, float time, int frame)
    {
        Span<float> position = [0, 0, 0], rotation = [0, 0, 0, 1], scale = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        CurveSampler.TryRead(track.Position, time, frame, position);
        CurveSampler.TryRead(track.Rotation, time, frame, rotation);
        CurveSampler.TryRead(track.Scale, time, frame, scale);
        return new(new(position), Quaternion.Normalize(new(rotation[0], rotation[1], rotation[2], rotation[3])), BoneTransform.CreateScale(scale));
    }

    private static Matrix4x4 ToMatrix(BoneTransform transform)
    {
        var matrix = transform.Scale * Matrix4x4.CreateFromQuaternion(transform.Rotation);
        matrix.Translation = transform.Position;
        return matrix;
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
}
