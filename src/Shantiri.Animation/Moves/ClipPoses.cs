using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Core;

namespace Shantiri.Animation.Moves;

/// <summary>Czyta z klipu całe pozy, w miejscu, bez przesuwania się modelu w marszu.</summary>
internal sealed class ClipPoses
{
    private readonly MoveRig _rig;
    private readonly ClipContent _clip;
    private readonly float _speed;
    private readonly BoneTrack?[] _tracks;
    private readonly bool[] _travels;

    /// <param name="speed">Prędkość marszu zapisana przy animacji.</param>
    public ClipPoses(MoveRig rig, ClipContent clip, float speed)
    {
        (_rig, _clip, _speed) = (rig, clip, speed);
        var tracks = clip.Tracks.DistinctBy(track => track.Bone).ToDictionary(track => track.Bone);
        _tracks = [.. rig.Skeleton.Bones.Select(bone => tracks.GetValueOrDefault(bone.Name))];
        _travels = speed == 0 ? new bool[_tracks.Length] : FindTravelling();
    }

    public BoneTransform[] Place(float time) => Travel(Sample(time), time * _speed);

    private BoneTransform[] Sample(float time) => [.. _rig.Skeleton.Bones.Select((bone, i) => _tracks[i] is { } track ? BoneMotion.Sample(track, time, ClipAnimator.FindFrame(_clip, time)) : bone.Rest)];

    // Klip chodu przesuwa model w stronę -Y, a gra to odejmuje. H5-Render: docs/pseudocode/animation.md, VA 00892080
    public BoneTransform[] Travel(BoneTransform[] pose, float distance)
    {
        if (distance == 0 || !_travels.Any(moves => moves))
            return pose;
        var world = _rig.ToWorld(pose);
        for (var bone = 0; bone < pose.Length; bone++)
            if (_travels[bone])
                _rig.SetWorld(pose, world, bone, world[bone].Position + Vector3.UnitY * distance, world[bone].Rotation);
        return pose;
    }

    /// <summary>Kości, które niosą chód: główna albo każda bezpośrednio pod nią, na przykład biodra i widły Chłopa.</summary>
    private bool[] FindTravelling()
    {
        var (from, to) = (_rig.ToWorld(Sample(0)), _rig.ToWorld(Sample(_clip.Duration)));
        var way = -_speed * _clip.Duration;
        bool Moves(int bone) => (to[bone].Position.Y - from[bone].Position.Y) / way > 0.5f;
        var bones = _rig.Skeleton.Bones;
        return [.. bones.Select((bone, i) => bone.Parent < 0 ? Moves(i) : bones[bone.Parent].Parent < 0 && !Moves(bone.Parent) && Moves(i))];
    }
}
