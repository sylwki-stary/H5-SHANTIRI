using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Animation.Moves;

/// <summary>Miejsce kości w modelu.</summary>
/// <param name="Rotation">Obrót bez skali.</param>
internal readonly record struct BonePlace(Matrix4x4 Matrix, Quaternion Rotation)
{
    public Vector3 Position => Matrix.Translation;
}

/// <summary>Trzy stawy, które da się zgiąć tak, żeby ostatni trafił w wybrane miejsce: biodro, kolano i stopa albo bark, łokieć i dłoń.</summary>
internal sealed record Limb(int Upper, int Lower, int End);

/// <summary>Broń, tarcza albo strzała z własną kością.</summary>
/// <param name="From">Koniec najdłuższej osi, względem kości.</param>
/// <param name="Mirror">Płaszczyzna w układzie siatki, po odbiciu w której wygląda tak samo.</param>
/// <param name="IsFree">Kość nie leży w szkielecie pod dłonią. Tak jest w grze prawie zawsze, a broń trzyma w dłoni sam klip.</param>
/// <param name="TakesTwoHands">Można ją trzymać obiema rękami.</param>
internal sealed record HeldWeapon(int Bone, Vector3 From, Vector3 To, Matrix4x4 Mirror, bool IsFree, bool TakesTwoHands);

/// <summary>Szkielet z tym, co trzeba wiedzieć do zmiany ruchu. Gra zna tylko nazwy kości, więc role wynikają z nazw i z położenia.</summary>
// To pomoc edytora, a nie zachowanie gry: gra dostaje gotowy klip.
internal sealed class MoveRig
{
    private const float ShortBone = 0.02f; // Część wysokości modelu. Krótsza kość to skręt albo zaczep, a nie odcinek kończyny.
    private const float OffCenter = 0.05f;
    private const int MostPoints = 200;

    private readonly Matrix4x4[] _bind;
    private readonly int[] _pair;
    private readonly Matrix4x4?[] _mirrors; // Null oznacza kość, która zostaje przy swojej nadrzędnej.

    public MoveRig(ModelContent model)
    {
        Skeleton = model.Skeleton ?? throw new InvalidDataException("Model nie ma szkieletu, więc nie ma czym poruszać.");
        var bones = Skeleton.Bones;
        _bind = [.. bones.Select(bone => Matrix4x4.Invert(bone.InverseBind, out var place) ? place : Matrix4x4.Identity)];
        string[] names = [.. bones.Select(bone => bone.Name)];
        _pair = [.. names.Select(name => Array.IndexOf(names, BoneSides.FindPair(name, names)))];
        Size = Math.Max(1e-3f, _bind.Max(place => place.Translation.Z) - _bind.Min(place => place.Translation.Z));
        IsWeapon = [.. names.Select(BoneNames.IsWeapon)];
        for (var bone = 0; bone < bones.Count; bone++)
            IsWeapon[bone] |= bones[bone].Parent >= 0 && IsWeapon[bones[bone].Parent];
        Feet = FindLimbs("foot", "hoof", "paw");
        Hands = FindLimbs("hand", "wrist");
        Weapons = [.. FindWeapons(model)];
        _mirrors = [.. Enumerable.Range(0, bones.Count).Select(FindMirror)];
    }

    public SkeletonContent Skeleton { get; }
    public float Size { get; }
    public bool[] IsWeapon { get; }
    public IReadOnlyList<Limb> Feet { get; }
    public IReadOnlyList<Limb> Hands { get; }
    public IReadOnlyList<HeldWeapon> Weapons { get; }

    /// <summary>Kości tułowia i głowy, przy których może wisieć schowana broń.</summary>
    public IEnumerable<int> Body => Enumerable.Range(0, _bind.Length).Where(bone => !IsWeapon[bone] && Skeleton.Bones[bone].Parent >= 0 && Is(bone, "hip", "pelvis", "spine", "chest", "neck", "head"))
        .Concat(Feet.Select(foot => foot.Upper));

    /// <summary>Najbliższa kość, na której wiszą obie ręce, albo -1.</summary>
    public int FindShoulders()
    {
        if (Hands.Count < 2)
            return -1;
        var bone = Hands[0].Upper;
        while (bone >= 0 && !IsUnder(Hands[1].Upper, bone))
            bone = Skeleton.Bones[bone].Parent;
        return bone;
    }

