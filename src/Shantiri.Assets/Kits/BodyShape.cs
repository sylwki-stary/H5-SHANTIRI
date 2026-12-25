using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Zmienia proporcje siatki według <see cref="KitProportions"/>. To pomoc edytora, a nie zachowanie gry: kości i animacje zostają, a gra dostaje
/// gotową siatkę. Każda kość ma swoje przekształcenie, a wierzchołek miesza je według wag, tak samo jak w ruchu. Dlatego przejścia są gładkie,
/// a to samo miejsce na dwóch częściach trafia w to samo miejsce.
/// </summary>
internal sealed class BodyShape
{
    private enum Role
    {
        /// <summary>Zostaje bez zmian, na przykład broń, stopa albo skrzydło.</summary>
        None,
        Head,
        Torso,
        UpperArm,
        Arm,
        Hand,
        Leg,
    }

    /// <param name="From">Staw albo początek kości, wokół której zmienia się grubość.</param>
    /// <param name="To">Następny staw.</param>
    private readonly record struct BoneShape(Role Role, Vector3 From, Vector3 To);

    private readonly BoneShape[] _bones;
    private readonly float _middle, _depth, _hips, _shoulders, _neck, _width, _step;

    public BodyShape(SkeletonContent? skeleton, float size)
    {
        _step = size * 1e-3f;
        var bones = skeleton?.Bones ?? [];
        var slots = CutPlanner.FindBoneSlots(skeleton);
        Vector3[] joints = [.. bones.Select(bone => ExchangeAxes.Invert(bone.InverseBind).Translation)];
        // Kość pomocnicza bez własnego miejsca leży w samym zerze i nie wyznacza żadnego stawu.
        bool HasPlace(int bone) => joints[bone].Length() > size * 1e-4f;
        bool Is(int bone, params string[] words) => words.Any(word => bones[bone].Name.Contains(word, StringComparison.OrdinalIgnoreCase));

        var roles = new Role[bones.Count];
        for (var bone = 0; bone < roles.Length; bone++)
        {
            var parent = bones[bone].Parent;
            var isWeapon = BoneNames.IsWeapon(bones[bone].Name) && !Is(bone, "armor", "armour") || parent >= 0 && IsHeld(parent);
            roles[bone] = isWeapon ? Role.None : slots[bone] switch
            {
                CutPlanner.Head => Is(bone, "neck") ? Role.None : Role.Head,
                CutPlanner.LeftArm or CutPlanner.RightArm => Is(bone, "clavic") ? Role.Torso : Is(bone, "hand", "wrist", "palm", "finger", "thumb") || parent >= 0 && roles[parent] == Role.Hand ? Role.Hand : Role.Arm,
                CutPlanner.Legs => Is(bone, "foot", "ankle", "toe") || parent >= 0 && slots[parent] == CutPlanner.Legs && roles[parent] == Role.None ? Role.None : Role.Leg,
                CutPlanner.Torso => Role.Torso,
                _ => Role.None,
            };
        }
        // Kość, która rusza całym modelem, nie jest tułowiem.
        for (var bone = 0; bone < roles.Length; bone++)
            if (roles[bone] == Role.Torso && (bones[bone].Parent < 0 || !HasPlace(bone)))
                roles[bone] = Role.None;

        // Odcinki kończyn. Kość bez własnego odcinka, na przykład skręt albo łokieć, bierze go od nadrzędnej.
        _bones = new BoneShape[bones.Count];
        for (var bone = 0; bone < roles.Length; bone++)
        {
            var (role, parent) = (roles[bone], bones[bone].Parent);
            var (from, to) = (joints[bone], joints[bone]);
            if (role is Role.Arm or Role.Leg)
            {
                var next = Enumerable.Range(bone + 1, roles.Length - bone - 1).Where(other => bones[other].Parent == bone && HasPlace(other) && slots[other] == slots[bone] && BoneNames.IsWeapon(bones[other].Name) == false
                    && Vector3.Distance(joints[other], joints[bone]) > size * 0.02f && !Is(other, "twist")).DefaultIfEmpty(-1).First();
                if (HasPlace(bone) && next >= 0)
                    to = joints[next];
                else if (FindAbove(bone, role) is { } above)
                    (from, to) = (above.From, above.To);
                else
                    role = Role.None;
            }
            else if (role is Role.Head or Role.Hand && FindAbove(bone, role) is { } first)
                from = to = first.From; // Palce rosną razem z dłonią, a włosy z głową.
            _bones[bone] = new(role, from, to);
        }
        // Ramię to pierwszy odcinek ręki. Przy szerszych barkach tylko ono się skraca, więc dłoń dalej trzyma to, co trzymała.
        for (var bone = 0; bone < roles.Length; bone++)
            if (_bones[bone].Role == Role.Arm && FindRoot(bone) is var root && _bones[root].From == _bones[bone].From)
                _bones[bone] = _bones[bone] with { Role = Role.UpperArm };

        Vector3[] shoulders = [.. _bones.Where(bone => bone.Role == Role.UpperArm).Select(bone => bone.From).Distinct()];
        Vector3[] legs = [.. Enumerable.Range(0, _bones.Length).Where(bone => _bones[bone].Role == Role.Leg && FindRoot(bone) == bone).Select(bone => _bones[bone].From)];
        Vector3[] torso = [.. Enumerable.Range(0, _bones.Length).Where(bone => _bones[bone].Role == Role.Torso && Is(bone, "spine", "chest", "hip", "pelvis")).Select(bone => joints[bone])];
        var heads = _bones.Where(bone => bone.Role == Role.Head).Select(bone => bone.From.Z).ToArray();
        _middle = shoulders.Length == 0 ? 0 : (shoulders.Min(place => place.X) + shoulders.Max(place => place.X)) / 2;
        _width = shoulders.Length == 0 ? 0 : (shoulders.Max(place => place.X) - shoulders.Min(place => place.X)) / 2;
        _shoulders = shoulders.Length == 0 ? 0 : shoulders.Average(place => place.Z);
        _hips = legs.Length == 0 ? 0 : legs.Average(place => place.Z);
        _depth = torso.Length == 0 ? 0 : torso.Average(place => place.Y);
        _neck = heads.Length == 0 ? _shoulders + size * 0.05f : Math.Max(heads.Min(), _shoulders + size * 0.01f);
        // U zwierząt barki i biodra leżą na tej samej wysokości, więc wzory dla stojącej postaci nic by tam nie znaczyły.
        var isStanding = shoulders.Length > 1 && legs.Length > 1 && _shoulders - _hips > size * 0.1f && _width > size * 0.02f;
        Regions = new(heads.Length > 0, isStanding, Has(Role.UpperArm), Has(Role.Hand), isStanding, Has(Role.Leg));

        bool Has(Role role) => _bones.Any(bone => bone.Role == role);

        bool IsHeld(int bone) => BoneNames.IsWeapon(bones[bone].Name) && !Is(bone, "armor", "armour") || bones[bone].Parent is >= 0 and var parent && IsHeld(parent);

        BoneShape? FindAbove(int bone, Role role)
        {
            for (var above = bones[bone].Parent; above >= 0; above = bones[above].Parent)
                if (_bones[above].Role == role)
                    return _bones[above];
            return null;
        }

        int FindRoot(int bone)
        {
            var root = bone;
            for (var above = bones[bone].Parent; above >= 0; above = bones[above].Parent)
                if (_bones[above].Role == _bones[bone].Role || _bones[above].Role == Role.UpperArm && _bones[bone].Role == Role.Arm)
                    root = above;
            return root;
        }
    }

