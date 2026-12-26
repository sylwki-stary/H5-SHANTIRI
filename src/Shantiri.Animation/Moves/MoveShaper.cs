using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Core;

namespace Shantiri.Animation.Moves;

/// <summary>Robi z klipu z gry nowy według przepisu. Wynik jest zwykłym klipem, zapisanym klatka po klatce, bo gra sama niczego takiego nie liczy.</summary>
public sealed class MoveShaper : IMoveShaper
{
    private const float LongestStep = 1 / 30f;
    private const int MeanSamples = 24;
    private const float Window = 0.35f; // Sekundy w każdą stronę.
    private const int WindowSamples = 9;
    private const float MostForward = 1.3f;

    public MoveAbilities Check(ModelContent model)
    {
        if (model.Skeleton is not { Bones.Count: > 0 })
            return new(false, false, false, false);
        var rig = new MoveRig(model);
        return new(rig.HasSides, rig.Feet.Count > 0, rig.Weapons.Count > 0 && rig.Hands.Count > 0, rig.HasParts);
    }

    public IReadOnlyList<PoseBone> FindPoseBones(ModelContent model)
    {
        if (model.Skeleton is not { Bones.Count: > 0 } skeleton)
            return [];
        var rig = new MoveRig(model);
        var isUseful = ModelBones.Find(skeleton, model.Parts.Select(part => part.Mesh)).Select(bone => !bone.IsFree).ToArray();
        // Kość główna to zwykle tylko miejsce jednostki na polu bitwy, więc liczy się dopiero wtedy, gdy sama rusza siatką.
        for (var bone = isUseful.Length - 1; bone >= 0; bone--)
            if (isUseful[bone] && skeleton.Bones[bone].Parent is >= 0 and var parent && skeleton.Bones[parent].Parent >= 0)
                isUseful[parent] = true;
        return [.. Enumerable.Range(0, isUseful.Length).Where(bone => isUseful[bone]).Select(bone => new PoseBone(bone, rig.CanMove(bone)))];
    }

    public MixedMove Compose(ModelContent model, ModelAnimation animation, AnimationContent original, MoveMix mix, Func<string, (string Name, AnimationContent Content)> find) =>
        mix.IsEmpty || model.Skeleton is not { Bones.Count: > 0 } ? MoveMixer.Describe(animation.Key, original)
        : mix.Base is { } key ? Rebase(animation, original, find(key).Content, mix, new(new(model), find)) : new MoveMixer(new(model), find).Mix(animation, original, mix);

    public AnimationContent Transfer(ModelContent model, AnimationContent stance, ModelContent donor, AnimationContent donorStance, string name, AnimationContent content)
    {
        var (own, other) = (new MoveRig(model), new MoveRig(donor));
        return new MoveTransfer(own, new ClipPoses(own, stance.Clip, stance.MovementSpeed).Place(0), other, new ClipPoses(other, donorStance.Clip, donorStance.MovementSpeed).Place(0)).Transfer(name, content);
    }

    public AnimationContent Stand(ModelContent model, AnimationContent stance, MoveMix mix)
    {
        var rig = new MoveRig(model);
        var length = mix.Length;
        var poses = new ClipPoses(rig, stance.Clip, stance.MovementSpeed);
        var steps = mix.Breathes ? Math.Max(2, (int)MathF.Ceiling(length / LongestStep) + 1) : 2;
        float[] times = [.. Enumerable.Range(0, steps).Select(step => length * step / (steps - 1))], sources = [.. times.Select(FindSource)];
        BoneTransform[][] frames = [.. sources.Select(poses.Place)];
        return new(new("stand", length, LongestStep, [.. rig.Skeleton.Bones.Index().Select(bone => ClipWriter.CreateTrack(bone.Item.Name, times, [.. frames.Select(frame => frame[bone.Index])]))],
            [.. stance.Clip.Numbers.Select(track => track with { Curve = ClipWriter.CreateNumbers(track.Curve, stance.Clip, times, sources) })], mix.HasHit ? [new(length / 2, MoveTiming.Hit)] : []), 1, 0, []);

        // Ruch ma się skończyć tak, jak zaczął, bo potem gra wraca do postawy bez płynnego przejścia. Dlatego mieści się w nim cały oddech albo kilka,
        // trochę szybszych lub wolniejszych, a w krótkim ruchu tylko jego początek, tam i z powrotem.
        float FindSource(float time)
        {
            if (!mix.Breathes || length <= 0)
                return 0;
            const float fastest = 1.5f;
            var (pace, whole) = (stance.SpeedFactor > 0 ? stance.SpeedFactor : 1, stance.Clip.Duration);
            var breaths = length * pace / whole;
            return breaths * fastest < 1 ? Math.Min(time, length - time) * pace
                : time >= length ? 0 : time / length * Math.Max(1, MathF.Round(breaths)) % 1 * whole;
        }
    }

