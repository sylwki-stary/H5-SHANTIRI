using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Podłącza dodatek do kości według <see cref="KitMotion"/> i odbija go na drugą stronę ciała. Gra dostaje potem zwykłą siatkę z wagami, takimi
/// samymi jak z Blendera.
/// </summary>
/// <param name="skins">Kości każdego wierzchołka trójkątów ciała, w tej samej kolejności co w <paramref name="body"/>.</param>
internal sealed class PartRig(BodySurface body, IReadOnlyList<GltfInfluence[]> skins, SkeletonContent? skeleton)
{
    // H5-Render: docs/pseudocode/skinning.md. Wierzchołek ma w grze najwyżej cztery kości.
    private const int MaxBones = 4;

    private readonly string[] _names = [.. skeleton?.Bones.Select(bone => bone.Name) ?? []];

    public ReadyPart Bind(ReadyPart part, KitMotion motion)
    {
        if (_names.Length == 0 || motion.Kind == KitMotionKind.File)
            return part;
        if (motion.Kind == KitMotionKind.Body)
            return Change(part, vertex => vertex with { Skin = FindBodySkin(vertex.Position) });
        var bone = Array.IndexOf(_names, motion.Bone);
        if (bone < 0)
            throw new InvalidDataException($"Szkielet jednostki nie ma kości „{motion.Bone}”. Wybierz dla tej części inną.");
        GltfInfluence[] skin = [new(bone, 1)];
        return Change(part, vertex => vertex with { Skin = skin });
    }

    private GltfInfluence[] FindBodySkin(Vector3 place)
    {
        var (triangle, share) = body.FindNearest(place);
        var found = Enumerable.Range(0, 3).SelectMany(corner => skins[triangle * 3 + corner].Select(influence => influence with { Weight = influence.Weight * share[corner] }))
            .GroupBy(influence => influence.Joint, influence => influence.Weight).Select(bone => new GltfInfluence(bone.Key, bone.Sum()))
            .Where(influence => influence.Weight > 1e-3f).OrderByDescending(influence => influence.Weight).Take(MaxBones).ToArray();
        var sum = found.Sum(influence => influence.Weight);
        return [.. found.Select(influence => influence with { Weight = influence.Weight / sum })];
    }

    /// <summary>Środek tej części ciała, którą rusza kość. Kość, która ciałem nie rusza, ma tylko swój początek.</summary>
    public Vector3 FindPlace(string bone)
    {
        var joint = Array.IndexOf(_names, bone);
        if (joint < 0)
            throw new InvalidDataException($"Szkielet jednostki nie ma kości „{bone}”.");
        var (sum, total) = (Vector3.Zero, 0f);
        foreach (var (corner, skin) in skins.Index())
            foreach (var influence in skin.Where(influence => influence.Joint == joint))
                (sum, total) = (sum + body.GetCorner(corner) * influence.Weight, total + influence.Weight);
        return total > 0 ? sum / total : ExchangeAxes.Invert(skeleton!.Bones[joint].InverseBind).Translation;
    }

    /// <summary>Odbija część względem środka ciała i zamienia kości lewe z prawymi.</summary>
    public ReadyPart Mirror(ReadyPart part)
    {
        var middle = FindMiddle();
        int[] pairs = [.. _names.Select(name => Array.IndexOf(_names, BoneSides.FindPair(name, _names)))];
        var mirrored = Change(part, vertex => vertex with
        {
            Position = vertex.Position with { X = 2 * middle - vertex.Position.X },
            Normal = vertex.Normal with { X = -vertex.Normal.X },
            Skin = [.. vertex.Skin.Select(influence => influence with { Joint = pairs[influence.Joint] })],
        });
        // Odbity trójkąt ma wierzchołki w odwrotnej kolejności, więc bez zamiany byłby odwrócony tyłem.
        return mirrored with { Pivot = part.Pivot is { } pivot ? pivot with { X = 2 * middle - pivot.X } : null, Meshes = [.. mirrored.Meshes.Select(mesh => mesh with { Indices = [.. mesh.Indices.Chunk(3).SelectMany(corners => new[] { corners[0], corners[2], corners[1] })] })] };
    }

    /// <summary>Płaszczyzna między parami kości. Model zwykle stoi w zerze, ale nie musi.</summary>
    private float FindMiddle()
    {
        var places = _names.Index().Where(bone => BoneSides.FindPair(bone.Item, _names) != bone.Item)
            .Select(bone => ExchangeAxes.Invert(skeleton!.Bones[bone.Index].InverseBind).Translation.X).ToArray();
        return places.Length == 0 ? 0 : places.Average();
    }

    private static ReadyPart Change(ReadyPart part, Func<ImportedVertex, ImportedVertex> change) =>
        part with { Meshes = [.. part.Meshes.Select(mesh => mesh with { Vertices = [.. mesh.Vertices.Select(change)] })] };

    /// <summary>Grupa według kości, które ruszają dodatkiem najmocniej, i miejsca, w którym leży.</summary>
    // Tak jak w CutPlanner, nazwy kości są umową grafików gry, więc użytkownik może zmienić wynik.
    public string GuessGroup(ReadyPart part)
    {
        var vertices = part.Meshes.SelectMany(mesh => mesh.Vertices).ToArray();
        if (_names.Length == 0 || vertices.Length == 0)
            return KitGroup.Other;
        var slots = CutPlanner.FindBoneSlots(skeleton);
        var weights = vertices.SelectMany(vertex => vertex.Skin).GroupBy(influence => FindGroup(influence.Joint), influence => influence.Weight).ToDictionary(group => group.Key, group => group.Sum());
        if (weights.Count == 0)
            return KitGroup.Other;
        var main = weights.MaxBy(group => group.Value).Key;
        if (main != KitGroup.Torso)
            return main;
        var (min, max) = (vertices.Min(vertex => vertex.Position.Z), vertices.Max(vertex => vertex.Position.Z));
        const float flat = 0.12f, behind = 0.85f;
        // Przód modelu patrzy w stronę ujemnych Y.
        if (vertices.Count(vertex => vertex.Position.Y > body.Center.Y) >= behind * vertices.Length)
            return KitGroup.Back;
        return max - min < flat * body.Size && (min + max) / 2 < body.Center.Z + flat * body.Size ? KitGroup.Belt : KitGroup.Torso;

        string FindGroup(int bone) => slots[bone] switch
        {
            CutPlanner.Head => KitGroup.Head,
            CutPlanner.Legs => KitGroup.Legs,
            CutPlanner.LeftArm or CutPlanner.RightArm => _names[bone].Contains("clavic", StringComparison.OrdinalIgnoreCase) || _names[bone].Contains("shoulder", StringComparison.OrdinalIgnoreCase)
                ? KitGroup.Shoulders : KitGroup.Arms,
            CutPlanner.Wings or CutPlanner.Tail => KitGroup.Back,
            _ => KitGroup.Torso,
        };
    }
}