    /// <summary>Tułów i nogi da się rozdzielić.</summary>
    public bool HasParts => Feet.Count > 0 && FindShoulders() is >= 0 and var shoulders && !IsCarrier(shoulders);

    /// <summary>Kości, od których zaczyna się tułów albo ręce. Wszystko pod nimi idzie razem z nimi, a reszta ciała należy do nóg.</summary>
    public IReadOnlyList<int> FindStarts(MovePart part)
    {
        var shoulders = FindShoulders();
        if (part == MovePart.Arms)
            return [.. Hands.Select(hand => Climb(hand.Upper, above => above == shoulders)).Distinct()];
        return [Climb(shoulders, IsCarrier)];

        // Najwyższa kość przed tą, na której trzeba się zatrzymać.
        int Climb(int bone, Func<int, bool> isEnd)
        {
            while (Skeleton.Bones[bone].Parent is >= 0 and var above && !isEnd(above))
                bone = above;
            return bone;
        }
    }

    /// <summary>Szkielet ma pary kości, więc lustro coś w nim zmienia.</summary>
    public bool HasSides => _pair.Index().Count(pair => pair.Index != pair.Item) >= 4;

    /// <summary>Kość niosąca całe ciało: główna albo jej bezpośrednia podrzędna.</summary>
    public bool IsCarrier(int bone) => Skeleton.Bones[bone].Parent is var parent && (parent < 0 || Skeleton.Bones[parent].Parent < 0);

    /// <summary>Obrót kości w pozie, w której zapisano siatkę.</summary>
    public Quaternion FindBind(int bone) => FindTurn(_bind[bone]);

    /// <summary>Lewa strona modelu, który patrzy w stronę -Y, ma dodatnie X.</summary>
    public bool IsLeft(int bone) => _bind[bone].Translation.X > 0;

    /// <summary>Kość można przesunąć: niesie ciało, jest bronią albo końcem ręki lub nogi.</summary>
    public bool CanMove(int bone) => Skeleton.Bones[bone].Parent >= 0 && !IsWeapon[bone] && IsCarrier(bone) || Weapons.Any(weapon => weapon.Bone == bone) || Hands.Concat(Feet).Any(limb => limb.End == bone);

    /// <summary>Kości, które niosą tylko tę rękę albo nogę, razem z obojczykiem, aż do jej końca.</summary>
    public IEnumerable<int> FindOwn(Limb limb, IReadOnlyList<Limb> all)
    {
        for (var bone = limb.End; bone >= 0; bone = Skeleton.Bones[bone].Parent)
            if (IsUnder(bone, limb.Upper) || all.Count > 1 && !all.Any(other => other != limb && IsUnder(other.End, bone)))
                yield return bone;
    }

    public BonePlace[] ToWorld(BoneTransform[] pose)
    {
        var world = new BonePlace[pose.Length];
        for (var bone = 0; bone < pose.Length; bone++)
            world[bone] = FindPlace(pose, world, bone);
        return world;
    }

    /// <summary>Stawia kość w wybranym miejscu modelu. Wszystko, co jest pod nią, idzie za nią.</summary>
    public void SetWorld(BoneTransform[] pose, BonePlace[] world, int bone, Vector3 position, Quaternion rotation)
    {
        var parent = Skeleton.Bones[bone].Parent;
        var (toParent, turn) = (Matrix4x4.Identity, Quaternion.Identity);
        if (parent >= 0)
        {
            if (!Matrix4x4.Invert(world[parent].Matrix, out toParent))
                return; // Kość ukryta skalą zero nie ma miejsca.
            turn = Quaternion.Conjugate(world[parent].Rotation);
        }
        pose[bone] = pose[bone] with { Position = Vector3.Transform(position, toParent), Rotation = Quaternion.Normalize(turn * rotation) };
        for (var next = bone; next < pose.Length; next++)
            world[next] = FindPlace(pose, world, next);
    }