    private static MixedMove Rebase(ModelAnimation animation, AnimationContent original, AnimationContent other, MoveMix mix, MoveMixer mixer)
    {
        var source = MoveMixer.Replace(original, other);
        var mixed = mix with { Base = null } is { IsEmpty: false } rest ? mixer.Mix(animation, source, rest) : MoveMixer.Describe(animation.Key, source);
        // Dźwięk i efekt zostają własne, więc ich trafienie jest tam, gdzie w klipie z gry.
        float? hit = original.Clip.Markers.FirstOrDefault(marker => marker.Text == MoveTiming.Hit) is { Text: not null } marker ? marker.Time : null;
        var first = mixed.Segments[0] with { SourceStart = 0, Hit = mixed.Segments[0].Hit is { } known && hit is { } time ? (known.Index, time) : null };
        return mixed with { Base = source, Segments = [first, .. mixed.Segments.Skip(1)] };
    }

    public AnimationContent Shape(ModelContent model, string name, AnimationContent original, MoveEdit edit)
    {
        if (!edit.ChangesPoses || model.Skeleton is not { Bones.Count: > 0 })
            return original;
        var clip = original.Clip;
        var timing = new MoveTiming(clip, edit);
        var steps = Math.Max(2, (int)MathF.Ceiling(timing.Duration / Math.Clamp(clip.TimeStep, 1 / 120f, LongestStep) - 1e-3f) + 1);
        // Poza trafienia i każda ustawiona mają własną klatkę, żeby szybkie uderzenie nie traciło swojego szczytu między dwiema innymi.
        float[] times = [.. Enumerable.Range(0, steps).Select(frame => timing.Duration * frame / (steps - 1))];
        times = [.. times, .. timing.Markers.Select(marker => marker.Marker.Time).Concat(edit.Poses.Where(pose => pose.Time >= 0 && pose.Time <= clip.Duration).Select(pose => timing.ToNew(pose.Time))).Where(time => time < timing.Duration && times.All(other => Math.Abs(other - time) > 1e-3f)).Distinct()];
        Array.Sort(times);
        var count = times.Length;
        float[] sources = [.. times.Select(timing.ToSource)];

        var shaper = new Frames(new(model), clip, original.MovementSpeed, PoseTrack.IsLooped(name), edit);
        var speed = original.MovementSpeed * clip.Duration / timing.Duration;
        var poses = new BoneTransform[count][];
        Parallel.For(0, count, frame => poses[frame] = shaper.Create(sources[frame], times[frame] * speed));

        var bones = model.Skeleton.Bones;
        var known = bones.Select(bone => bone.Name).ToHashSet();
        return original with
        {
            MovementSpeed = speed,
            Clip = clip with
            {
                Duration = timing.Duration,
                TimeStep = timing.Duration / (steps - 1),
                Tracks =
                [
                    .. bones.Index().Select(bone => ClipWriter.CreateTrack(bone.Item.Name, times, [.. poses.Select(pose => pose[bone.Index])])),
                    // Z tego samego klipu może korzystać model z innymi kośćmi. Dla nich zmienia się tylko czas.
                    .. clip.Tracks.Where(track => !known.Contains(track.Bone)).Select(track => ClipWriter.CreateTrack(track.Bone, times, [.. sources.Select(time => BoneMotion.Sample(track, time, ClipAnimator.FindFrame(clip, time)))])),
                ],
                Numbers = [.. clip.Numbers.Select(track => track with { Curve = ClipWriter.CreateNumbers(track.Curve, clip, times, sources) })],
                Markers = [.. timing.Markers.Select(marker => marker.Marker)],
            },
        };
    }

    /// <summary>Pozy zmienionego ruchu. Po utworzeniu niczego nie zmienia, więc klatki mogą powstawać równolegle.</summary>
    private sealed class Frames
    {
        private readonly MoveRig _rig;
        private readonly ClipPoses _poses;
        private readonly float _duration;
        private readonly MoveEdit _edit;
        private readonly BoneTransform[]? _center; // Null, gdy środek ruchu zmienia się w czasie.
        private readonly WeaponGrips? _grips;
        private readonly PoseTrack? _track;
        private readonly WeaponGrips? _held; // Kto trzyma broń w ruchu przed odbiciem.

