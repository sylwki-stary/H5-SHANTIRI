using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Kawałek modelu innej jednostki.</summary>
/// <param name="Slot">Miejsce w zestawie albo null, gdy to osobna rzecz, której ta jednostka nie ma.</param>
internal sealed record RelativePiece(KitSlot? Slot, string Name, bool[] Triangles)
{
    public int Count => Triangles.Count(isChosen => isChosen);
}

/// <summary>
/// Model innej jednostki przeliczony na szkielet tej, z której jest zestaw. Dzieli się według cięcia zestawu, więc jego części mają brzeg w tych
/// samych miejscach co wycięte z oryginału.
/// </summary>
internal sealed class RelativeModel
{
    // Taka część wielkości modelu to ten sam punkt, a różnica jest z zaokrągleń.
    private const float SamePlace = 1e-3f;

    /// <summary>Gdy tyle trójkątów jest w obu modelach takich samych, linie zestawu przechodzą na drugi bez poprawiania.</summary>
    private const float SameShare = 0.8f;
    private const int SmallestPiece = 4;

    /// <summary>Bryłą rusza jedna kość, gdy inne ruszają najwyżej resztą jej trójkątów.</summary>
    private const float RigidShare = 0.95f;

    /// <summary>Nowsza wersja programu może podzielić ten sam model odrobinę inaczej.</summary>
    private const float PlannedShare = 0.98f;

    private readonly ExchangeSource _source;
    private readonly ImportedVertex[][] _vertices;
    private readonly BoneMatch _bones;
    private readonly bool _isCopy;

    /// <param name="target">Model jednostki, z której jest zestaw.</param>
    /// <param name="isCopy">To wersja modelu z moda, a nie oryginał z gry.</param>
    public RelativeModel(ExchangeSource source, ExchangeSource target, bool isCopy)
    {
        if (source.Skeleton is not { } from || target.Skeleton is not { } to)
            throw new InvalidDataException("Części można przenosić tylko między modelami, które mają szkielet.");
        (_source, _bones, _isCopy, Mesh) = (source, new(from, to), isCopy, new(source.Parts));
        _vertices = [.. source.Parts.AsParallel().AsOrdered().Select(part => GamePiece.ReadVertices(part).Select(_bones.Move).ToArray())];
    }

    public KitMesh Mesh { get; }

    /// <summary>Dzieli model na miejsca zestawu.</summary>
    public List<RelativePiece> Split(ModelKit kit, ExchangeSource target, KitMesh mesh)
    {
        int[] body = [.. Enumerable.Range(0, mesh.Count).Where(triangle => !kit.Slots[kit.Cut[triangle]].IsWhole)];
        var corners = body.SelectMany(triangle => Enumerable.Range(0, 3).Select(corner => ReadCorner(target, mesh, triangle, corner))).ToArray();
        var surface = new BodySurface([.. corners.Select(vertex => (vertex.Position, vertex.Normal))]);
        var places = corners.Select(vertex => Round(vertex.Position)).ToHashSet();
        var owners = FindOwners(kit, target, mesh);

        // Tak samo jak w zestawie: osobna siatka albo to, co rusza się z kością broni, jest miejscem w całości.
        var (plan, cut) = CutPlanner.Plan(_source, Mesh);
        var slots = new string[Mesh.Count];
        var exact = 0;
        Parallel.For(0, Mesh.Count, triangle =>
        {
            if (FindMainBone(triangle) is not (>= 0 and var bone))
            {
                slots[triangle] = ""; // Siatka bez kości nie ma czego trzymać się na tym szkielecie.
                return;
            }
            var own = plan[cut[triangle]];
            if (owners.TryGetValue(bone, out var owner))
                slots[triangle] = owner.Id;
            else if (own.IsWhole)
                slots[triangle] = kit.Slots.FirstOrDefault(slot => slot.IsWhole && slot.Name == own.Name)?.Id ?? own.Id;
            else if (corners.Length > 0)
            {
                Vector3[] points = [.. Enumerable.Range(0, 3).Select(corner => GetCorner(triangle, corner).Position)];
                if (points.All(point => places.Contains(Round(point))))
                    Interlocked.Increment(ref exact);
                slots[triangle] = kit.Slots[kit.Cut[body[surface.FindNearest((points[0] + points[1] + points[2]) / 3).Triangle]]].Id;
            }
            else
                slots[triangle] = own.Id;
        });
        if (exact < SameShare * Mesh.Count)
        {
            CutPlanner.Settle(Mesh, slots);
            if (IsPlanned(kit, target, mesh))
                CutByBones(kit, slots, [.. cut.Select(number => plan[number].Id)]);
            JoinSolids(slots, [.. ParallelEnumerable.Range(0, Mesh.Count).AsOrdered().Select(FindMainBone)]);
        }

        return [.. slots.Index().Where(triangle => triangle.Item.Length > 0).GroupBy(triangle => triangle.Item, triangle => triangle.Index).Where(group => group.Count() >= SmallestPiece).Select(group =>
        {
            var chosen = new bool[Mesh.Count];
            foreach (var triangle in group)
                chosen[triangle] = true;
            var slot = kit.Slots.FirstOrDefault(slot => slot.Id == group.Key);
            return new RelativePiece(slot, slot?.Name ?? plan.First(known => known.Id == group.Key).Name, chosen);
        }).OrderBy(piece => piece.Slot is null ? int.MaxValue : kit.Slots.ToList().IndexOf(piece.Slot))];

        (int, int, int) Round(Vector3 place) => ((int)MathF.Round(place.X / (SamePlace * surface.Size)), (int)MathF.Round(place.Y / (SamePlace * surface.Size)), (int)MathF.Round(place.Z / (SamePlace * surface.Size)));
    }

