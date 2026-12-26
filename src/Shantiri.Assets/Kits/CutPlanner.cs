using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Proponuje podział modelu na miejsca. Trójkąt trafia tam, gdzie kości, z którymi porusza się najmocniej. Osobna siatka jest
/// miejscem w całości, tak samo broń i tarcza, które mają własną kość.
/// </summary>
// To nie jest odtworzenie silnika: gra nie zna podziału na części ciała. Nazwy kości są umową grafików gry, więc użytkownik może poprawić wynik.
internal static class CutPlanner
{
    public const string Torso = "torso", Head = "head", LeftArm = "arm-left", RightArm = "arm-right", Legs = "legs", Wings = "wings", Tail = "tail",
        Weapon = "weapon", Shield = "shield";

    private static readonly (string Id, string Name)[] Body =
    [
        (Head, "Głowa"), (Torso, "Tułów"), (LeftArm, "Lewa ręka"), (RightArm, "Prawa ręka"), (Legs, "Nogi"), (Wings, "Skrzydła"), (Tail, "Ogon"),
    ];

    private static readonly (string Id, string Name)[] Held = [(Weapon, "Broń"), (Shield, "Tarcza")];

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

    /// <summary>Tyle spódnicy tuniki rusza się co najmniej z tułowiem.</summary>
    private const float SkirtShare = 0.3f;

    /// <summary>O tyle mocniej z nogami rusza się to, co jest pod spódnicą, i ma na jej wysokości taką część jej powierzchni. Spodnie nic pod sobą nie mają.</summary>
    private const float ClearShare = 0.1f, LegsShare = 0.5f;

    /// <summary>Szew albo lamówka spódnicy ma najwyżej taką część jej powierzchni i leży tak blisko niej, licząc w wielkościach modelu.</summary>
    private const float TrimShare = 0.25f, TrimDistance = 0.012f;

    public static (KitSlot[] Slots, byte[] Cut) Plan(ExchangeSource source, KitMesh mesh)
    {
        var bones = FindBoneSlots(source.Skeleton);
        var body = new string[mesh.Count];
        Parallel.For(0, mesh.Count, triangle =>
            body[triangle] = mesh.GetWeights(triangle).GroupBy(weight => bones[weight.Bone], weight => weight.Weight).MaxBy(group => group.Sum())?.Key ?? Torso);
        var meshes = source.Parts.Index().GroupBy(part => part.Item.Mesh, part => part.Index).ToArray();
        var weapons = JoinWeapons(source, mesh, body, meshes.Length > 1);
        Settle(mesh, body);

        var names = new UniqueNames();
        var whole = new Dictionary<int, KitSlot>();
        foreach (var (group, triangles) in meshes.Select(group => (group, Enumerable.Range(0, mesh.Count).Where(triangle => group.Contains(mesh.PartOf[triangle])).ToArray())))
            if (weapons.Contains(group.Key) || meshes.Length > 1 && triangles.GroupBy(triangle => body[triangle]).Count(slot => slot.Count() >= SmallShare * triangles.Length) < 2)
                whole.Add(group.Key, new(GetId(group.Key), names.Add(DescribeMesh(source.Parts[group.First()].Name)), IsWhole: true));

        var used = Enumerable.Range(0, mesh.Count).Where(triangle => !whole.ContainsKey(mesh.GetMesh(triangle))).ToLookup(triangle => body[triangle]);
        KitSlot[] slots =
        [
            .. Body.Where(slot => used.Contains(slot.Id)).Select(slot => new KitSlot(slot.Id, slot.Name)),
            // Broń zwykle nie styka się z ciałem, więc nie ma krawędzi cięcia, choć leży w jego siatce.
            .. Held.Where(slot => used.Contains(slot.Id)).Select(slot =>
                new KitSlot(slot.Id, names.Add(slot.Name), IsWhole: used[slot.Id].All(triangle => mesh.Neighbors[triangle].All(other => body[other] == slot.Id)))),
            .. whole.Values,
        ];
        return (slots, [.. Enumerable.Range(0, mesh.Count).Select(triangle =>
            (byte)Array.FindIndex(slots, slot => slot.Id == (whole.TryGetValue(source.Parts[mesh.PartOf[triangle]].Mesh, out var own) ? own.Id : body[triangle])))]);
    }

