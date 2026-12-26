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
    private const float SamePose = 0.94f; // cos połowy kąta, około 40°
    private const float MostForward = 1.3f;
    private const int GripSamples = 41;

    public MoveAbilities Check(ModelContent model)
    {
        if (model.Skeleton is not { Bones.Count: > 0 })
            return new(false, false, false);
        var rig = new MoveRig(model);
        return new(rig.HasSides, rig.Feet.Count > 0, rig.Weapons.Count > 0 && rig.Hands.Count > 0);
    }

    public AnimationContent Shape(ModelContent model, string name, AnimationContent original, MoveEdit edit)
    {
        if (edit.IsOriginal || model.Skeleton is not { Bones.Count: > 0 })
            return original;
        var clip = original.Clip;
        var timing = new MoveTiming(clip, edit);
        var steps = Math.Max(2, (int)MathF.Ceiling(timing.Duration / Math.Clamp(clip.TimeStep, 1 / 120f, LongestStep) - 1e-3f) + 1);
        // Poza trafienia ma własną klatkę, żeby szybkie uderzenie nie traciło swojego szczytu między dwiema innymi.
        float[] times = [.. Enumerable.Range(0, steps).Select(frame => timing.Duration * frame / (steps - 1))];
        times = [.. times, .. timing.Markers.Select(marker => marker.Marker.Time).Where(time => time < timing.Duration && times.All(other => Math.Abs(other - time) > 1e-3f)).Distinct()];
        Array.Sort(times);
        var count = times.Length;
        float[] sources = [.. times.Select(timing.ToSource)];

        var shaper = new Frames(new(model), clip, original.MovementSpeed, IsLooped(name), edit);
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
                    .. bones.Index().Select(bone => CreateTrack(bone.Item.Name, times, [.. poses.Select(pose => pose[bone.Index])])),
                    // Z tego samego klipu może korzystać model z innymi kośćmi. Dla nich zmienia się tylko czas.
                    .. clip.Tracks.Where(track => !known.Contains(track.Bone)).Select(track => CreateTrack(track.Bone, times, [.. sources.Select(time => BoneMotion.Sample(track, time, ClipAnimator.FindFrame(clip, time)))])),
                ],
                Numbers = [.. clip.Numbers.Select(track => track with { Curve = CreateNumbers(track.Curve, clip, times, sources) })],
                Markers = [.. timing.Markers.Select(marker => marker.Marker)],
            },
        };
    }

    /// <summary>Animacje, które gra powtarza, dopóki jednostka czeka albo idzie.</summary>
    // H5-Render: docs/pseudocode/animation.md (kolejka klipów)
    private static bool IsLooped(string names) => names.Split(", ").Any(name => name.StartsWith("idle", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("move", StringComparison.OrdinalIgnoreCase) && !name.Contains("start", StringComparison.OrdinalIgnoreCase) && !name.Contains("end", StringComparison.OrdinalIgnoreCase));

    private static BoneTrack CreateTrack(string bone, float[] times, BoneTransform[] places)
    {
        var previous = places[0].Rotation;
        return new(bone, CreateCurve(times, [.. places.Select(place => (float[])[place.Position.X, place.Position.Y, place.Position.Z])]),
            CreateCurve(times, [.. places.Select(place =>
            {
                // Gra łączy klatki liczba po liczbie, więc sąsiednie obroty muszą mieć ten sam znak.
                previous = Quaternion.Dot(previous, place.Rotation) < 0 ? -place.Rotation : place.Rotation;
                return (float[])[previous.X, previous.Y, previous.Z, previous.W];
            })]),
            // Pusta krzywa to skala 1.
            places.All(place => place.Scale == Matrix4x4.Identity) ? new(0, [], []) : CreateCurve(times, [.. places.Select(place => place.Scale).Select(scale =>
                (float[])[scale.M11, scale.M21, scale.M31, scale.M12, scale.M22, scale.M32, scale.M13, scale.M23, scale.M33])]));
    }

    private static MotionCurve CreateNumbers(MotionCurve curve, ClipContent clip, float[] times, float[] sources) => curve.Points.Length == 0 ? curve : CreateCurve(times, [.. sources.Select(time =>
    {
        float[] value = [0];
        CurveSampler.TryRead(curve, time, ClipAnimator.FindFrame(clip, time), value);
        return value;
    })], isStepped: curve.Degree == 0);

    // Krzywa pierwszego stopnia łączy klatki prostymi. H5-Render: docs/pseudocode/granny-sampling.md §3 (granny2.dll 5003CFC0)
    private static MotionCurve CreateCurve(float[] times, float[][] values, bool isStepped = false)
    {
        const float same = 1e-6f;
        return values.All(value => value.Zip(values[0]).All(pair => Math.Abs(pair.First - pair.Second) <= same))
            ? new(0, [0], values[0]) : new(isStepped ? 0 : 1, times, [.. values.SelectMany(value => value)]);
    }

    /// <summary>Pozy zmienionego ruchu. Po utworzeniu niczego nie zmienia, więc klatki mogą powstawać równolegle.</summary>
    private sealed class Frames
    {
        private const int Both = -2; // Broń trzymają obie ręce naraz.
        private const int GripBlend = 3; // Tyle sąsiednich chwil łączy się, gdy broń przechodzi z ręki do ręki albo z pochwy do dłoni.

        private readonly MoveRig _rig;
        private readonly ClipContent _clip;
        private readonly float _speed;
        private readonly MoveEdit _edit;
        private readonly BoneTrack?[] _tracks;
        private readonly bool[] _travels;
        private readonly BoneTransform[]? _center; // Null, gdy środek ruchu zmienia się w czasie.
        private readonly Grip[] _grips = [];
        private readonly Grip[] _held = []; // Kto trzyma broń w ruchu przed odbiciem.

        public Frames(MoveRig rig, ClipContent clip, float speed, bool isLooped, MoveEdit edit)
        {
            (_rig, _clip, _speed, _edit) = (rig, clip, speed, edit);
            var tracks = clip.Tracks.DistinctBy(track => track.Bone).ToDictionary(track => track.Bone);
            _tracks = [.. rig.Skeleton.Bones.Select(bone => tracks.GetValueOrDefault(bone.Name))];
            _travels = speed == 0 ? new bool[_tracks.Length] : FindTravelling();
            if (edit.IsMirrored)
                _held = FindGrips(Place);
            if (edit.Power == 1)
                return;
            var samples = Enumerable.Range(0, MeanSamples).Select(i => Read(clip.Duration * i / MeanSamples)).ToArray();
            var (first, last) = (Read(0), Read(clip.Duration));
            // Postawa i marsz wychylają się w obie strony od średniej pozy. Cios zaczyna i kończy się w postawie, więc rośnie od niej i nie skacze przy cięciu.
            // Śmierć kończy się inaczej, niż zaczyna, dlatego jej środek idzie razem z ruchem.
            _center = isLooped ? FindMean(samples) : first.Zip(last).All(pair => Math.Abs(Quaternion.Dot(pair.First.Rotation, pair.Second.Rotation)) > SamePose) ? first : null;
            _grips = FindGrips(Read);

            Grip[] FindGrips(Func<float, BoneTransform[]> read)
            {
                var poses = Enumerable.Range(0, GripSamples).Select(i => rig.ToWorld(read(clip.Duration * i / (GripSamples - 1)))).ToArray();
                return [.. rig.Weapons.Select(weapon => FindGrip(weapon, poses))];
            }
        }

        /// <summary>Kto trzyma broń w kolejnych chwilach klipu.</summary>
        /// <param name="Holders">Kość, za którą idzie wtedy broń, <see cref="Both"/> albo -1, gdy nikt jej nie trzyma.</param>
        /// <param name="Hands">Ręce, które choć raz ją trzymają, i ich najmniejsza odległość od broni.</param>
        private sealed record Grip(HeldWeapon Weapon, int[] Holders, IReadOnlyDictionary<Limb, float> Hands);

        /// <param name="time">Chwila klipu z gry.</param>
        /// <param name="travel">Jak daleko klip ma już przesunąć model.</param>
        public BoneTransform[] Create(float time, float travel)
        {
            var pose = Read(time);
            if (_edit.Power != 1)
                pose = Strengthen(pose, time, _center ?? FindMean([.. Enumerable.Range(0, WindowSamples).Select(i => Read(Math.Clamp(time + Window * (2f * i / (WindowSamples - 1) - 1), 0, _clip.Duration)))]));
            return Travel(pose, -travel);
        }

        /// <summary>Poza z gry, w miejscu, a na życzenie odbita w lustrze.</summary>
        private BoneTransform[] Read(float time)
        {
            var pose = Place(time);
            if (!_edit.IsMirrored)
                return pose;
            var (result, before) = (_rig.Mirror(pose), _rig.ToWorld(pose));
            var world = _rig.ToWorld(result);
            foreach (var grip in _held.Where(grip => grip.Weapon.IsFree))
            {
                var (position, rotation) = Blend(FindHolders(grip, time), holder => _rig.FindMirrored(before, world, grip.Weapon.Bone, holder));
                _rig.SetWorld(result, world, grip.Weapon.Bone, position, rotation);
            }
            return result;
        }

        private BoneTransform[] Place(float time) => Travel(Sample(time), time * _speed);

        private BoneTransform[] Sample(float time) => [.. _rig.Skeleton.Bones.Select((bone, i) => _tracks[i] is { } track ? BoneMotion.Sample(track, time, ClipAnimator.FindFrame(_clip, time)) : bone.Rest)];

        // Klip chodu przesuwa model w stronę -Y, a gra to odejmuje. H5-Render: docs/pseudocode/animation.md, VA 00892080
        private BoneTransform[] Travel(BoneTransform[] pose, float distance)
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
            foreach (var grip in _grips)
                Hold(result, world, before, grip, time);
            return result;
        }

        private static Quaternion Multiply(Quaternion turn, float power)
        {
            if (turn.W < 0)
                turn = -turn;
            var axis = new Vector3(turn.X, turn.Y, turn.Z);
            return axis.Length() < 1e-6f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), 2 * MathF.Atan2(axis.Length(), turn.W) * power);
        }

        /// <summary>
        /// Broń ma w grze własną kość obok ciała, a w dłoni trzyma ją sam klip. Program poznaje więc po ruchu, za czym ona idzie: za dłonią, a schowana
        /// za tułowiem.
        /// </summary>
        private Grip FindGrip(HeldWeapon weapon, BonePlace[][] poses)
        {
            var hands = _rig.Hands.Select(hand => (Hand: hand, Closest: poses.Min(pose => FindDistance(weapon, pose, hand.End)))).Where(hand => hand.Closest < _rig.Size * 0.1f).ToDictionary(hand => hand.Hand, hand => hand.Closest);
            var body = _rig.Body.ToArray();
            var loose = _rig.Size * 0.03f;
            bool IsHeld(Limb hand, int index) => FindDistance(weapon, poses[index], hand.End) < hands[hand] + loose;
            var holders = new int[poses.Length];
            // Schowana broń cały czas trzyma się jednego miejsca na ciele, choćby dłoń przechodziła obok.
            var sheath = hands.Keys.Any(hand => Enumerable.Range(0, poses.Length).All(index => IsHeld(hand, index)))
                ? -1 : body.Append(-1).First(bone => bone < 0 || Enumerable.Range(0, poses.Length).All(index => FindSlip(bone, index) < loose * 5));
            for (var i = 0; i < holders.Length; i++)
            {
                int[] held = [.. hands.Keys.Where(hand => IsHeld(hand, i)).Select(hand => hand.End)];
                holders[i] = sheath >= 0 ? sheath : held.Length > 1 && weapon.TakesTwoHands ? Both : held.Length > 0 ? held.MinBy(bone => FindScore(bone, i))
                    : FindNearHand(i) ?? body.Append(-1).First(bone => bone < 0 || FindSlip(bone, i) < loose);
            }
            // Pojedyncza chwila z innym wynikiem to przypadek.
            for (var i = 1; i < holders.Length - 1; i++)
                if (holders[i - 1] == holders[i + 1])
                    holders[i] = holders[i - 1];
            return new(weapon, holders, hands);

            // W szybkim zamachu broń trochę obraca się w palcach, ale dalej jest przy dłoni.
            int? FindNearHand(int index) => hands.Keys.Where(hand => FindDistance(weapon, poses[index], hand.End) < hands[hand] + loose * 4).Select(hand => (int?)hand.End).MinBy(bone => FindScore(bone!.Value, index));

            // W bezruchu nic się nie przesuwa, więc wygrywa kość najbliższa broni.
            float FindScore(int bone, int index) => FindSlip(bone, index) + FindDistance(weapon, poses[index], bone) * 0.02f;

            // Jak bardzo broń przesuwa się względem kości między sąsiednimi chwilami.
            float FindSlip(int bone, int index)
            {
                var (first, last) = (Math.Max(0, index - 1), Math.Min(poses.Length - 1, index + 1));
                return Vector3.Distance(See(first, weapon.From), See(last, weapon.From)) + Vector3.Distance(See(first, weapon.To), See(last, weapon.To));

                Vector3 See(int at, Vector3 point) => Vector3.Transform(Vector3.Transform(point, poses[at][weapon.Bone].Matrix) - poses[at][bone].Position, Quaternion.Conjugate(poses[at][bone].Rotation));
            }
        }

        /// <summary>Kto trzyma broń w tej chwili. Przy zmianie dłoni udział przechodzi płynnie z jednej na drugą.</summary>
        private (int Holder, float Share)[] FindHolders(Grip grip, float time)
        {
            var at = _clip.Duration > 0 ? time / _clip.Duration * (GripSamples - 1) : 0;
            var near = Enumerable.Range(0, GripSamples).Select(index => (Holder: grip.Holders[index], Share: Math.Max(0, 1 - Math.Abs(index - at) / GripBlend))).Where(item => item.Share > 0).ToArray();
            var sum = near.Sum(item => item.Share);
            return [.. near.GroupBy(item => item.Holder).Select(group => (group.Key, group.Sum(item => item.Share) / sum))];
        }

        private static (Vector3 Position, Quaternion Rotation) Blend((int Holder, float Share)[] holders, Func<int, (Vector3 Position, Quaternion Rotation)> find)
        {
            var (position, rotation, sum) = (Vector3.Zero, Quaternion.Identity, 0f);
            foreach (var (holder, share) in holders)
            {
                var place = find(holder);
                sum += share;
                position = Vector3.Lerp(position, place.Position, share / sum);
                rotation = Quaternion.Slerp(rotation, place.Rotation, share / sum);
            }
            return (position, rotation);
        }

        private static float FindDistance(HeldWeapon weapon, BonePlace[] world, int bone)
        {
            if (bone < 0)
                return float.PositiveInfinity;
            var (from, to) = (Vector3.Transform(weapon.From, world[weapon.Bone].Matrix), Vector3.Transform(weapon.To, world[weapon.Bone].Matrix));
            var (way, place) = (to - from, world[bone].Position);
            var part = way.LengthSquared() < 1e-9f ? 0 : Math.Clamp(Vector3.Dot(place - from, way) / way.LengthSquared(), 0, 1);
            return Vector3.Distance(place, from + way * part);
        }

        /// <summary>Broń idzie za tym, co ją trzyma, a druga dłoń wraca na swoje miejsce na niej. Puszczona broń zostaje tam, gdzie kładzie ją gra.</summary>
        private void Hold(BoneTransform[] pose, BonePlace[] world, BonePlace[] before, Grip grip, float time)
        {
            var bone = grip.Weapon.Bone;
            var holders = FindHolders(grip, time);
            if (grip.Weapon.IsFree)
            {
                var (position, rotation) = Blend(holders, Follow);
                _rig.SetWorld(pose, world, bone, position, rotation);
            }
            if (!_edit.HoldsWeapon || !grip.Weapon.TakesTwoHands)
                return;
            foreach (var (hand, closest) in grip.Hands)
            {
                // Dłoń, za którą poszła broń, już ją trzyma. Broń schowana przy pasie nie ma ciągnąć dłoni.
                var isHeld = holders.Where(item => item.Holder == Both || item.Holder != hand.End && grip.Hands.Keys.Any(other => other.End == item.Holder)).Sum(item => item.Share);
                var near = Math.Clamp((FindDistance(grip.Weapon, before, hand.End) - closest - _rig.Size * 0.03f) / (_rig.Size * 0.1f), 0, 1);
                var helps = isHeld * (1 - near * near * (3 - 2 * near));
                if (helps <= 0)
                    continue;
                var turn = Quaternion.Normalize(world[bone].Rotation * Quaternion.Conjugate(before[bone].Rotation));
                var place = world[bone].Position + Vector3.Transform(before[hand.End].Position - before[bone].Position, turn);
                _rig.Reach(pose, world, hand, Vector3.Lerp(world[hand.End].Position, place, helps), Quaternion.Slerp(world[hand.End].Rotation, turn * before[hand.End].Rotation, helps));
            }

            // Miejsce broni, która idzie sztywno za tą kością.
            (Vector3 Position, Quaternion Rotation) Follow(int holder)
            {
                // Każda dłoń ciągnęłaby broń w inną stronę, więc broń trzymana oburącz idzie za tułowiem, a obie dłonie wracają na nią.
                if (holder == Both)
                    holder = _rig.FindShoulders();
                if (holder < 0)
                    return (before[bone].Position, before[bone].Rotation);
                var turn = Quaternion.Normalize(world[holder].Rotation * Quaternion.Conjugate(before[holder].Rotation));
                return (world[holder].Position + Vector3.Transform(before[bone].Position - before[holder].Position, turn), Quaternion.Normalize(turn * before[bone].Rotation));
            }
        }
    }
}
