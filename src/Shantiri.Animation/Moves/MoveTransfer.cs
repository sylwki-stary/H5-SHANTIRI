using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Core;

namespace Shantiri.Animation.Moves;

/// <summary>
/// Przenosi ruch na inny szkielet. Kości idą w te same strony co u dawcy, ale zachowują własną długość. Stopy stają tam, gdzie stawiał je dawca, w skali
/// nogi, a jednostka trzyma swoją broń tak, jak trzyma ją w postawie.
/// </summary>
// To pomoc edytora, a nie zachowanie gry. Gra łączy klip z kośćmi po samej nazwie, więc obcy klip rozciągnąłby model.
// H5-Render: docs/pseudocode/granny-sampling.md §1 (granny2.dll 50008820)
internal sealed class MoveTransfer
{
    private const float Step = 1 / 30f;
    private const float Passage = 0.2f; // Tyle trwa wejście z własnej postawy i powrót do niej.

    private readonly MoveRig _rig, _donor;
    private readonly BoneTransform[] _stance;
    private readonly BonePlace[] _stanceWorld;
    private readonly int[] _sources; // Kość dawcy dla każdej kości jednostki albo -1.
    private readonly Quaternion[] _turns; // Z obrotu kości dawcy do obrotu kości jednostki.
    private readonly int _body, _donorBody;
    private readonly (Limb Own, Limb Donor)[] _feet, _hands;
    private readonly (HeldWeapon Weapon, int Holder)[] _weapons;

    /// <param name="stance">Postawa jednostki: stąd są długości kości, palce, broń i to, czego dawca nie ma.</param>
    /// <param name="donorStance">Postawa dawcy, razem z którą liczy się skala.</param>
    /// <exception cref="InvalidDataException">Budowa jednostek za bardzo się różni.</exception>
    public MoveTransfer(MoveRig rig, BoneTransform[] stance, MoveRig donor, BoneTransform[] donorStance)
    {
        (_rig, _donor, _stance, _stanceWorld) = (rig, donor, stance, rig.ToWorld(stance));
        var donorWorld = donor.ToWorld(donorStance);
        (_feet, _hands) = (Pair(rig.Feet, donor.Feet), Pair(rig.Hands, donor.Hands));
        if (_feet.Length < 2 || _feet.Length != rig.Feet.Count || rig.Feet.Count != donor.Feet.Count || rig.Hands.Count != donor.Hands.Count || _hands.Length != rig.Hands.Count)
            throw new InvalidDataException("Te jednostki mają zbyt różną budowę, więc nie da się przenieść ruchu między nimi. Obie muszą mieć tyle samo nóg i rąk.");
        (_body, _donorBody) = (FindBody(rig), FindBody(donor));
        _sources = FindSources();
        _turns = FindTurns(donorWorld);
        Scale = _feet.Sum(foot => FindLength(_stanceWorld, foot.Own)) / _feet.Sum(foot => FindLength(donorWorld, foot.Donor));
        _weapons = [.. rig.Weapons.Where(weapon => weapon.IsFree).Select(weapon => (weapon, FindHolder(weapon)))];
        (Ground, DonorGround) = (_feet.Min(foot => _stanceWorld[foot.Own.End].Position.Z), _feet.Min(foot => donorWorld[foot.Donor.End].Position.Z));
    }

    /// <summary>Ile razy dłuższe są nogi jednostki niż dawcy. W tej skali są też kroki.</summary>
    public float Scale { get; }
    private float Ground { get; }
    private float DonorGround { get; }

