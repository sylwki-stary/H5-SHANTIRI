using System.Numerics;
using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Jak kość różni się w ustawionej pozie od tego, co robi w tej chwili ruch.</summary>
/// <param name="Bone">Nazwa kości.</param>
public sealed record PosedBone(string Bone)
{
    // Obrót we własnym układzie kości, jako kwaternion.
    public float TurnX { get; init; }
    public float TurnY { get; init; }
    public float TurnZ { get; init; }
    public float TurnW { get; init; } = 1;

    // Przesunięcie w układzie modelu.
    public float MoveX { get; init; }
    public float MoveY { get; init; }
    public float MoveZ { get; init; }

    [JsonIgnore]
    public Quaternion Turn
    {
        get => Quaternion.Normalize(new(TurnX, TurnY, TurnZ, TurnW));
        init => (TurnX, TurnY, TurnZ, TurnW) = (value.X, value.Y, value.Z, value.W);
    }

    [JsonIgnore]
    public Vector3 Move
    {
        get => new(MoveX, MoveY, MoveZ);
        init => (MoveX, MoveY, MoveZ) = (value.X, value.Y, value.Z);
    }

    /// <summary>Kość jest w tej pozie dokładnie tak, jak prowadzi ją ruch.</summary>
    [JsonIgnore]
    public bool IsEmpty => Move == default && Math.Abs(Turn.W) > 0.999999f;
}

/// <summary>Poza ustawiona ręcznie w jednej chwili ruchu, czyli klatka kluczowa.</summary>
/// <param name="Time">Chwila złożonego ruchu, zanim zmieni się jego tempo. Poza trzyma się więc ruchu, a nie zegara.</param>
/// <param name="Bones">Ustawione kości. Poza bez żadnej przywraca w tej chwili cały ruch z gry.</param>
public sealed record MovePose(float Time, IReadOnlyList<PosedBone> Bones)
{
    /// <summary>Tak blisko siebie dwie pozy byłyby jedną chwilą.</summary>
    public const float Nearest = 0.015f;

    public const float ShortestBlend = 0.02f;

    /// <summary>Ile sekund ruch przechodzi do pierwszej pozy i wychodzi z ostatniej.</summary>
    // Założenie: tyle wystarcza, żeby ruch był płynny. Gra nie ma takiego przejścia, dostaje gotowy klip.
    public float Blend { get; init; } = 0.25f;

    /// <summary>Pierwsza poza obowiązuje już od początku ruchu, a ostatnia aż do końca.</summary>
    public bool Holds { get; init; }

    public MovePose Set(PosedBone bone) => this with { Bones = [.. Bones.Where(known => known.Bone != bone.Bone), bone] };

    public bool Equals(MovePose? other) => other is not null && (Time, Blend, Holds) == (other.Time, other.Blend, other.Holds) && Bones.SequenceEqual(other.Bones);

    public override int GetHashCode() => HashCode.Combine(Time, Blend, Holds, Bones.Count);
}

/// <summary>Zmiana jednej kości w wybranej chwili.</summary>
/// <param name="Share">Na ile o miejscu kości decyduje ustawiona poza, od zera do jedności.</param>
public readonly record struct BoneOffset(Quaternion Turn, Vector3 Move, float Share)
{
    public static BoneOffset None { get; } = new(Quaternion.Identity, default, 0);
}

/// <summary>
/// Łączy ustawione pozy z ruchem. Każda kość idzie płynnie od pozy do pozy, w których ją ustawiono, a przed pierwszą i za ostatnią wraca do ruchu z gry.
/// </summary>
// To pomoc edytora, a nie zachowanie gry: gra dostaje gotowy klip.
public sealed class PoseTrack
{
    private readonly record struct Key(float Time, BoneOffset Offset, float Blend, bool Holds);

    private readonly float _duration;
    private readonly bool _isLooped;
    private readonly Dictionary<string, Key[]> _keys;

