using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Proponuje podział modelu na miejsca. Trójkąt trafia tam, gdzie kości, z którymi porusza się najmocniej. Osobna siatka, na przykład broń, jest
/// miejscem w całości.
/// </summary>
// To nie jest odtworzenie silnika: gra nie zna podziału na części ciała. Nazwy kości są umową grafików gry, więc użytkownik może poprawić wynik.
internal static class CutPlanner
{
    public const string Torso = "torso", Head = "head", LeftArm = "arm-left", RightArm = "arm-right", Legs = "legs", Wings = "wings", Tail = "tail";

    private static readonly (string Id, string Name)[] Body =
    [
        (Head, "Głowa"), (Torso, "Tułów"), (LeftArm, "Lewa ręka"), (RightArm, "Prawa ręka"), (Legs, "Nogi"), (Wings, "Skrzydła"), (Tail, "Ogon"),
    ];

    // Początki słów, bo w nazwach z gry bywają skróty, na przykład L_Thig u Chłopa.
    private static readonly (string Slot, string[] Words)[] BoneWords =
    [
        (Wings, ["wing"]), (Tail, ["tail"]), (Head, ["head", "neck", "jaw", "skull", "hair", "beard"]), (Legs, ["thig", "leg", "knee", "calf", "shin", "foot", "ankle", "toe"]),
        (LeftArm, ["clavic", "shoulder", "arm", "elbow", "hand", "wrist", "palm", "finger", "thumb"]),
    ];

    /// <summary>Kawałek siatki, który w takiej części należy do jednego miejsca, trafia do niego cały, na przykład sakiewka u pasa.</summary>
    private const float WholeShare = 0.7f;

    /// <summary>Siatka, w której każde inne miejsce ma mniejszy udział, zostaje w całości.</summary>
    private const float SmallShare = 0.05f;

    public static (KitSlot[] Slots, byte[] Cut) Plan(ExchangeSource source, KitMesh mesh)
    {
        var bones = FindBoneSlots(source.Skeleton);
        var body = new string[mesh.Count];
        for (var triangle = 0; triangle < mesh.Count; triangle++)
            body[triangle] = mesh.GetWeights(triangle).GroupBy(weight => bones[weight.Bone], weight => weight.Weight).MaxBy(group => group.Sum())?.Key ?? Torso;
        var meshes = source.Parts.Index().GroupBy(part => part.Item.Mesh, part => part.Index).ToArray();
        var weapons = meshes.Length > 1 ? JoinWeapons(source, mesh, body) : [];
        Settle(mesh, body);

        var names = new UniqueNames();
        var whole = new Dictionary<int, KitSlot>();
        foreach (var (group, triangles) in meshes.Select(group => (group, Enumerable.Range(0, mesh.Count).Where(triangle => group.Contains(mesh.PartOf[triangle])).ToArray())))
            if (weapons.Contains(group.Key) || meshes.Length > 1 && triangles.GroupBy(triangle => body[triangle]).Count(slot => slot.Count() >= SmallShare * triangles.Length) < 2)
                whole.Add(group.Key, new(GetId(group.Key), names.Add(DescribeMesh(source.Parts[group.First()].Name)), IsWhole: true));

        KitSlot[] slots =
        [
            .. Body.Where(slot => Enumerable.Range(0, mesh.Count).Any(triangle => !whole.ContainsKey(source.Parts[mesh.PartOf[triangle]].Mesh) && body[triangle] == slot.Id))
                .Select(slot => new KitSlot(slot.Id, slot.Name)),
            .. whole.Values,
        ];
        return (slots, [.. Enumerable.Range(0, mesh.Count).Select(triangle =>
            (byte)Array.FindIndex(slots, slot => slot.Id == (whole.TryGetValue(source.Parts[mesh.PartOf[triangle]].Mesh, out var own) ? own.Id : body[triangle])))]);
    }

