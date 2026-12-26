using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Core;

namespace Shantiri.Animation.Moves;

/// <summary>
/// Składa jeden ruch z kilku: przycina go, bierze część ciała z innego i dołącza następne. Gra gra naraz jeden klip na całym ciele, więc wynik jest
/// zwykłym klipem.
/// </summary>
// H5-Render: docs/engine/07-animation.md
internal sealed class MoveMixer(MoveRig rig, Func<string, (string Name, AnimationContent Content)> find)
{
    private const float Step = 1 / 30f;
    private const float Shortest = 0.1f;
    private const float Passage = 0.2f; // Sekundy przejścia między dwoma ruchami.

    /// <summary>Ruch z gry bez składania.</summary>
    public static MixedMove Describe(string key, AnimationContent content) => new(content, [new(key, 0, 0, FindHit(content.Clip.Markers))]);

    public MixedMove Mix(ModelAnimation animation, AnimationContent original, MoveMix mix)
    {
        var clip = original.Clip;
        var from = Math.Clamp(mix.From, 0, Math.Max(0, clip.Duration - Shortest));
        var to = Math.Clamp(mix.To ?? clip.Duration, Math.Min(clip.Duration, from + Shortest), clip.Duration);
        var own = new Play(rig, original.Clip, original.MovementSpeed, from, to - from, 1);
        var first = mix.Layer is { } layer && rig.HasParts ? CreateLayered(own, animation.Name, layer, original) : new Part(own.Length, own.Read, own.ToSource);

        // Marszu nie da się połączyć z innym ruchem, bo gra przez cały klip przesuwa jednostkę z jedną prędkością.
        string[] next = original.MovementSpeed == 0 ? [.. mix.Next] : [];
        var parts = new List<(string Key, float Start, float SourceStart, Part Part, IReadOnlyList<ClipMarker> Markers)>();
        var ownMarkers = FindMarkers(clip, from, to, first.Length / own.Length / first.Repeats);
        var hasOwnHit = ownMarkers.Any(marker => marker.Text == MoveTiming.Hit);
        parts.Add((animation.Key, 0, from, first, [.. ownMarkers, .. hasOwnHit ? [] : first.Hits]));
        foreach (var key in next)
        {
            var (_, content) = find(key);
            var play = new Play(rig, content.Clip, content.MovementSpeed, 0, content.Clip.Duration, FindRate(content, original));
            var (_, start, _, last, _) = parts[^1];
            parts.Add((key, start + last.Length - FindPassage(last.Length, play.Length), 0, new(play.Length, play.Read, play.ToSource), FindMarkers(content.Clip, 0, content.Clip.Duration, play.Length / content.Clip.Duration)));
        }

        var duration = parts[^1].Start + parts[^1].Part.Length;
        var placed = parts.Index().SelectMany(part => part.Item.Markers
                // Miejsca łączenia z sąsiednimi ruchami mają sens tylko na początku i na końcu całości.
                .Where(marker => !(marker.Text == MoveTiming.StartCut && part.Index > 0) && !(marker.Text == MoveTiming.EndCut && part.Index < parts.Count - 1))
                .Select(marker => (Part: part.Index, Marker: marker with { Time = part.Item.Start + marker.Time })))
            .OrderBy(item => item.Marker.Time).ToArray();
        var steps = Math.Max(2, (int)MathF.Ceiling(duration / Math.Clamp(clip.TimeStep, 1 / 120f, Step) - 1e-3f) + 1);
        float[] times = [.. Enumerable.Range(0, steps).Select(frame => duration * frame / (steps - 1))];
        times = [.. times, .. placed.Select(item => item.Marker.Time).Where(time => time < duration && times.All(other => Math.Abs(other - time) > 1e-3f)).Distinct()];
        Array.Sort(times);

        var speed = original.MovementSpeed * own.Length * first.Repeats / first.Length;
        var poses = new BoneTransform[times.Length][];
        Parallel.For(0, times.Length, frame => poses[frame] = own.Travel(Read(times[frame]), -times[frame] * speed));
        float[] sources = [.. times.Select(time => first.ToSource(Math.Min(time, first.Length)))];
        var known = rig.Skeleton.Bones.Select(bone => bone.Name).ToHashSet();
        var mixed = original with
        {
            MovementSpeed = speed,
            Clip = clip with
            {
                Duration = duration,
                TimeStep = duration / (steps - 1),
                Tracks =
                [
                    .. rig.Skeleton.Bones.Index().Select(bone => ClipWriter.CreateTrack(bone.Item.Name, times, [.. poses.Select(pose => pose[bone.Index])])),
                    .. clip.Tracks.Where(track => !known.Contains(track.Bone)).Select(track => ClipWriter.CreateTrack(track.Bone, times, [.. sources.Select(time => BoneMotion.Sample(track, time, ClipAnimator.FindFrame(clip, time)))])),
                ],
                Numbers = [.. clip.Numbers.Select(track => track with { Curve = ClipWriter.CreateNumbers(track.Curve, clip, times, sources) })],
                Markers = [.. placed.Select(item => item.Marker)],
            },
        };
        return new(mixed, [.. parts.Index().Select(part => new MoveSegment(part.Item.Key, part.Item.Start, part.Item.SourceStart,
            // Dźwięk podstawowego ruchu nie ma związku z trafieniem, które przyszło z drugiego.
            part.Index == 0 && !hasOwnHit ? null : placed.Index().Where(item => item.Item.Part == part.Index && item.Item.Marker.Text == MoveTiming.Hit).Select(item => ((int, float)?)(item.Index, FindSourceHit(part.Index))).FirstOrDefault()))]);

        float FindSourceHit(int part) => (part == 0 ? clip : find(parts[part].Key).Content.Clip).Markers.Where(marker => marker.Text == MoveTiming.Hit && (part > 0 || marker.Time >= from))
            .Select(marker => marker.Time).DefaultIfEmpty(from).First();

        BoneTransform[] Read(float time)
        {
            var at = parts.FindLastIndex(part => time >= part.Start);
            var pose = parts[at].Part.Read(time - parts[at].Start);
            // W krótkim ruchu poprzednie przejście może jeszcze trwać.
            if (at == 0 || time >= parts[at - 1].Start + parts[at - 1].Part.Length)
                return pose;
            var passage = parts[at - 1].Start + parts[at - 1].Part.Length - parts[at].Start;
            return Blend(parts[at - 1].Part.Read(time - parts[at - 1].Start), pose, Smooth((time - parts[at].Start) / passage));
        }
    }