    public AnimationContent Transfer(string name, AnimationContent content)
    {
        var clip = content.Clip;
        var steps = Math.Max(2, (int)MathF.Ceiling(clip.Duration / Math.Clamp(clip.TimeStep, 1 / 120f, Step) - 1e-3f) + 1);
        float[] times = [.. Enumerable.Range(0, steps).Select(frame => clip.Duration * frame / (steps - 1))];
        times = [.. times, .. clip.Markers.Select(marker => marker.Time).Where(time => time > 0 && time < clip.Duration && times.All(other => Math.Abs(other - time) > 1e-3f)).Distinct()];
        Array.Sort(times);
        var poses = new ClipPoses(_donor, clip, content.MovementSpeed);
        var grips = new WeaponGrips(_donor, clip.Duration, poses.Place);
        var speed = content.MovementSpeed * Scale;
        // Śmierć kończy się inaczej, niż zaczyna, więc nie wraca do postawy, a powtarzany ruch łączy się sam ze sobą.
        var (isLooped, returns) = (PoseTrack.IsLooped(name), MoveMixer.IsSame(poses.Place(0), poses.Place(clip.Duration)));
        var passage = Math.Min(Passage, clip.Duration / 3);
        var mixer = new MoveMixer(_rig, _ => default);
        var result = new BoneTransform[times.Length][];
        Parallel.For(0, times.Length, frame =>
        {
            var time = times[frame];
            var pose = Create(poses.Place(time), grips, time);
            var edge = Math.Min(time, returns ? clip.Duration - time : float.PositiveInfinity);
            if (!isLooped && edge < passage)
                pose = Enter(mixer, pose, MoveMixer.Smooth(edge / passage));
            for (var bone = 0; bone < pose.Length; bone++)
                if (_rig.Skeleton.Bones[bone].Parent < 0)
                    pose[bone] = pose[bone] with { Position = pose[bone].Position - Vector3.UnitY * (speed * time) };
            result[frame] = pose;
        });
        return content with
        {
            MovementSpeed = speed,
            Clip = clip with
            {
                TimeStep = clip.Duration / (steps - 1),
                Tracks = [.. _rig.Skeleton.Bones.Index().Select(bone => ClipWriter.CreateTrack(bone.Item.Name, times, [.. result.Select(pose => pose[bone.Index])]))],
                Numbers = [], // Widoczność dotyczy siatek dawcy.
            },
        };
    }

    private BoneTransform[] Create(BoneTransform[] donorPose, WeaponGrips grips, float time)
    {
        var from = _donor.ToWorld(donorPose);
        BoneTransform[] pose = [.. _stance];
        var world = _rig.ToWorld(pose);
        for (var bone = 0; bone < pose.Length; bone++)
            if (_sources[bone] is >= 0 and var source)
                _rig.SetWorld(pose, world, bone, bone == _body ? Place(from[source].Position) : world[bone].Position, Quaternion.Normalize(from[source].Rotation * _turns[bone]));

        // Noga o innych proporcjach ugina się tak, żeby stopa stała w swoim miejscu.
        BonePlace[] wanted = [.. world];
        foreach (var (own, donor) in _feet)
            wanted[own.End] = new(Matrix4x4.CreateTranslation(Place(from[donor.End].Position)), world[own.End].Rotation);
        foreach (var (own, _) in _feet)
            _rig.Approach(pose, world, own, wanted);
        foreach (var (own, _) in _feet)
            _rig.Reach(pose, world, own, wanted[own.End].Position, wanted[own.End].Rotation);

        // Część podpięta wprost pod kość główną idzie za ciałem.
        for (var bone = 0; bone < pose.Length; bone++)
            if (_sources[bone] < 0 && !_rig.IsWeapon[bone] && _rig.IsCarrier(bone) && _rig.Skeleton.Bones[bone].Parent >= 0)
                Follow(pose, world, bone, _body);
        foreach (var (weapon, holder) in _weapons)
            Hold(pose, world, from, weapon, holder, grips, time);
        return pose;
    }

    /// <summary>Przejście z postawy. Same kąty opuściłyby po drodze stopę pod ziemię, dlatego stopa idzie prosto do swojego miejsca.</summary>
    private BoneTransform[] Enter(MoveMixer mixer, BoneTransform[] pose, float share)
    {
        var target = _rig.ToWorld(pose);
        var result = mixer.Blend(_stance, pose, share);
        var world = _rig.ToWorld(result);
        foreach (var (own, _) in _feet)
            _rig.Reach(result, world, own, Vector3.Lerp(_stanceWorld[own.End].Position, target[own.End].Position, share), world[own.End].Rotation);
        return result;
    }

    private Vector3 Place(Vector3 donor) => new(donor.X * Scale, donor.Y * Scale, (donor.Z - DonorGround) * Scale + Ground);