    /// <summary>Czy linie zestawu są nadal tam, gdzie zaproponował je program. Przesuniętych pędzlem kości nie znają.</summary>
    private static bool IsPlanned(ModelKit kit, ExchangeSource target, KitMesh mesh)
    {
        var (slots, cut) = CutPlanner.Plan(target, mesh);
        return cut.Index().Count(triangle => slots[triangle.Item].Id == kit.Slots[kit.Cut[triangle.Index]].Id) >= PlannedShare * mesh.Count;
    }

    /// <summary>
    /// Dzieli według kości bryły, przez które przechodzi linia. Płyta na udzie leży tuż pod tuniką, więc najbliższe miejsce ciała dzieliłoby ją
    /// przypadkowo, inaczej na każdej nodze.
    /// </summary>
    private void CutByBones(ModelKit kit, string[] slots, string[] planned)
    {
        foreach (var triangle in Mesh.FindIslands((_, _) => true).Where(solid => solid.Any(triangle => slots[triangle] != slots[solid[0]])).SelectMany(solid => solid))
            if (kit.Slots.Any(slot => slot.Id == planned[triangle]))
                slots[triangle] = planned[triangle];
    }

    /// <summary>
    /// Osobne bryły, którymi rusza ta sama jedna kość, trafiają razem do jednego miejsca, na przykład naramiennik z okuciami i kolcami. Drugi model może
    /// mieć w tym miejscu zupełnie inną zbroję, więc najbliższe miejsce ciała bywa dla każdej z nich inne.
    /// </summary>
    private void JoinSolids(string[] slots, int[] bones)
    {
        var solids = Mesh.FindIslands((_, _) => true).Select(island => (Triangles: island, Main: island.CountBy(triangle => bones[triangle]).MaxBy(bone => bone.Value)))
            .Where(solid => solid.Main.Key >= 0 && solid.Main.Value >= RigidShare * solid.Triangles.Count);
        foreach (var group in solids.GroupBy(solid => solid.Main.Key, solid => solid.Triangles))
        {
            var triangles = group.SelectMany(solid => solid).ToArray();
            var main = triangles.GroupBy(triangle => slots[triangle]).MaxBy(slot => slot.Sum(Mesh.GetArea))!.Key;
            foreach (var triangle in triangles)
                slots[triangle] = main;
        }
    }

    /// <summary>Kości, które w tej jednostce ruszają tylko osobną rzeczą, na przykład bronią.</summary>
    private static Dictionary<int, KitSlot> FindOwners(ModelKit kit, ExchangeSource target, KitMesh mesh)
    {
        var slots = new Dictionary<int, HashSet<int>>();
        for (var triangle = 0; triangle < mesh.Count; triangle++)
            foreach (var (bone, _) in mesh.GetWeights(triangle))
                (slots.TryGetValue(bone, out var known) ? known : slots[bone] = []).Add(kit.Cut[triangle]);
        return slots.Where(bone => bone.Value.Count == 1 && kit.Slots[bone.Value.First()].IsWhole).ToDictionary(bone => bone.Key, bone => kit.Slots[bone.Value.First()]);
    }

    /// <summary>Kość tej jednostki, która po przeniesieniu rusza trójkątem najmocniej, albo -1.</summary>
    private int FindMainBone(int triangle) => Enumerable.Range(0, 3).SelectMany(corner => GetCorner(triangle, corner).Skin).GroupBy(influence => influence.Joint, influence => influence.Weight)
        .MaxBy(bone => bone.Sum())?.Key ?? -1;

    private ImportedVertex GetCorner(int triangle, int corner)
    {
        var part = Mesh.PartOf[triangle];
        return _vertices[part][_source.Parts[part].Content.Indices[Mesh.GetLocal(triangle) * 3 + corner]];
    }

    private static MeshVertex ReadCorner(ExchangeSource source, KitMesh mesh, int triangle, int corner)
    {
        var content = source.Parts[mesh.PartOf[triangle]].Content;
        return content.Vertices[content.Indices[mesh.GetLocal(triangle) * 3 + corner]];
    }

    /// <summary>Część z wybranych trójkątów, z materiałem z gry.</summary>
    /// <param name="edge">Krawędź cięcia albo null, gdy część żadnej nie ma.</param>
    /// <param name="open">Ile punktów krawędzi nie ma w tej części odpowiednika.</param>
    public ReadyPart Build(Func<int, bool> isChosen, string name, CutEdge? edge, out int open)
    {
        var part = GamePiece.Pick(_source, Mesh, _vertices, isChosen, name);
        if (part.Meshes.Count == 0)
            throw new InvalidDataException($"Model {_source.File.Name} nie ma już trójkątów tej części.");
        open = 0;
        // Numery są z tamtego modelu, więc nic nie mówią o tym, co w tej jednostce zasłaniają dodatki.
        part = part with { Meshes = edge is null ? part.Meshes : edge.Fit(part.Meshes, isPulled: true, out open, out _), IsFromModel = false };
        return GamePiece.Embed(part, _source, _isCopy);
    }
}