    /// <summary>Kawałek złożonego ruchu.</summary>
    /// <param name="Read">Poza w podanej sekundzie kawałka.</param>
    /// <param name="ToSource">Chwila klipu, od którego zaczęło się składanie.</param>
    private sealed record Part(float Length, Func<float, BoneTransform[]> Read, Func<float, float> ToSource)
    {
        /// <summary>Ile razy powtarza się w nim podstawowy ruch.</summary>
        public int Repeats { get; init; } = 1;

        /// <summary>Trafienia z ruchu, który porusza częścią ciała.</summary>
        public IReadOnlyList<ClipMarker> Hits { get; init; } = [];
    }

    /// <summary>Kawałek jednego klipu grany w stałym tempie.</summary>
    /// <param name="rate">Ile sekund klipu mija w sekundzie złożonego ruchu.</param>
    private sealed class Play(MoveRig rig, ClipContent clip, float speed, float from, float length, float rate)
    {
        private readonly ClipPoses _poses = new(rig, clip, speed);
        private WeaponGrips? _grips;

        public float Length { get; } = length / rate;
        public WeaponGrips Grips => _grips ??= new(rig, Length, Read);

        public float ToSource(float time) => Math.Min(from + Math.Clamp(time, 0, Length) * rate, clip.Duration);

        public BoneTransform[] Read(float time) => _poses.Place(ToSource(time));

        public BoneTransform[] Travel(BoneTransform[] pose, float distance) => _poses.Travel(pose, distance);
    }