    /// <summary>
    /// Oddziela od ciała to, co rusza się z kością broni albo tarczy. Gdy ta broń ma osobną siatkę, trafia tam też to, co należy do niej w innych
    /// siatkach, na przykład owijki na drzewcu.
    /// </summary>
    /// <param name="hasMeshes">Model ma kilka siatek, więc broń może być jedną z nich.</param>
    /// <returns>Numery siatek broni.</returns>
    private static HashSet<int> JoinWeapons(ExchangeSource source, KitMesh mesh, string[] slots, bool hasMeshes)
    {
        var held = FindHeld(source.Skeleton);
        int[] bones = [.. ParallelEnumerable.Range(0, mesh.Count).AsOrdered().Select(triangle => mesh.GetWeights(triangle).GroupBy(weight => weight.Bone, weight => weight.Weight).MaxBy(group => group.Sum())?.Key ?? -1)];
        var weapons = new Dictionary<int, int>();
        foreach (var triangles in hasMeshes ? Enumerable.Range(0, mesh.Count).GroupBy(mesh.GetMesh) : [])
            if (triangles.CountBy(triangle => bones[triangle]).MaxBy(bone => bone.Value) is { Key: >= 0 } main && main.Value > (1 - SmallShare) * triangles.Count()
                && BoneNames.IsWeapon(source.Skeleton!.Bones[main.Key].Name))
                weapons.TryAdd(held[main.Key], triangles.Key);
        for (var triangle = 0; triangle < mesh.Count; triangle++)
            if (bones[triangle] >= 0 && held[bones[triangle]] is >= 0 and var bone)
                slots[triangle] = weapons.TryGetValue(bone, out var weapon) ? GetId(weapon)
                    : source.Skeleton!.Bones[bone].Name.Contains("shield", StringComparison.OrdinalIgnoreCase) ? Shield : Weapon;
        return [.. weapons.Values];
    }

    /// <summary>Dla każdej kości numer kości broni albo tarczy, z którą się rusza, czyli jej samej albo nadrzędnej. Kości ciała mają -1.</summary>
    private static int[] FindHeld(SkeletonContent? skeleton)
    {
        var held = new List<int>();
        foreach (var bone in skeleton?.Bones ?? [])
            held.Add(BoneNames.IsWeapon(bone.Name) ? held.Count
                : bone.Parent < 0 || BoneWords.Any(entry => entry.Words.Any(word => bone.Name.Contains(word, StringComparison.OrdinalIgnoreCase))) ? -1 : held[bone.Parent]);
        return [.. held];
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
        var islands = mesh.FindIslands((_, _) => true);
        JoinSkirts(mesh, slots, islands);
        foreach (var island in islands)
            if (island.GroupBy(triangle => slots[triangle]).MaxBy(group => group.Count()) is { } main && main.Count() >= WholeShare * island.Count)
                if (main.Count() == island.Count || island.Count < mesh.Count / 4)
                    foreach (var triangle in island)
                        slots[triangle] = main.Key;
        Smooth(mesh, slots);
    }