    /// <summary>Stawia kość względem innej tak samo jak w postawie.</summary>
    private void Follow(BoneTransform[] pose, BonePlace[] world, int bone, int holder)
    {
        var turn = Quaternion.Normalize(world[holder].Rotation * Quaternion.Conjugate(_stanceWorld[holder].Rotation));
        _rig.SetWorld(pose, world, bone, world[holder].Position + Vector3.Transform(_stanceWorld[bone].Position - _stanceWorld[holder].Position, turn), Quaternion.Normalize(turn * _stanceWorld[bone].Rotation));
    }

    /// <summary>Broń zostaje w tej dłoni, w której jest w postawie, i celuje tam, gdzie broń dawcy.</summary>
    private void Hold(BoneTransform[] pose, BonePlace[] world, BonePlace[] from, HeldWeapon weapon, int holder, WeaponGrips grips, float time)
    {
        Follow(pose, world, weapon.Bone, holder);
        if (!weapon.TakesTwoHands || Array.Find(_hands, hand => hand.Own.End == holder) is not { Own: not null } main)
            return;
        foreach (var grip in grips.All.Where(grip => grip.Weapon.TakesTwoHands && grip.Hands.ContainsKey(main.Donor)))
        {
            var holders = grips.FindHolders(grip, time);
            var share = holders.Where(item => item.Holder == main.Donor.End || item.Holder == WeaponGrips.Both).Sum(item => item.Share);
            if (share <= 0)
                continue;
            var (tip, back) = FindEnds(from, grip.Weapon);
            var (ownTip, ownBack) = FindEnds(world, weapon);
            var (wanted, own) = (Vector3.Normalize(tip - back), Vector3.Normalize(ownTip - ownBack));
            // Program nie wie, który koniec jest ostrzem, więc broń obraca się w bliższą stronę.
            if (Vector3.Dot(wanted, own) < 0)
                wanted = -wanted;
            var turn = Quaternion.Slerp(Quaternion.Identity, MoveRig.FindArc(own, wanted), share);
            var pivot = world[holder].Position;
            _rig.SetWorld(pose, world, weapon.Bone, pivot + Vector3.Transform(world[weapon.Bone].Position - pivot, turn), Quaternion.Normalize(turn * world[weapon.Bone].Rotation));

            // Gdy dawca trzyma broń oburącz, druga dłoń też ją łapie, tak samo daleko od drzewca jak pierwsza.
            var both = holders.Where(item => item.Holder == WeaponGrips.Both).Sum(item => item.Share);
            if (both <= 0)
                return;
            var gap = WeaponGrips.FindDistance(weapon, world, holder);
            foreach (var (hand, _) in _hands.Where(hand => hand.Own != main.Own))
            {
                var (first, last) = FindEnds(world, weapon);
                var place = world[hand.End].Position;
                var near = first + (last - first) * Math.Clamp(Vector3.Dot(place - first, last - first) / (last - first).LengthSquared(), 0.03f, 0.97f);
                var away = place - near;
                var target = away.Length() < 1e-5f ? near : near + Vector3.Normalize(away) * gap;
                _rig.Reach(pose, world, hand, Vector3.Lerp(place, target, both), world[hand.End].Rotation);
            }
            return;
        }
    }

    private static (Vector3 Tip, Vector3 Back) FindEnds(BonePlace[] world, HeldWeapon weapon) => (Vector3.Transform(weapon.To, world[weapon.Bone].Matrix), Vector3.Transform(weapon.From, world[weapon.Bone].Matrix));

    /// <summary>Kto trzyma broń w postawie: najbliższa dłoń, a schowaną najbliższa część ciała.</summary>
    private int FindHolder(HeldWeapon weapon)
    {
        var hand = _rig.Hands.Select(hand => hand.End).OrderBy(bone => WeaponGrips.FindDistance(weapon, _stanceWorld, bone)).Append(_body).First();
        return WeaponGrips.FindDistance(weapon, _stanceWorld, hand) < _rig.Size * 0.1f ? hand : _rig.Body.Append(_body).MinBy(bone => WeaponGrips.FindDistance(weapon, _stanceWorld, bone));
    }

