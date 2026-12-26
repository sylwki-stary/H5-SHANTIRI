using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Animation.Moves;

/// <summary>Kto w danej chwili ruchu trzyma broń, i prowadzenie broni za nim po zmianie pozy.</summary>
internal sealed class WeaponGrips
{
    public const int Both = -2; // Broń trzymają obie ręce naraz.
    private const int GripSamples = 41;
    private const int GripBlend = 3; // Tyle sąsiednich chwil łączy się, gdy broń przechodzi z ręki do ręki albo z pochwy do dłoni.

    private readonly MoveRig _rig;
    private readonly float _duration;

    /// <param name="read">Poza w podanej sekundzie ruchu.</param>
    public WeaponGrips(MoveRig rig, float duration, Func<float, BoneTransform[]> read)
    {
        (_rig, _duration) = (rig, duration);
        var poses = Enumerable.Range(0, GripSamples).Select(i => rig.ToWorld(read(duration * i / (GripSamples - 1)))).ToArray();
        All = [.. rig.Weapons.Select(weapon => FindGrip(weapon, poses))];
    }

    public IReadOnlyList<Grip> All { get; }

    /// <summary>Kto trzyma broń w kolejnych chwilach klipu.</summary>
    /// <param name="Holders">Kość, za którą idzie wtedy broń, <see cref="Both"/> albo -1, gdy nikt jej nie trzyma.</param>
    /// <param name="Hands">Ręce, które choć raz ją trzymają, i ich najmniejsza odległość od broni.</param>
    public sealed record Grip(HeldWeapon Weapon, int[] Holders, IReadOnlyDictionary<Limb, float> Hands);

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
    public (int Holder, float Share)[] FindHolders(Grip grip, float time)
    {
        var at = _duration > 0 ? time / _duration * (GripSamples - 1) : 0;
        var near = Enumerable.Range(0, GripSamples).Select(index => (Holder: grip.Holders[index], Share: Math.Max(0, 1 - Math.Abs(index - at) / GripBlend))).Where(item => item.Share > 0).ToArray();
        var sum = near.Sum(item => item.Share);
        return [.. near.GroupBy(item => item.Holder).Select(group => (group.Key, group.Sum(item => item.Share) / sum))];
    }

    /// <summary>Broń trzymana oburącz idzie za ręką, którą ustawiono, a druga za bronią.</summary>
    /// <param name="posed">Na ile każdą z dłoni ustawiono ręcznie.</param>
    private static (int Holder, float Share)[] Lead((int Holder, float Share)[] holders, Dictionary<int, float> posed)
    {
        var (sum, most) = (posed.Values.Sum(), posed.Values.DefaultIfEmpty().Max());
        return sum == 0 ? holders : [.. holders.SelectMany(item => item.Holder != Both ? [item]
            : posed.Where(hand => hand.Value > 0).Select(hand => (hand.Key, item.Share * most * hand.Value / sum)).Append((Both, item.Share * (1 - most))).Where(part => part.Item2 > 0))];
    }

    public static (Vector3 Position, Quaternion Rotation) Blend((int Holder, float Share)[] holders, Func<int, (Vector3 Position, Quaternion Rotation)> find)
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

    public static float FindDistance(HeldWeapon weapon, BonePlace[] world, int bone)
    {
        if (bone < 0)
            return float.PositiveInfinity;
        var (from, to) = (Vector3.Transform(weapon.From, world[weapon.Bone].Matrix), Vector3.Transform(weapon.To, world[weapon.Bone].Matrix));
        var (way, place) = (to - from, world[bone].Position);
        var part = way.LengthSquared() < 1e-9f ? 0 : Math.Clamp(Vector3.Dot(place - from, way) / way.LengthSquared(), 0, 1);
        return Vector3.Distance(place, from + way * part);
    }

    /// <summary>Broń idzie za tym, co ją trzyma, a druga dłoń wraca na swoje miejsce na niej. Puszczona broń zostaje tam, gdzie kładzie ją gra.</summary>
    /// <param name="before">Poza, z której pochodzi chwyt.</param>
    /// <param name="holdsHands">Czy druga dłoń ma wrócić na broń.</param>
    /// <param name="offsets">Zmiany kości z ustawionej pozy albo null.</param>
    public void Hold(BoneTransform[] pose, BonePlace[] world, BonePlace[] before, Grip grip, float time, bool holdsHands, BoneOffset[]? offsets = null)
    {
        var bone = grip.Weapon.Bone;
        var posed = grip.Hands.Keys.ToDictionary(hand => hand.End, hand => offsets is null ? 0 : _rig.FindOwn(hand, _rig.Hands).Max(own => offsets[own].Share));
        var holders = Lead(FindHolders(grip, time), posed);
        if (grip.Weapon.IsFree)
        {
            var (position, rotation) = Blend(holders, Follow);
            _rig.SetWorld(pose, world, bone, position, rotation);
        }
        if (offsets?[bone] is { Share: > 0 } offset)
        {
            // Broń obraca się w dłoni, która ją trzyma.
            var (pivot, _) = Blend(holders, holder => (holder == Both ? grip.Hands.Keys.Aggregate(Vector3.Zero, (sum, hand) => sum + world[hand.End].Position / grip.Hands.Count) : world[holder < 0 ? bone : holder].Position, Quaternion.Identity));
            var turned = Quaternion.Normalize(world[bone].Rotation * offset.Turn);
            var way = Vector3.Transform(world[bone].Position - pivot, turned * Quaternion.Conjugate(world[bone].Rotation));
            _rig.SetWorld(pose, world, bone, pivot + way + offset.Move, turned);
        }
        if (!holdsHands || !grip.Weapon.TakesTwoHands)
            return;
        foreach (var (hand, closest) in grip.Hands)
        {
            // Dłoń, za którą poszła broń, już ją trzyma. Broń schowana przy pasie nie ma ciągnąć dłoni.
            var isHeld = holders.Where(item => item.Holder == Both || item.Holder != hand.End && grip.Hands.Keys.Any(other => other.End == item.Holder)).Sum(item => item.Share);
            var near = Math.Clamp((FindDistance(grip.Weapon, before, hand.End) - closest - _rig.Size * 0.03f) / (_rig.Size * 0.1f), 0, 1);
            var helps = isHeld * (1 - near * near * (3 - 2 * near)) * (1 - posed[hand.End]);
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
