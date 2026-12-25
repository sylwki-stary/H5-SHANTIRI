using System.Numerics;

namespace Shantiri.Core;

/// <summary>Kość modelu.</summary>
/// <param name="Parent">Numer kości nadrzędnej albo -1.</param>
/// <param name="Place">Początek kości w pozie z siatki.</param>
/// <param name="IsFree">Siatka z gry jej nie używa, więc jest tylko zaczepem, na przykład dla smugi broni.</param>
public sealed record ModelBone(string Name, int Parent, Vector3 Place, bool IsFree);

/// <summary>Kości modelu w miejscach, w których stoją w pozie z siatki.</summary>
public static class ModelBones
{
    /// <param name="parts">Części siatki, po których widać, które kości coś ruszają.</param>
    /// <exception cref="InvalidDataException">Kość ma skalę zero, więc nie ma swojego miejsca.</exception>
    public static IReadOnlyList<ModelBone> Find(SkeletonContent skeleton, IEnumerable<MeshPart> parts)
    {
        var used = parts.SelectMany(part => part.Skin).SelectMany(FindUsed).ToHashSet();
        return [.. skeleton.Bones.Select((bone, number) => new ModelBone(bone.Name, bone.Parent, FindPlace(bone), !used.Contains(number)))];
    }

    /// <summary>Nazwa dla człowieka. Kość, której nazwa nic nie mówi, na przykład r1, dostaje też nazwę najbliższej znanej, za którą idzie.</summary>
    public static string Describe(IReadOnlyList<ModelBone> bones, int number)
    {
        string[] all = [.. bones.Select(bone => bone.Name)];
        var name = BoneNames.Describe(all[number], all);
        for (var parent = bones[number].Parent; name == all[number] && parent >= 0; parent = bones[parent].Parent)
            if (BoneNames.Describe(all[parent], all) is var known && known != all[parent])
                return $"{name}, idzie za: {known}";
        return name;
    }

    private static Vector3 FindPlace(Bone bone) =>
        Matrix4x4.Invert(bone.InverseBind, out var place) ? place.Translation : throw new InvalidDataException($"Kość „{bone.Name}” ma skalę zero.");

    // H5-Render: docs/pseudocode/skinned-model.md §2. Przy jednej kości waga się nie liczy.
    private static IEnumerable<int> FindUsed(SkinWeights skin)
    {
        if ((skin.Normal >> 8 & 255) == 0)
            yield return (int)(skin.Bones & 255);
        else
            for (var i = 0; i < 4 && (skin.Normal >> i * 8 & 255) != 0; i++)
                if (skin.Position[i] > 0)
                    yield return (int)(skin.Bones >> i * 8 & 255);
    }
}