    /// <summary>Łączy kończyny po nazwach, a gdy są różne, po stronie ciała.</summary>
    private (Limb Own, Limb Donor)[] Pair(IReadOnlyList<Limb> own, IReadOnlyList<Limb> donor)
    {
        string Name(MoveRig rig, Limb limb) => rig.Skeleton.Bones[limb.End].Name;
        return [.. own.Select(limb => (limb, donor.FirstOrDefault(other => Name(_donor, other).Equals(Name(_rig, limb), StringComparison.OrdinalIgnoreCase))
            ?? (own.Count > 2 ? null : donor.FirstOrDefault(other => _donor.IsLeft(other.End) == _rig.IsLeft(limb.End))))).Where(pair => pair.Item2 is not null).Select(pair => (pair.limb, pair.Item2!))];
    }

    private static int FindBody(MoveRig rig)
    {
        var bone = rig.Feet[0].Upper;
        while (!rig.IsCarrier(bone))
            bone = rig.Skeleton.Bones[bone].Parent;
        return bone;
    }

    private int[] FindSources()
    {
        string[] names = [.. _rig.Skeleton.Bones.Select(bone => bone.Name)], donorNames = [.. _donor.Skeleton.Bones.Select(bone => bone.Name)];
        string?[] roles = [.. donorNames.Select(name => BoneNames.FindRole(name, donorNames))];
        var result = new int[names.Length];
        for (var bone = 0; bone < names.Length; bone++)
            result[bone] = Find(bone);
        return result;

        int Find(int bone)
        {
            if (bone == _body)
                return _donorBody;
            foreach (var (own, donor) in _feet.Concat(_hands))
                if (bone == own.Upper || bone == own.Lower || bone == own.End)
                    return bone == own.Upper ? donor.Upper : bone == own.Lower ? donor.Lower : donor.End;
            // Palce trzymają własną broń, a kość główna to miejsce na polu bitwy.
            if (_rig.IsWeapon[bone] || _rig.Skeleton.Bones[bone].Parent < 0 || _rig.Hands.Any(hand => _rig.IsUnder(bone, hand.End)))
                return -1;
            var found = Array.FindIndex(donorNames, name => name.Equals(names[bone], StringComparison.OrdinalIgnoreCase));
            if (found < 0 && BoneNames.FindRole(names[bone], names) is { } role)
                found = Array.IndexOf(roles, role);
            return found < 0 || _donor.IsWeapon[found] || _donor.Skeleton.Bones[found].Parent < 0 ? -1 : found;
        }
    }

    /// <summary>Siatki stoją w różnych pozach, na przykład z rękami w dół albo na boki, więc odcinek kończyny dostaje poprawkę na kierunek.</summary>
    private Quaternion[] FindTurns(BonePlace[] donorWorld)
    {
        Quaternion[] ways = [.. _stance.Select(_ => Quaternion.Identity)];
        foreach (var (own, donor) in _feet.Concat(_hands))
        {
            ways[own.Upper] = FindWay(own.Upper, own.Lower, donor.Upper, donor.Lower);
            ways[own.Lower] = FindWay(own.Lower, own.End, donor.Lower, donor.End);
        }
        // Dłoń leży w siatce wzdłuż przedramienia, a stopa zawsze na ziemi.
        foreach (var (own, _) in _hands)
            ways[own.End] = ways[own.Lower];
        return [.. _sources.Index().Select(bone => bone.Item < 0 ? Quaternion.Identity : Quaternion.Normalize(Quaternion.Conjugate(_donor.FindBind(bone.Item)) * ways[bone.Index] * _rig.FindBind(bone.Index)))];

        Quaternion FindWay(int bone, int next, int donorBone, int donorNext) =>
            MoveRig.FindArc(See(_rig, _stanceWorld, bone, next), See(_donor, donorWorld, donorBone, donorNext));

        // Kierunek odcinka w pozie z siatki. Długości bywają w klipie inne niż w siatce, dlatego odcinek jest z postawy.
        static Vector3 See(MoveRig rig, BonePlace[] world, int bone, int next) =>
            Vector3.Normalize(Vector3.Transform(world[next].Position - world[bone].Position, rig.FindBind(bone) * Quaternion.Conjugate(world[bone].Rotation)));
    }

    private static float FindLength(BonePlace[] world, Limb limb) =>
        Vector3.Distance(world[limb.Upper].Position, world[limb.Lower].Position) + Vector3.Distance(world[limb.Lower].Position, world[limb.End].Position);
}