    /// <summary>Przysuwa całe ciało, gdy noga nie sięga miejsca, w którym ma stać stopa.</summary>
    public void Approach(BoneTransform[] pose, BonePlace[] world, Limb limb, BonePlace[] wanted)
    {
        // Noga, która już w grze jest prosta, nie musi sięgać dalej niż tam.
        var length = Math.Max(Vector3.Distance(wanted[limb.Upper].Position, wanted[limb.End].Position),
            (Vector3.Distance(world[limb.Upper].Position, world[limb.Lower].Position) + Vector3.Distance(world[limb.Lower].Position, world[limb.End].Position)) * 0.995f);
        var way = wanted[limb.End].Position - world[limb.Upper].Position;
        var body = limb.Upper;
        while (!IsCarrier(body))
            body = Skeleton.Bones[body].Parent;
        if (way.Length() > length && Skeleton.Bones[body].Parent >= 0)
            SetWorld(pose, world, body, world[body].Position + way * (1 - length / way.Length()), world[body].Rotation);
    }

    /// <summary>Zgina kończynę tak, żeby jej koniec trafił w cel. Kolano i łokieć zostają po tej samej stronie, po której były.</summary>
    public void Reach(BoneTransform[] pose, BonePlace[] world, Limb limb, Vector3 target, Quaternion turn)
    {
        var (from, middle, end) = (world[limb.Upper].Position, world[limb.Lower].Position, world[limb.End].Position);
        var (upper, lower) = (Vector3.Distance(from, middle), Vector3.Distance(middle, end));
        if (upper < 1e-5f || lower < 1e-5f || Vector3.Distance(from, target) < 1e-5f)
            return;
        var slack = (upper + lower) * 1e-4f;
        var distance = Math.Clamp(Vector3.Distance(from, target), Math.Abs(upper - lower) + slack, upper + lower - slack);
        var axis = Vector3.Normalize(target - from);
        var old = Vector3.Distance(from, end) < 1e-5f ? axis : Vector3.Normalize(end - from);
        var bend = middle - from - old * Vector3.Dot(middle - from, old);
        bend = Vector3.Transform(bend, FindArc(old, axis));
        bend -= axis * Vector3.Dot(bend, axis);
        // Prosta noga ugina się do przodu, a przód modelu jest po stronie -Y.
        bend = bend.Length() < upper * 1e-3f ? Vector3.Normalize(-Vector3.UnitY + axis * (Vector3.Dot(Vector3.UnitY, axis) + 1e-3f)) : Vector3.Normalize(bend);
        var along = (upper * upper - lower * lower + distance * distance) / (2 * distance);
        var knee = from + axis * along + bend * MathF.Sqrt(Math.Max(0, upper * upper - along * along));
        SetWorld(pose, world, limb.Upper, from, FindArc(Vector3.Normalize(middle - from), Vector3.Normalize(knee - from)) * world[limb.Upper].Rotation);
        var (elbow, tip) = (world[limb.Lower].Position, world[limb.End].Position);
        SetWorld(pose, world, limb.Lower, elbow, FindArc(Vector3.Normalize(tip - elbow), Vector3.Normalize(from + axis * distance - elbow)) * world[limb.Lower].Rotation);
        SetWorld(pose, world, limb.End, world[limb.End].Position, turn);
    }

    /// <summary>Ta sama poza odbita w lustrze: lewa strona robi to, co prawa.</summary>
    public BoneTransform[] Mirror(BoneTransform[] pose)
    {
        var flip = Matrix4x4.CreateScale(-1, 1, 1);
        BoneTransform[] result = [.. pose];
        var from = ToWorld(pose);
        // Obie strony ciała mają różnie ustawione osie, więc odbicie przechodzi przez pozę z siatki.
        var world = ToWorld(result);
        for (var bone = 0; bone < pose.Length; bone++)
        {
            if (_mirrors[bone] is not { } mirror)
            {
                world[bone] = FindPlace(result, world, bone);
                continue;
            }
            var place = mirror * from[FindSource(bone)].Matrix * flip;
            SetWorld(result, world, bone, place.Translation, FindTurn(place));
            // Długość kości się nie zmienia. Swoje miejsce ma tylko to, co niesie ciało, i broń.
            if (!IsCarrier(bone) && !IsWeapon[bone])
            {
                result[bone] = result[bone] with { Position = pose[bone].Position };
                for (var next = bone; next < pose.Length; next++)
                    world[next] = FindPlace(result, world, next);
            }
        }
        return result;
    }