    /// <summary>Część ciała porusza się według innego ruchu niż reszta.</summary>
    private Part CreateLayered(Play own, string name, MoveLayer layer, AnimationContent original)
    {
        var (otherName, content) = find(layer.Move);
        var other = new Play(rig, content.Clip, content.MovementSpeed, 0, content.Clip.Duration, FindRate(content, original));
        var (isOwnLooped, isOtherLooped) = (PoseTrack.IsLooped(name), PoseTrack.IsLooped(otherName));
        // Postawa i marsz powtarzają się tyle razy, ile trzeba, a pojedynczy ruch gra raz i dopasowuje tempo.
        var length = isOwnLooped && !isOtherLooped ? other.Length : own.Length;
        var ownRepeats = isOwnLooped ? Math.Max(1, (int)MathF.Round(length / own.Length)) : 1;
        var otherRepeats = isOtherLooped ? Math.Max(1, (int)MathF.Round(length / other.Length)) : 1;
        var (top, below) = layer.Part == MovePart.Legs ? (own, other) : (other, own);
        var starts = rig.FindStarts(layer.Part == MovePart.Arms ? MovePart.Arms : MovePart.Torso);
        bool[] isTop = [.. Enumerable.Range(0, rig.Skeleton.Bones.Count).Select(bone => starts.Any(start => rig.IsUnder(bone, start)))];
        var passage = isOwnLooped && isOtherLooped ? 0 : FindPassage(length, length);
        var topGrips = top.Grips; // Klatki powstają równolegle, więc chwyty muszą być gotowe wcześniej.
        return new(length, Read, time => own.ToSource(Repeat(time, own, ownRepeats)))
        {
            Repeats = ownRepeats,
            Hits = [.. content.Clip.Markers.Where(marker => marker.Text == MoveTiming.Hit && marker.Time <= content.Clip.Duration).Select(marker => marker with { Time = marker.Time / content.Clip.Duration * length / otherRepeats })],
        };

        float Repeat(float time, Play play, int repeats)
        {
            var place = Math.Clamp(time / length, 0, 1) * repeats;
            return (place - Math.Min(MathF.Floor(place), repeats - 1)) * play.Length;
        }

        BoneTransform[] Read(float time)
        {
            var (ownTime, otherTime) = (Repeat(time, own, ownRepeats), Repeat(time, other, otherRepeats));
            var alone = own.Read(ownTime);
            // Na brzegach zostaje sam podstawowy ruch, więc gra nie skoczy przy przejściu do sąsiednich.
            var share = passage == 0 ? 1 : Smooth(Math.Min(time, length - time) / passage);
            if (share <= 0)
                return alone;
            var (topTime, topPose, pose) = layer.Part == MovePart.Legs ? (ownTime, alone, other.Read(otherTime)) : (otherTime, other.Read(otherTime), alone.ToArray());
            var before = rig.ToWorld(topPose);
            for (var bone = 0; bone < pose.Length; bone++)
                if (isTop[bone] || rig.IsWeapon[bone])
                    pose[bone] = topPose[bone];
            var world = rig.ToWorld(pose);
            // Tułów pochyla się względem świata, a nie bioder, więc cios trafia tam, gdzie trafiał.
            if (layer.Part != MovePart.Arms)
                foreach (var start in starts)
                    rig.SetWorld(pose, world, start, world[start].Position, before[start].Rotation);
            foreach (var grip in topGrips.All)
                topGrips.Hold(pose, world, before, grip, topTime, holdsHands: true);
            return share >= 1 ? pose : Blend(alone, pose, share);
        }
    }

    /// <summary>Poza między dwiema innymi. Broń, którą obie trzymają w tej samej dłoni, zostaje w niej przez całe przejście.</summary>
    public BoneTransform[] Blend(BoneTransform[] first, BoneTransform[] second, float share)
    {
        BoneTransform[] pose = [.. first.Zip(second).Select(pair => new BoneTransform(Vector3.Lerp(pair.First.Position, pair.Second.Position, share),
            Quaternion.Slerp(pair.First.Rotation, pair.Second.Rotation, share), Matrix4x4.Lerp(pair.First.Scale, pair.Second.Scale, share)))];
        var (from, to, world) = (rig.ToWorld(first), rig.ToWorld(second), rig.ToWorld(pose));
        foreach (var weapon in rig.Weapons.Where(weapon => weapon.IsFree))
        {
            var near = rig.Size * 0.1f;
            Limb[] hands = [.. rig.Hands.Where(hand => WeaponGrips.FindDistance(weapon, from, hand.End) < near && WeaponGrips.FindDistance(weapon, to, hand.End) < near)
                .OrderBy(hand => WeaponGrips.FindDistance(weapon, from, hand.End) + WeaponGrips.FindDistance(weapon, to, hand.End))];
            if (hands.Length == 0)
                continue;
            var held = Mix(weapon.Bone, hands[0].End);
            rig.SetWorld(pose, world, weapon.Bone, held.Position, held.Rotation);
            if (!weapon.TakesTwoHands)
                continue;
            foreach (var hand in hands.Skip(1))
            {
                var place = Mix(hand.End, weapon.Bone);
                rig.Reach(pose, world, hand, place.Position, place.Rotation);
            }
        }
        return pose;

        // Miejsce kości względem innej, pośrednie między obiema pozami, przeniesione do nowej pozy.
        (Vector3 Position, Quaternion Rotation) Mix(int bone, int by)
        {
            var (one, two) = (See(from), See(to));
            return (world[by].Position + Vector3.Transform(Vector3.Lerp(one.Position, two.Position, share), world[by].Rotation), Quaternion.Normalize(world[by].Rotation * Quaternion.Slerp(one.Rotation, two.Rotation, share)));

            (Vector3 Position, Quaternion Rotation) See(BonePlace[] places)
            {
                var back = Quaternion.Conjugate(places[by].Rotation);
                return (Vector3.Transform(places[bone].Position - places[by].Position, back), Quaternion.Normalize(back * places[bone].Rotation));
            }
        }
    }

