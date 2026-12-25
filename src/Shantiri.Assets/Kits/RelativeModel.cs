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

    private readonly ExchangeSource _source;
    private readonly ImportedVertex[][] _vertices;
    private readonly BoneMatch _bones;

    /// <param name="target">Model jednostki, z której jest zestaw.</param>
    public RelativeModel(ExchangeSource source, ExchangeSource target)
    {
        if (source.Skeleton is not { } from || target.Skeleton is not { } to)
            throw new InvalidDataException("Części można przenosić tylko między modelami, które mają szkielet.");
        (_source, _bones, Mesh) = (source, new(from, to), new(source.Parts));
        _vertices = [.. source.Parts.Select(part => part.Content.Vertices.Select((vertex, i) => _bones.Move(new ImportedVertex(vertex.Position,
            vertex.Normal.LengthSquared() > 1e-6f ? Vector3.Normalize(vertex.Normal) : Vector3.UnitZ, vertex.Texture, vertex.Texture2,
            part.Content.Skin.Length == 0 ? [] : [.. ModelExporter.ReadInfluences(part.Content.Skin[i])]))).ToArray())];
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
        for (var triangle = 0; triangle < Mesh.Count; triangle++)
        {
            if (FindMainBone(triangle) is not (>= 0 and var bone))
            {
                slots[triangle] = ""; // Siatka bez kości nie ma czego trzymać się na tym szkielecie.
                continue;
            }
            var own = plan[cut[triangle]];
            if (owners.TryGetValue(bone, out var owner))
                slots[triangle] = owner.Id;
            else if (own.IsWhole)
                slots[triangle] = kit.Slots.FirstOrDefault(slot => slot.IsWhole && slot.Name == own.Name)?.Id ?? own.Id;
            else if (corners.Length > 0)
            {
                Vector3[] points = [.. Enumerable.Range(0, 3).Select(corner => GetCorner(triangle, corner).Position)];
                exact += points.All(point => places.Contains(Round(point))) ? 1 : 0;
                slots[triangle] = kit.Slots[kit.Cut[body[surface.FindNearest((points[0] + points[1] + points[2]) / 3).Triangle]]].Id;
            }
            else
                slots[triangle] = own.Id;
        }
        if (exact < SameShare * Mesh.Count)
            CutPlanner.Settle(Mesh, slots);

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

    /// <summary>Kości, które w tej jednostce ruszają tylko osobną siatką, na przykład bronią.</summary>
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
        var (meshes, numbers) = (new List<ImportedPart>(), new Dictionary<int, int>());
        foreach (var group in _source.Parts.Index().GroupBy(part => part.Item.Material))
        {
            var (vertices, indices) = (new List<ImportedVertex>(), new List<int>());
            foreach (var (index, part) in group)
            {
                var used = new Dictionary<int, int>();
                for (var i = 0; i < part.Content.Indices.Length; i++)
                {
                    if (!isChosen(Mesh.GetGlobal(index, i / 3)))
                        continue;
                    var vertex = part.Content.Indices[i];
                    if (!used.TryGetValue(vertex, out var number))
                    {
                        used.Add(vertex, number = vertices.Count);
                        vertices.Add(_vertices[index][vertex]);
                    }
                    indices.Add(number);
                }
            }
            if (indices.Count == 0)
                continue;
            numbers.Add(meshes.Count, group.Key);
            meshes.Add(new(name, name, meshes.Count, [.. vertices], [.. indices], true, vertices.Any(vertex => vertex.Texture2 != Vector2.Zero)));
        }
        if (meshes.Count == 0)
            throw new InvalidDataException($"Model {_source.File.Name} nie ma już trójkątów tej części.");
        open = 0;
        var ready = edge is null ? [.. meshes] : edge.Fit(meshes, isPulled: true, out open, out _);

        var (materials, images) = (new List<GltfMaterial>(), new List<GltfImage>());
        foreach (var number in numbers.Values)
        {
            var known = _source.Materials[number];
            var look = known.Look;
            materials.Add(new(known.Name, Vector4.One, look.Texture is null ? -1 : images.Count)
            {
                Alpha = look.Alpha switch { MaterialAlpha.Opaque => "OPAQUE", MaterialAlpha.Test => "MASK", _ => "BLEND" },
                IsTwoSided = look.IsTwoSided,
                IsUnlit = look.IsSelfLit,
                WrapX = look.Texture?.WrapX ?? true,
                WrapY = look.Texture?.WrapY ?? true,
                Game = new(_source, known.Number),
            });
            if (look.Texture is { } texture)
                images.Add(new(known.Name, PngFile.Write(texture.Levels[0])));
        }
        return new(ready, [.. numbers.Values.Select(number => _source.Materials[number].Look)], materials, images);
    }
}