    /// <summary>
    /// Miejsce broni w odbitej pozie. Trzymana przechodzi do drugiej dłoni, a schowana zostaje tam, gdzie wisi: pochwa i kołczan są częścią siatki ciała,
    /// której lustro nie zmienia.
    /// </summary>
    /// <param name="from">Poza przed odbiciem.</param>
    /// <param name="world">Poza po odbiciu.</param>
    /// <param name="holder">Kość, która trzyma broń przed odbiciem, albo -1.</param>
    public (Vector3 Position, Quaternion Rotation) FindMirrored(BonePlace[] from, BonePlace[] world, int weapon, int holder)
    {
        var other = holder < 0 ? -1 : _pair[holder];
        if (holder < 0 || Hands.Any(hand => hand.End == holder) && _mirrors[weapon] is null)
            return (world[weapon].Position, world[weapon].Rotation);
        var flip = Matrix4x4.CreateScale(-1, 1, 1);
        // Ręce bywają różnej długości, więc odbita broń przesuwa się razem z dłonią.
        var (item, by, bone) = Hands.Any(hand => hand.End == holder) && _mirrors[other] is { } mirror
            ? (_mirrors[weapon]!.Value * from[weapon].Matrix * flip, mirror * from[holder].Matrix * flip, other)
            : (from[weapon].Matrix, from[holder].Matrix, holder);
        if (!Matrix4x4.Invert(by, out var back))
            return (world[weapon].Position, world[weapon].Rotation);
        var place = item * back * world[bone].Matrix;
        return (place.Translation, FindTurn(place));
    }

    /// <summary>Kość, której ruch dostaje ta kość w lustrze.</summary>
    private int FindSource(int bone) => _pair[bone];

    /// <summary>Zamienia punkt względem tej kości na punkt względem jej pary, leżący po drugiej stronie ciała.</summary>
    private Matrix4x4? FindMirror(int bone)
    {
        var other = FindSource(bone);
        var plane = Matrix4x4.CreateScale(-1, 1, 1);
        if (other == bone && IsWeapon[bone])
        {
            // Broń nie ma pary, więc odbija się we własnej płaszczyźnie. Dzięki temu miecz nie leży ostrzem do tyłu, a tarcza tyłem do przodu.
            if (Weapons.FirstOrDefault(weapon => IsUnder(bone, weapon.Bone)) is not { } weapon)
                return null;
            plane = weapon.Mirror;
        }
        // To, co wisi z jednej strony i nie ma pary, na przykład sakiewka, zostaje przy swojej kości. Łańcuch w dłoni dalej zwisa w dół.
        else if (other == bone && Math.Abs(_bind[bone].Translation.X) > Size * OffCenter && !Hands.Any(hand => IsUnder(bone, hand.End)))
            return null;
        return _bind[bone] * plane * Skeleton.Bones[other].InverseBind;
    }

