using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Animation.Clips;

/// <summary>Ruch kości jednego modelu w jednym klipie. Pamięta policzone położenia, bo cząsteczki pytają o te same chwile wiele razy.</summary>
// H5-Render: docs/pseudocode/granny-sampling.md §1 i §5 (granny2.dll 50008820, 5003ECC0). Klip pasuje do kości modelu po dokładnej
// nazwie. Kości bez ścieżki zostają w pozie spoczynkowej modelu, a ścieżki bez kości nic nie robią.
/// <param name="speed">Prędkość, z jaką klip sam przesuwa model.</param>
internal sealed class BoneMotion(SkeletonContent skeleton, ClipContent clip, float speed)
{
    private readonly Dictionary<string, BoneTrack> _tracks = clip.Tracks.DistinctBy(track => track.Bone).ToDictionary(track => track.Bone);
    private readonly Dictionary<(int Bone, float Time), Matrix4x4> _places = [];

    /// <summary>Dla każdej kości ruch względem pozy z siatki.</summary>
    public Matrix4x4[] GetBones(float time) => [.. skeleton.Bones.Select((bone, i) => bone.InverseBind * GetPlace(i, time))];

    /// <summary>Miejsce kości w modelu. Gdy model nie ma kości o tej nazwie, gra bierze pierwszą.</summary>
    // H5-Render: docs/pseudocode/attachments.md, VA 00895140. Wielkość liter w nazwie ma znaczenie.
    public Matrix4x4 Find(string name, float time)
    {
        for (var i = 0; i < skeleton.Bones.Count; i++)
            if (skeleton.Bones[i].Name == name)
                return GetPlace(i, time);
        return skeleton.Bones.Count == 0 ? Matrix4x4.Identity : GetPlace(0, time);
    }

    private Matrix4x4 GetPlace(int index, float time)
    {
        if (_places.TryGetValue((index, time), out var known))
            return known;
        var bone = skeleton.Bones[index];
        var local = ToMatrix(_tracks.TryGetValue(bone.Name, out var track) ? Sample(track, time, ClipAnimator.FindFrame(clip, time)) : bone.Rest);
        // Klip chodu sam przesuwa model w stronę -Y. Gra cofa go o tyle samo, bo po mapie przesuwa cały obiekt, więc w podglądzie idzie w miejscu.
        // H5-Render: docs/pseudocode/animation.md, VA 00892080. W grze dzieje się tak tylko na trasie, a tu przy każdym klipie z tą prędkością.
        var place = local * (bone.Parent < 0 ? Matrix4x4.CreateTranslation(0, time * speed, 0) : GetPlace(bone.Parent, time));
        _places.Add((index, time), place);
        return place;
    }

    // Pusta krzywa daje wartość neutralną, a nie pozę spoczynkową kości.
    // H5-Render: docs/pseudocode/granny-sampling.md §3 i §4 (granny2.dll 5003CE40, 50028B90). Jeden klip ma pełną wagę, więc nic nie jest mieszane.
    internal static BoneTransform Sample(BoneTrack track, float time, int frame)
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
}