        public Frames(MoveRig rig, ClipContent clip, float speed, bool isLooped, MoveEdit edit)
        {
            (_rig, _poses, _duration, _edit) = (rig, new(rig, clip, speed), clip.Duration, edit);
            if (edit.IsMirrored)
                _held = new(rig, clip.Duration, _poses.Place);
            if (edit.Power == 1 && edit.Poses.Count == 0)
                return;
            _grips = new(rig, clip.Duration, Read);
            if (edit.Poses.Count > 0)
                _track = new(edit.Poses, clip.Duration, isLooped);
            if (edit.Power == 1)
                return;
            var samples = Enumerable.Range(0, MeanSamples).Select(i => Read(clip.Duration * i / MeanSamples)).ToArray();
            var (first, last) = (Read(0), Read(clip.Duration));
            // Postawa i marsz wychylają się w obie strony od średniej pozy. Cios zaczyna i kończy się w postawie, więc rośnie od niej i nie skacze przy cięciu.
            // Śmierć kończy się inaczej, niż zaczyna, dlatego jej środek idzie razem z ruchem.
            _center = isLooped ? FindMean(samples) : MoveMixer.IsSame(first, last) ? first : null;
        }

        /// <param name="time">Chwila klipu z gry.</param>
        /// <param name="travel">Jak daleko klip ma już przesunąć model.</param>
        public BoneTransform[] Create(float time, float travel)
        {
            var pose = Read(time);
            if (_edit.Power != 1)
                pose = Strengthen(pose, time, _center ?? FindMean([.. Enumerable.Range(0, WindowSamples).Select(i => Read(Math.Clamp(time + Window * (2f * i / (WindowSamples - 1) - 1), 0, _duration)))]));
            if (_track is not null)
                pose = Arrange(pose, time);
            return _poses.Travel(pose, -travel);
        }

        /// <summary>Poza z gry, w miejscu, a na życzenie odbita w lustrze.</summary>
        private BoneTransform[] Read(float time)
        {
            var pose = _poses.Place(time);
            if (!_edit.IsMirrored)
                return pose;
            var (result, before) = (_rig.Mirror(pose), _rig.ToWorld(pose));
            var world = _rig.ToWorld(result);
            foreach (var grip in _held!.All.Where(grip => grip.Weapon.IsFree))
            {
                var (position, rotation) = WeaponGrips.Blend(_held.FindHolders(grip, time), holder => _rig.FindMirrored(before, world, grip.Weapon.Bone, holder));
                _rig.SetWorld(result, world, grip.Weapon.Bone, position, rotation);
            }
            return result;
        }

        private static BoneTransform[] FindMean(BoneTransform[][] poses)
        {
            var result = poses[0].ToArray();
            for (var bone = 0; bone < result.Length; bone++)
            {
                var (position, rotation) = (Vector3.Zero, new Vector4());
                foreach (var pose in poses)
                {
                    position += pose[bone].Position / poses.Length;
                    var turn = pose[bone].Rotation.AsVector4();
                    rotation += Vector4.Dot(rotation, turn) < 0 ? -turn : turn;
                }
                result[bone] = result[bone] with { Position = position, Rotation = Quaternion.Normalize(rotation.AsQuaternion()) };
            }
            return result;
        }