    public static Quaternion FindArc(Vector3 from, Vector3 to)
    {
        var dot = Vector3.Dot(from, to);
        if (dot < -0.9999f)
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, Math.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY)), MathF.PI);
        return Quaternion.Normalize(new(Vector3.Cross(from, to), 1 + dot));
    }

    private BonePlace FindPlace(BoneTransform[] pose, BonePlace[] world, int bone)
    {
        var local = pose[bone].Scale * Matrix4x4.CreateFromQuaternion(pose[bone].Rotation);
        local.Translation = pose[bone].Position;
        return Skeleton.Bones[bone].Parent is >= 0 and var parent
            ? new(local * world[parent].Matrix, Quaternion.Normalize(world[parent].Rotation * pose[bone].Rotation)) : new(local, pose[bone].Rotation);
    }

    private static Quaternion FindTurn(Matrix4x4 place) => Matrix4x4.Decompose(place, out _, out var turn, out _) ? Quaternion.Normalize(turn) : Quaternion.Identity;

    private bool Is(int bone, params string[] words) => words.Any(word => Skeleton.Bones[bone].Name.Contains(word, StringComparison.OrdinalIgnoreCase));

    private IReadOnlyList<Limb> FindLimbs(params string[] words)
    {
        var result = new List<Limb>();
        for (var bone = 0; bone < _bind.Length; bone++)
            if (!IsWeapon[bone] && Is(bone, words) && !Is(bone, "finger", "thumb") && !result.Any(limb => IsUnder(bone, limb.End)) && FindAbove(bone) is { } lower && FindAbove(lower) is { } upper && !IsCarrier(upper))
                result.Add(new(upper, lower, bone));
        return result;

        // Najbliższa nadrzędna kość, od której jest dalej niż do skrętu albo zaczepu.
        int? FindAbove(int bone)
        {
            for (var above = Skeleton.Bones[bone].Parent; above >= 0; above = Skeleton.Bones[above].Parent)
                if (Vector3.Distance(_bind[above].Translation, _bind[bone].Translation) > Size * ShortBone)
                    return above;
            return null;
        }
    }

    public bool IsUnder(int bone, int above)
    {
        for (; bone >= 0; bone = Skeleton.Bones[bone].Parent)
            if (bone == above)
                return true;
        return false;
    }

    private IEnumerable<HeldWeapon> FindWeapons(ModelContent model)
    {
        for (var bone = 0; bone < _bind.Length; bone++)
        {
            if (!IsWeapon[bone] || Skeleton.Bones[bone].Parent is >= 0 and var parent && IsWeapon[parent])
                continue;
            var points = FindPoints(model, bone);
            if (points.Count < 4)
                continue;
            var (from, to, mirror) = FindShape(points);
            yield return new(bone, Vector3.Transform(from, Skeleton.Bones[bone].InverseBind), Vector3.Transform(to, Skeleton.Bones[bone].InverseBind), mirror,
                !Hands.Any(hand => IsUnder(bone, hand.End)), !Is(bone, "shield", "arrow"));
        }
    }

    /// <summary>Punkty siatki, które idą głównie za tą kością albo za kością pod nią.</summary>
    private List<Vector3> FindPoints(ModelContent model, int bone)
    {
        var result = new List<Vector3>();
        foreach (var mesh in model.Parts.Select(part => part.Mesh).Where(mesh => mesh.Skin.Length == mesh.Vertices.Length))
            for (var i = 0; i < mesh.Vertices.Length; i++)
                if (IsUnder((int)(mesh.Skin[i].Bones & 255), bone))
                    result.Add(mesh.Vertices[i].Position);
        return result.Count == 0 ? result : [.. result.Distinct()];
    }

    /// <summary>Końce najdłuższej osi i płaszczyzna, względem której kształt jest najbardziej symetryczny.</summary>
    private static (Vector3 From, Vector3 To, Matrix4x4 Mirror) FindShape(List<Vector3> points)
    {
        var center = points.Aggregate(Vector3.Zero, (sum, point) => sum + point / points.Count);
        var axis = FindSpread(Vector3.Zero);
        var across = FindSpread(axis);
        var side = Vector3.Normalize(Vector3.Cross(axis, across));
        var places = points.Select(point => Vector3.Dot(point - center, axis)).ToArray();
        var tested = points.Where((_, index) => index % Math.Max(1, points.Count / MostPoints) == 0).ToArray();
        var mirror = new[] { side, across, axis }.Select(normal => Matrix4x4.CreateReflection(new Plane(normal, -Vector3.Dot(normal, (points.Max(point => Vector3.Dot(point, normal)) + points.Min(point => Vector3.Dot(point, normal))) / 2 * normal))))
            .MinBy(plane => tested.Average(point => Vector3.Transform(point, plane) is var other ? tested.Min(near => Vector3.Distance(near, other)) : 0));
        return (center + axis * places.Min(), center + axis * places.Max(), mirror);

        // Kierunek największej rozpiętości punktów, prostopadły do podanego.
        Vector3 FindSpread(Vector3 skipped)
        {
            var start = skipped == Vector3.Zero ? new Vector3(0.3f, 0.5f, 0.8f) : Vector3.Cross(skipped, Math.Abs(skipped.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            var found = Vector3.Normalize(start);
            for (var step = 0; step < 24; step++)
            {
                var sum = Vector3.Zero;
                foreach (var point in points)
                    sum += (point - center) * Vector3.Dot(point - center, found);
                sum -= skipped * Vector3.Dot(sum, skipped);
                if (sum.Length() < 1e-9f)
                    break;
                found = Vector3.Normalize(sum);
            }
            return found;
        }
    }
}