    /// <param name="duration">Długość złożonego ruchu. Pozy spoza niego czekają, aż ruch znowu je obejmie.</param>
    /// <param name="isLooped">Ruch się powtarza, więc jego koniec musi pasować do początku.</param>
    public PoseTrack(IReadOnlyList<MovePose> poses, float duration, bool isLooped)
    {
        (_duration, _isLooped) = (duration, isLooped);
        MovePose[] used = [.. poses.Where(pose => pose.Time >= 0 && pose.Time <= duration).OrderBy(pose => pose.Time)];
        _keys = used.SelectMany(pose => pose.Bones).Select(bone => bone.Bone).Distinct().ToDictionary(name => name, name => (Key[])
        [
            .. from pose in used
               let bone = pose.Bones.FirstOrDefault(bone => bone.Bone == name)
               where bone is not null || pose.Bones.Count == 0
               select new Key(pose.Time, bone is null or { IsEmpty: true } ? BoneOffset.None : new(bone.Turn, bone.Move, 1), Math.Max(MovePose.ShortestBlend, pose.Blend), pose.Holds),
        ]);
    }

    /// <summary>Kości, które mają jakąś pozę.</summary>
    public IReadOnlyCollection<string> Bones => _keys.Keys;

    /// <summary>Animacje, które gra powtarza, dopóki jednostka czeka albo idzie.</summary>
    // H5-Render: docs/pseudocode/animation.md (kolejka klipów)
    public static bool IsLooped(string names) => names.Split(", ").Any(name => name.StartsWith("idle", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("move", StringComparison.OrdinalIgnoreCase) && !name.Contains("start", StringComparison.OrdinalIgnoreCase) && !name.Contains("end", StringComparison.OrdinalIgnoreCase));

    public BoneOffset Find(string bone, float time)
    {
        if (!_keys.TryGetValue(bone, out var keys))
            return BoneOffset.None;
        var after = Array.FindIndex(keys, key => key.Time > time);
        Key? before = after == 0 ? null : keys[after < 0 ? ^1 : after - 1];
        Key? next = after < 0 ? null : keys[after];
        if (before is { } one && next is { } other)
            return Mix(one.Offset, other.Offset, (time - one.Time) / (other.Time - one.Time));
        if (!_isLooped)
            return before is { } last ? Leave(last, time - last.Time, _duration - last.Time) : Leave(next!.Value, next.Value.Time - time, next.Value.Time);

        // Za ostatnią pozą powtarzanego ruchu jest znowu pierwsza.
        var from = before ?? keys[^1] with { Time = keys[^1].Time - _duration };
        var to = next ?? keys[0] with { Time = keys[0].Time + _duration };
        var gap = to.Time - from.Time;
        if (gap <= 0)
            return from.Offset; // Jedna poza na początku, a druga na końcu to ta sama chwila.
        if (from.Holds || to.Holds)
            return Mix(from.Offset, to.Offset, (time - from.Time) / gap);
        return time - from.Time < gap / 2 ? Leave(from, time - from.Time, gap / 2) : Leave(to, to.Time - time, gap / 2);
    }

    /// <summary>Poza w tej chwili, złożona z sąsiednich. Dołożona do ruchu niczego w nim nie zmienia.</summary>
    public MovePose Read(float time) => new(time, [.. _keys.Keys.Select(bone => (Bone: bone, Offset: Find(bone, time))).Where(bone => bone.Offset.Share > 0)
        .Select(bone => new PosedBone(bone.Bone) { Turn = bone.Offset.Turn, Move = bone.Offset.Move })]);

    /// <summary>Wyjście z pozy albo, licząc wstecz, wejście w nią.</summary>
    /// <param name="room">Ile czasu jest do brzegu ruchu. Do niego ruch musi wrócić do tego z gry, bo tam łączy się z sąsiednimi.</param>
    private static BoneOffset Leave(Key key, float passed, float room) =>
        key.Holds ? key.Offset : Math.Min(key.Blend, room) is var blend && passed >= blend ? passed > 0 ? BoneOffset.None : key.Offset : Mix(key.Offset, BoneOffset.None, passed / blend);

    private static BoneOffset Mix(BoneOffset from, BoneOffset to, float part)
    {
        part = part * part * (3 - 2 * part);
        return new(Quaternion.Slerp(from.Turn, to.Turn, part), Vector3.Lerp(from.Move, to.Move, part), from.Share + (to.Share - from.Share) * part);
    }
}