    /// <summary>Do osobnej siatki broni dokłada to, co w innych siatkach rusza się razem z nią, na przykład owijki na drzewcu.</summary>
    /// <returns>Numery siatek broni.</returns>
    private static HashSet<int> JoinWeapons(ExchangeSource source, KitMesh mesh, string[] slots)
    {
        int[] bones = [.. Enumerable.Range(0, mesh.Count).Select(triangle => mesh.GetWeights(triangle).GroupBy(weight => weight.Bone, weight => weight.Weight).MaxBy(group => group.Sum())?.Key ?? -1)];
        var weapons = new Dictionary<int, int>();
        foreach (var triangles in Enumerable.Range(0, mesh.Count).GroupBy(mesh.GetMesh))
            if (triangles.CountBy(triangle => bones[triangle]).MaxBy(bone => bone.Value) is { Key: >= 0 } main && main.Value > (1 - SmallShare) * triangles.Count()
                && BoneNames.IsWeapon(source.Skeleton!.Bones[main.Key].Name))
                weapons.TryAdd(main.Key, triangles.Key);
        for (var triangle = 0; triangle < mesh.Count; triangle++)
            if (weapons.TryGetValue(bones[triangle], out var weapon))
                slots[triangle] = GetId(weapon);
        return [.. weapons.Values];
    }

    /// <summary>Znacznik miejsca, które jest osobną siatką.</summary>
    private static string GetId(int mesh) => $"mesh-{mesh}";

    /// <summary>Miejsce każdej kości. Kość o nieznanej nazwie idzie tam, gdzie nadrzędna.</summary>
    public static string[] FindBoneSlots(SkeletonContent? skeleton)
    {
        var slots = new List<string>();
        foreach (var bone in skeleton?.Bones ?? [])
        {
            var found = BoneWords.FirstOrDefault(entry => entry.Words.Any(word => bone.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).Slot;
            // Model patrzy w stronę -Y, więc jego lewa strona ma dodatnie X. Zbroja (armor) to nie ręka.
            if (found == LeftArm)
                found = bone.Name.Contains("armor", StringComparison.OrdinalIgnoreCase) || bone.Name.Contains("armour", StringComparison.OrdinalIgnoreCase) ? null
                    : ExchangeAxes.Invert(bone.InverseBind).Translation.X >= 0 ? LeftArm : RightArm;
            slots.Add(found ?? (bone.Parent >= 0 ? slots[bone.Parent] : Torso));
        }
        return [.. slots];
    }

    /// <summary>Poprawia pierwszy podział: osobne kawałki siatki trafiają w całości do jednego miejsca, a linie są gładkie.</summary>
    public static void Settle(KitMesh mesh, string[] slots)
    {
        foreach (var island in mesh.FindIslands((_, _) => true))
            if (island.GroupBy(triangle => slots[triangle]).MaxBy(group => group.Count()) is { } main && main.Count() >= WholeShare * island.Count)
                if (main.Count() == island.Count || island.Count < mesh.Count / 4)
                    foreach (var triangle in island)
                        slots[triangle] = main.Key;
        Smooth(mesh, slots);
    }

    /// <summary>Wygładza linie: trójkąt otoczony innym miejscem przechodzi do niego, a oderwany skrawek do sąsiada.</summary>
    private static void Smooth(KitMesh mesh, string[] slots)
    {
        const int rounds = 4;
        for (var round = 0; round < rounds; round++)
            for (var triangle = 0; triangle < mesh.Count; triangle++)
                if (mesh.Neighbors[triangle].Where(other => slots[other] != slots[triangle]).GroupBy(other => slots[other]).FirstOrDefault(group => group.Count() >= 2) is { } around)
                    slots[triangle] = around.Key;
        // Liczy każdą siatkę osobno, bo gęsta kolczuga na tułowiu nie robi skrawka z tułowia pod nią.
        var counts = slots.Index().CountBy(slot => (mesh.GetMesh(slot.Index), slot.Item)).ToDictionary();
        foreach (var piece in mesh.FindIslands((a, b) => slots[a] == slots[b]))
            if (piece.Count * 10 < counts[(mesh.GetMesh(piece[0]), slots[piece[0]])]
                && piece.SelectMany(triangle => mesh.Neighbors[triangle]).Where(other => slots[other] != slots[piece[0]]).GroupBy(other => slots[other]).MaxBy(group => group.Count()) is { } nearest)
            {
                counts[(mesh.GetMesh(piece[0]), slots[piece[0]])] -= piece.Count;
                counts[(mesh.GetMesh(piece[0]), nearest.Key)] += piece.Count;
                foreach (var triangle in piece)
                    slots[triangle] = nearest.Key;
            }
    }

    private static string DescribeMesh(string name)
    {
        if (name.Contains("shield", StringComparison.OrdinalIgnoreCase))
            return "Tarcza";
        if (BoneNames.WeaponWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            return "Broń";
        // Maya dodaje to słowo do nazwy każdej siatki.
        return name.EndsWith("Shape", StringComparison.Ordinal) && name.Length > 5 ? name[..^5] : name;
    }
}