    /// <summary>Ruch wraca do pozy, od której zaczął.</summary>
    public static bool IsSame(BoneTransform[] first, BoneTransform[] last)
    {
        const float same = 0.94f; // cos połowy kąta, około 40°
        return first.Zip(last).All(pair => Math.Abs(Quaternion.Dot(pair.First.Rotation, pair.Second.Rotation)) > same);
    }

    /// <summary>Cały ruch zaczyna od innego klipu. Dźwięk, efekt i widoczność siatek zostają własne, a klip gra tak szybko jak w swojej animacji.</summary>
    /// <exception cref="InvalidDataException">Tylko jeden z ruchów przesuwa jednostkę.</exception>
    public static AnimationContent Replace(AnimationContent own, AnimationContent other)
    {
        if (own.MovementSpeed == 0 != (other.MovementSpeed == 0))
            throw new InvalidDataException("Marsz może zastąpić tylko inny marsz, bo gra przesuwa jednostkę z prędkością zapisaną przy ruchu.");
        var rate = FindRate(other, own);
        var duration = other.Clip.Duration / rate;
        var known = other.Clip.Tracks.Select(track => track.Bone).ToHashSet();
        float[] times = [.. Enumerable.Range(0, 31).Select(i => duration * i / 30)], sources = [.. times.Select(time => time / duration * own.Clip.Duration)];
        return own with
        {
            MovementSpeed = other.MovementSpeed * rate,
            Clip = other.Clip with
            {
                Name = own.Clip.Name,
                Duration = duration,
                TimeStep = other.Clip.TimeStep / rate,
                Tracks =
                [
                    .. other.Clip.Tracks.Select(track => track with { Position = Pace(track.Position), Rotation = Pace(track.Rotation), Scale = Pace(track.Scale) }),
                    .. own.Clip.Tracks.Where(track => !known.Contains(track.Bone)).Select(track => ClipWriter.CreateTrack(track.Bone, times, [.. sources.Select(time => BoneMotion.Sample(track, time, ClipAnimator.FindFrame(own.Clip, time)))])),
                ],
                Numbers = [.. own.Clip.Numbers.Select(track => track with { Curve = ClipWriter.CreateNumbers(track.Curve, own.Clip, times, sources) })],
                Markers = [.. other.Clip.Markers.Select(marker => marker with { Time = marker.Time / rate })],
            },
        };

        MotionCurve Pace(MotionCurve curve) => rate == 1 ? curve : curve with { Knots = [.. curve.Knots.Select(knot => knot / rate)] };
    }

    // Klip może mieć w opisie własne tempo. W złożonym ruchu obowiązuje tempo podstawowego.
    private static float FindRate(AnimationContent content, AnimationContent original) => content.SpeedFactor > 0 && original.SpeedFactor > 0 ? content.SpeedFactor / original.SpeedFactor : 1;

    private static float FindPassage(float first, float second) => Math.Min(Passage, Math.Min(first, second) / 3);

    public static float Smooth(float part) => Math.Clamp(part, 0, 1) is var place ? place * place * (3 - 2 * place) : 0;

    /// <summary>Znaczniki kawałka klipu, licząc od jego początku.</summary>
    private static IReadOnlyList<ClipMarker> FindMarkers(ClipContent clip, float from, float to, float scale) =>
        [.. clip.Markers.Where(marker => marker.Time >= from && marker.Time <= to).Select(marker => marker with { Time = (marker.Time - from) * scale })];

    private static (int, float)? FindHit(IReadOnlyList<ClipMarker> markers) =>
        markers.Index().Where(marker => marker.Item.Text == MoveTiming.Hit).Select(marker => ((int, float)?)(marker.Index, marker.Item.Time)).FirstOrDefault();
}
