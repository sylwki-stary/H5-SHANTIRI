using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Łączy kości dwóch szkieletów po nazwach i przenosi między nimi siatkę. Każdy punkt trafia tam, gdzie leży względem swoich kości, więc inna
/// wielkość modelu i inna poza, w której siatkę połączono z kośćmi, nie przeszkadzają.
/// </summary>
// To pomoc edytora, a nie zachowanie gry. Nazwy kości są umową grafików gry. H5-Render: docs/pseudocode/skinning.md
internal sealed class BoneMatch
{
    /// <summary>O tyle może się różnić długość kości, gdy pominie się wielkość całego modelu.</summary>
    private const float SameLength = 0.15f;

    /// <summary>Krótszej kości, jako części najdłuższej, się nie porównuje, bo zaokrąglenia ważą w niej za dużo.</summary>
    private const float ShortLength = 0.03f;

    /// <summary>Mniejsza różnica wielkości to zaokrąglenie.</summary>
    private const float SameScale = 0.02f;

    private readonly int[] _joints;
    private readonly Matrix4x4[] _moves;

    public BoneMatch(SkeletonContent from, SkeletonContent to)
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (number, bone) in to.Bones.Index())
            numbers.TryAdd(bone.Name, number);
        int[] own = [.. from.Bones.Select(bone => numbers.GetValueOrDefault(bone.Name, -1))];
        (_joints, _moves) = (new int[own.Length], new Matrix4x4[own.Length]);
        (Shared, Scale) = Compare(from, to, own);
        // Kość, której tu nie ma, na przykład łokieć, oddaje siatkę najbliższej nadrzędnej.
        for (var bone = 0; bone < own.Length; bone++)
        {
            var known = bone;
            while (known >= 0 && own[known] < 0)
                known = from.Bones[known].Parent;
            if (known < 0)
                known = Array.FindIndex(own, number => number >= 0);
            (_joints[bone], _moves[bone]) = known < 0 ? (0, Matrix4x4.Identity)
                : (own[known], Join(from.Bones[known].InverseBind, ExchangeAxes.Invert(to.Bones[own[known]].InverseBind), Scale));
        }
    }

    /// <summary>Ile kości ma w obu szkieletach tę samą nazwę, tę samą nadrzędną i podobną długość.</summary>
    public int Shared { get; }

    /// <summary>Ile razy kości drugiego szkieletu są dłuższe.</summary>
    public float Scale { get; }

    /// <summary>
    /// Zwykle wielkość modelu jest już w macierzach kości, jak u Chłopa i jego ulepszenia. Gdy jej tam nie ma, a kości są dłuższe, siatkę trzeba
    /// powiększyć, bo inaczej części by się rozeszły.
    /// </summary>
    private static Matrix4x4 Join(Matrix4x4 toBone, Matrix4x4 fromBone, float scale)
    {
        var known = MathF.Cbrt(Math.Abs((toBone * fromBone).GetDeterminant()));
        return known <= 1e-6f || Math.Abs(scale / known - 1) < SameScale ? toBone * fromBone : toBone * Matrix4x4.CreateScale(scale / known) * fromBone;
    }

    /// <returns>Liczba wspólnych kości i to, ile razy ten szkielet jest większy od tamtego.</returns>
    private static (int Shared, float Scale) Compare(SkeletonContent from, SkeletonContent to, int[] own)
    {
        var known = new HashSet<string>(own.Where(number => number >= 0).Select(number => to.Bones[number].Name), StringComparer.Ordinal);
        (float From, float To)[] lengths = [.. own.Index().Where(bone => bone.Item >= 0 && FindParent(from, bone.Index) == FindParent(to, bone.Item)).Select(bone => (GetLength(from, bone.Index), GetLength(to, bone.Item)))];
        if (lengths.Length == 0)
            return (0, 1);
        var (longestFrom, longestTo) = (lengths.Max(length => length.From) * ShortLength, lengths.Max(length => length.To) * ShortLength);
        float[] scales = [.. lengths.Where(length => length.From > longestFrom && length.To > longestTo).Select(length => length.To / length.From).Order()];
        var scale = scales.Length == 0 ? 1 : scales[scales.Length / 2];
        return (lengths.Count(length => Math.Abs(length.From * scale - length.To) <= Math.Max(longestTo, SameLength * length.To)), scale);

        // Dodatkowa kość pośrodku, na przykład kolano, nie zmienia tego, do czego należy następna.
        string? FindParent(SkeletonContent skeleton, int bone)
        {
            do
                bone = skeleton.Bones[bone].Parent;
            while (bone >= 0 && !known.Contains(skeleton.Bones[bone].Name));
            return bone < 0 ? null : skeleton.Bones[bone].Name;
        }

        float GetLength(SkeletonContent skeleton, int bone)
        {
            var parent = skeleton.Bones[bone].Parent;
            while (parent >= 0 && !known.Contains(skeleton.Bones[parent].Name))
                parent = skeleton.Bones[parent].Parent;
            return parent < 0 ? 0 : Vector3.Distance(GetPlace(skeleton.Bones[bone]), GetPlace(skeleton.Bones[parent]));
        }

        static Vector3 GetPlace(Bone bone) => ExchangeAxes.Invert(bone.InverseBind).Translation;
    }

    public ImportedVertex Move(ImportedVertex vertex)
    {
        if (vertex.Skin.Length == 0)
            return vertex;
        var move = new Matrix4x4();
        foreach (var (joint, weight) in vertex.Skin)
            move += _moves[joint] * weight;
        var normal = Vector3.TransformNormal(vertex.Normal, move);
        return vertex with
        {
            Position = Vector3.Transform(vertex.Position, move) / Math.Max(1e-3f, move.M44), // Suma wag może się różnić od jedności o zaokrąglenie.
            Normal = normal.LengthSquared() > 1e-16f ? Vector3.Normalize(normal) : vertex.Normal,
            Skin = [.. vertex.Skin.GroupBy(influence => _joints[influence.Joint], influence => influence.Weight).Select(bone => new GltfInfluence(bone.Key, bone.Sum())).OrderByDescending(bone => bone.Weight)],
        };
    }

    public ReadyPart Move(ReadyPart part) => part with { Meshes = [.. part.Meshes.Select(mesh => mesh with { Vertices = [.. mesh.Vertices.Select(Move)] })] };
}