    public KitRegions Regions { get; }

    /// <param name="skin">Kości wierzchołka. Bez nich zostaje na miejscu.</param>
    public (Vector3 Position, Vector3 Normal) Move(KitProportions change, Vector3 position, Vector3 normal, IReadOnlyList<GltfInfluence> skin)
    {
        if (skin.Count == 0 || !skin.Any(influence => _bones[influence.Joint].Role != Role.None))
            return (position, normal);
        var place = Move(position);
        if (normal.LengthSquared() < 1e-12f)
            return (place, normal);
        // Normalna wynika z tego, jak przesuwają się dwa sąsiednie miejsca powierzchni.
        var side = Vector3.Normalize(Vector3.Cross(normal, Math.Abs(normal.Z) < 0.9f * normal.Length() ? Vector3.UnitZ : Vector3.UnitX)) * _step;
        var up = Vector3.Normalize(Vector3.Cross(normal, side)) * _step;
        var turned = Vector3.Cross(Move(position + side) - Move(position - side), Move(position + up) - Move(position - up));
        return (place, turned.LengthSquared() > 0 ? Vector3.Normalize(turned) * normal.Length() : normal);

        Vector3 Move(Vector3 from)
        {
            var (sum, weight) = (Vector3.Zero, 0f);
            foreach (var influence in skin)
                (sum, weight) = (sum + this.Move(change, from, _bones[influence.Joint]) * influence.Weight, weight + influence.Weight);
            return weight > 0 ? sum / weight : from;
        }
    }

    private Vector3 Move(KitProportions change, Vector3 place, BoneShape bone)
    {
        switch (bone.Role)
        {
            case Role.Head:
                return bone.From + (place - bone.From) * change.Head;
            case Role.Hand:
                return bone.From + (place - bone.From) * change.Hands;
            case Role.Leg:
                return Thicken(place, bone, change.Legs);
            case Role.Arm:
                return Thicken(place, bone, change.Arms);
            case Role.UpperArm when Regions.Shoulders:
                var along = bone.To - bone.From;
                var left = 1 - Math.Clamp(Vector3.Dot(place - bone.From, along) / along.LengthSquared(), 0, 1);
                return Thicken(place, bone, change.Arms) + Vector3.UnitX * ((change.Shoulders - 1) * _width * MathF.Sign(bone.From.X - _middle) * left);
            case Role.UpperArm:
                return Thicken(place, bone, change.Arms);
            case Role.Torso when Regions.Torso:
                // Barki poszerzają tułów od pasa w górę, a grubość jest największa w pasie i znika przy barkach i biodrach, gdzie zaczynają się kończyny.
                var height = (place.Z - _hips) / (_shoulders - _hips);
                var wide = height > 1 ? 1 - Smooth((place.Z - _shoulders) / (_neck - _shoulders)) : Smooth(height);
                var thick = 1 + (change.Torso - 1) * Smooth(height / 0.35f) * (1 - Smooth((height - 0.45f) / 0.55f));
                return new(_middle + (place.X - _middle) * thick * (1 + (change.Shoulders - 1) * wide), _depth + (place.Y - _depth) * thick, place.Z);
            default:
                return place;
        }
    }

    private static Vector3 Thicken(Vector3 place, BoneShape bone, float size)
    {
        var axis = Vector3.Normalize(bone.To - bone.From);
        var center = bone.From + axis * Vector3.Dot(place - bone.From, axis);
        return center + (place - center) * size;
    }

    private static float Smooth(float value) => Math.Clamp(value, 0, 1) is var x ? x * x * (3 - 2 * x) : 0;
}