    /// <summary>
    /// Daje tułowiowi całą spódnicę tuniki, razem z podszewką, szwami i lamówką. Rusza się ona po części z udami, więc podział według kości przecina ją
    /// w połowie. Dotyczy tylko spódnicy, która jest osobnym kawałkiem siatki i ma pod sobą nogi.
    /// </summary>
    private static void JoinSkirts(KitMesh mesh, string[] slots, List<List<int>> islands)
    {
        float[] areas = [.. Enumerable.Range(0, mesh.Count).Select(mesh.GetArea)];
        var pieces = islands.Where(island => island.All(triangle => slots[triangle] is Torso or Legs)).Select(island =>
        {
            var (area, legs) = (island.Sum(triangle => areas[triangle]), island.Where(triangle => slots[triangle] == Legs).Sum(triangle => areas[triangle]));
            return (Triangles: island, Area: area, Legs: area > 0 ? legs / area : 0);
        }).Where(piece => piece.Legs > 0).ToArray();
        var skirts = pieces.Where(piece =>
        {
            if (piece.Legs <= 1 - WholeShare || piece.Legs > 1 - SkirtShare)
                return false;
            var (low, high) = (piece.Triangles.Min(triangle => mesh.GetCenter(triangle).Z), piece.Triangles.Max(triangle => mesh.GetCenter(triangle).Z));
            return pieces.Where(other => other.Legs > piece.Legs + ClearShare).SelectMany(other => other.Triangles).Where(triangle => mesh.GetCenter(triangle).Z >= low && mesh.GetCenter(triangle).Z <= high)
                .Sum(triangle => areas[triangle]) >= LegsShare * piece.Legs * piece.Area;
        }).ToArray();
        if (skirts.Length == 0)
            return;

        var chosen = skirts.Select(piece => piece.Triangles).ToHashSet();
        var trims = pieces.Where(piece => !chosen.Contains(piece.Triangles)).ToLookup(piece => piece.Area <= TrimShare * skirts.Max(skirt => skirt.Area), piece => piece.Triangles);
        var (skirt, below) = (CreateSurface(chosen), CreateSurface(trims[false]));
        chosen.UnionWith(trims[true].ToArray().AsParallel().Where(island =>
        {
            Vector3[] places = [.. island.SelectMany(triangle => Enumerable.Range(triangle * 3, 3)).Select(corner => mesh.Corners[corner]).Distinct().Select(place => mesh.Places[place])];
            return places.All(place => skirt.GetDistance(place) <= TrimDistance * mesh.Size) && places.Average(skirt.GetDistance) <= places.Average(below.GetDistance);
        }));
        foreach (var triangle in chosen.SelectMany(island => island))
            slots[triangle] = Torso;

        BodySurface CreateSurface(IEnumerable<List<int>> solids) =>
            new([.. solids.SelectMany(island => island).SelectMany(triangle => Enumerable.Range(triangle * 3, 3)).Select(corner => (mesh.Places[mesh.Corners[corner]], Vector3.UnitZ))]);
    }

    /// <summary>Wygładza linie: trójkąt otoczony innym miejscem przechodzi do niego, a oderwany skrawek do sąsiada.</summary>
    private static void Smooth(KitMesh mesh, string[] slots)
    {
        const int rounds = 4;
        for (var round = 0; round < rounds; round++)
            for (var triangle = 0; triangle < mesh.Count; triangle++)
                if (HasOthers(triangle) && mesh.Neighbors[triangle].Where(other => slots[other] != slots[triangle]).GroupBy(other => slots[other]).FirstOrDefault(group => group.Count() >= 2) is { } around)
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

        // Prawie każdy trójkąt leży w środku swojego miejsca, więc grupowanie sąsiadów byłoby zbędną pracą.
        bool HasOthers(int triangle)
        {
            foreach (var other in mesh.Neighbors[triangle])
                if (slots[other] != slots[triangle])
                    return true;
            return false;
        }
    }

    private static string DescribeMesh(string name)
    {
        if (name.Contains("shield", StringComparison.OrdinalIgnoreCase))
            return "Tarcza";
        if (name.Contains("arrow", StringComparison.OrdinalIgnoreCase))
            return "Strzała";
        if (BoneNames.WeaponWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            return "Broń";
        // Maya dodaje to słowo do nazwy każdej siatki.
        return name.EndsWith("Shape", StringComparison.Ordinal) && name.Length > 5 ? name[..^5] : name;
    }
}