        private BoneTransform[] Strengthen(BoneTransform[] pose, float time, BoneTransform[] center)
        {
            var before = _rig.ToWorld(pose);
            BoneTransform[] result = [.. pose];
            var power = _edit.Power;
            for (var bone = 0; bone < pose.Length; bone++)
            {
                if (_rig.IsWeapon[bone] || _rig.Skeleton.Bones[bone].Parent < 0)
                    continue;
                result[bone] = pose[bone] with { Rotation = Quaternion.Normalize(center[bone].Rotation * Multiply(Quaternion.Conjugate(center[bone].Rotation) * pose[bone].Rotation, power)) };
                if (_rig.IsCarrier(bone))
                {
                    var way = pose[bone].Position - center[bone].Position;
                    result[bone] = result[bone] with { Position = center[bone].Position + way * power };
                }
            }
            var world = _rig.ToWorld(result);
            // Mocniejszy wypad do przodu nie może wyrwać stóp z ziemi.
            if (power > MostForward)
                for (var bone = 0; bone < pose.Length; bone++)
                    if (!_rig.IsWeapon[bone] && _rig.IsCarrier(bone) && _rig.Skeleton.Bones[bone].Parent >= 0)
                    {
                        var extra = (world[bone].Position.Y - before[bone].Position.Y) * (power - MostForward) / (power - 1);
                        _rig.SetWorld(result, world, bone, world[bone].Position - Vector3.UnitY * extra, world[bone].Rotation);
                    }
            if (_edit.HoldsFeet)
            {
                foreach (var foot in _rig.Feet)
                    _rig.Approach(result, world, foot, before);
                foreach (var foot in _rig.Feet)
                    _rig.Reach(result, world, foot, before[foot.End].Position, before[foot.End].Rotation);
            }
            foreach (var grip in _grips!.All)
                _grips.Hold(result, world, before, grip, time, _edit.HoldsWeapon);
            return result;
        }

        /// <summary>Dokłada ustawione pozy. Obrócone ciało zostawia stopy na ziemi, a broń idzie za dłonią, którą obrócono.</summary>
        private BoneTransform[] Arrange(BoneTransform[] pose, float time)
        {
            BoneOffset[] offsets = [.. _rig.Skeleton.Bones.Select(bone => _track!.Find(bone.Name, time))];
            if (offsets.All(offset => offset.Share == 0))
                return pose;
            var before = _rig.ToWorld(pose);
            BoneTransform[] result = [.. pose];
            var weapons = _grips!.All.Select(grip => grip.Weapon.Bone).ToHashSet();
            var held = _edit.HoldsFeet ? _rig.Feet.Select(foot => foot.End).ToHashSet() : [];
            for (var bone = 0; bone < pose.Length; bone++)
                if (offsets[bone].Share > 0 && !weapons.Contains(bone) && !held.Contains(bone))
                    result[bone] = pose[bone] with { Rotation = Quaternion.Normalize(pose[bone].Rotation * offsets[bone].Turn) };
            var world = _rig.ToWorld(result);
            for (var bone = 0; bone < pose.Length; bone++)
                if (offsets[bone].Move != default && !weapons.Contains(bone) && _rig.IsCarrier(bone))
                    _rig.SetWorld(result, world, bone, world[bone].Position + offsets[bone].Move, world[bone].Rotation);

            foreach (var hand in _rig.Hands.Where(hand => offsets[hand.End].Move != default))
                _rig.Reach(result, world, hand, world[hand.End].Position + offsets[hand.End].Move, world[hand.End].Rotation);
            if (_edit.HoldsFeet)
            {
                // Noga ustawiona ręcznie stoi tak, jak ją ustawiono.
                BonePlace[] wanted = [.. before];
                foreach (var foot in _rig.Feet)
                {
                    var free = _rig.FindOwn(foot, _rig.Feet).Where(bone => bone != foot.End).Max(bone => offsets[bone].Share);
                    var turn = Quaternion.Slerp(before[foot.End].Rotation, world[foot.End].Rotation, free);
                    wanted[foot.End] = new(Matrix4x4.CreateTranslation(Vector3.Lerp(before[foot.End].Position, world[foot.End].Position, free) + offsets[foot.End].Move), Quaternion.Normalize(turn * offsets[foot.End].Turn));
                }
                foreach (var foot in _rig.Feet)
                    _rig.Approach(result, world, foot, wanted);
                foreach (var foot in _rig.Feet)
                    _rig.Reach(result, world, foot, wanted[foot.End].Position, wanted[foot.End].Rotation);
            }
            else
                foreach (var foot in _rig.Feet.Where(foot => offsets[foot.End].Move != default))
                    _rig.Reach(result, world, foot, world[foot.End].Position + offsets[foot.End].Move, world[foot.End].Rotation);
            foreach (var grip in _grips.All)
                _grips.Hold(result, world, before, grip, time, _edit.HoldsWeapon, offsets);
            return result;
        }

        private static Quaternion Multiply(Quaternion turn, float power)
        {
            if (turn.W < 0)
                turn = -turn;
            var axis = new Vector3(turn.X, turn.Y, turn.Z);
            return axis.Length() < 1e-6f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), 2 * MathF.Atan2(axis.Length(), turn.W) * power);
        }
    }
}
