using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Zamienia kawałek modelu z gry na część taką samą jak własne, żeby dało się ją ustawić, przenieść albo pomalować.</summary>
internal static class GamePiece
{
    public static IEnumerable<ImportedVertex> ReadVertices(SourcePart part) => part.Content.Vertices.Select((vertex, i) => new ImportedVertex(vertex.Position,
        vertex.Normal.LengthSquared() > 1e-6f ? Vector3.Normalize(vertex.Normal) : Vector3.UnitZ, vertex.Texture, vertex.Texture2,
        part.Content.Skin.Length == 0 ? [] : [.. ModelExporter.ReadInfluences(part.Content.Skin[i])]));

    /// <summary>Wybrane trójkąty, po jednej siatce na materiał. Materiał to sama nazwa z gry, bez obrazu.</summary>
    /// <param name="vertices">Wierzchołki każdej części modelu.</param>
    public static ReadyPart Pick(ExchangeSource source, KitMesh mesh, IReadOnlyList<ImportedVertex[]> vertices, Func<int, bool> isChosen, string name)
    {
        var (meshes, materials) = (new List<ImportedPart>(), new List<SourceMaterial>());
        foreach (var group in source.Parts.Index().GroupBy(part => part.Item.Material))
        {
            var (points, indices, chosen) = (new List<ImportedVertex>(), new List<int>(), new List<int>());
            foreach (var (index, part) in group)
            {
                var used = new Dictionary<int, int>();
                for (var i = 0; i < part.Content.Indices.Length; i++)
                {
                    var triangle = mesh.GetGlobal(index, i / 3);
                    if (!isChosen(triangle))
                        continue;
                    var vertex = part.Content.Indices[i];
                    if (!used.TryGetValue(vertex, out var number))
                    {
                        used.Add(vertex, number = points.Count);
                        points.Add(vertices[index][vertex]);
                    }
                    indices.Add(number);
                    if (i % 3 == 0)
                        chosen.Add(triangle);
                }
            }
            if (indices.Count == 0)
                continue;
            meshes.Add(new(name, name, meshes.Count, [.. points], [.. indices], true, points.Any(vertex => vertex.Texture2 != Vector2.Zero)) { Numbers = [.. chosen] });
            materials.Add(source.Materials[group.Key]);
        }
        return new(meshes, [.. materials.Select(material => material.Look)], [.. materials.Select(material => new GltfMaterial(material.Name, Vector4.One, -1))], []) { IsFromModel = true };
    }

    /// <summary>Dokłada obrazy z gry do materiałów, które są samą nazwą. W modzie taki materiał zostaje kopią oryginału, a nie zwykłym nowym.</summary>
    /// <param name="isCopy">Model jest z moda, więc jego tekstury mogą z niego zniknąć i część potrzebuje własnych.</param>
    public static ReadyPart Embed(ReadyPart part, ExchangeSource source, bool isCopy = false)
    {
        var (materials, images) = (part.Materials.ToArray(), part.Images.ToList());
        foreach (var (index, mesh) in part.Meshes.Index())
        {
            var material = materials[mesh.Material];
            if (material is not { Image: < 0, Game: null } || source.Materials.FirstOrDefault(known => known.Name == material.Name) is not { } known)
                continue;
            var look = known.Look;
            materials[mesh.Material] = material with
            {
                Image = look.Texture is null ? -1 : images.Count,
                Alpha = look.Alpha switch { MaterialAlpha.Opaque => "OPAQUE", MaterialAlpha.Test => "MASK", _ => "BLEND" },
                IsTwoSided = look.IsTwoSided,
                IsUnlit = look.IsSelfLit,
                WrapX = look.Texture?.WrapX ?? true,
                WrapY = look.Texture?.WrapY ?? true,
                Game = new(source, known.Number, isCopy && look.Texture is not null),
            };
            if (look.Texture is { } texture)
                images.Add(new(known.Name, PackedPictures.Write(texture.Levels[0])));
        }
        return part with { Materials = materials, Images = images };
    }

    /// <summary>Część z gry bez trójkątów, które zasłania jakiś dodatek.</summary>
    public static ReadyPart Without(ReadyPart part, IReadOnlySet<int> hidden) => !part.IsFromModel ? part : Keep(part, triangle => !hidden.Contains(triangle));

    /// <summary>Część z samymi wybranymi trójkątami. Siatka, z której nic nie zostało, znika.</summary>
    /// <param name="isKept">Dostaje numer z <see cref="ImportedPart.Numbers"/>.</param>
    public static ReadyPart Keep(ReadyPart part, Func<int, bool> isKept)
    {
        if (part.Meshes.All(mesh => mesh.Numbers.All(isKept)))
            return part;
        int[] left = [.. part.Meshes.Index().Where(mesh => mesh.Item.Numbers.Any(isKept)).Select(mesh => mesh.Index)];
        return part with
        {
            Meshes = [.. left.Select(number =>
            {
                var mesh = part.Meshes[number];
                var indices = mesh.Indices.Chunk(3).Where((_, triangle) => isKept(mesh.Numbers[triangle])).SelectMany(corners => corners).ToArray();
                int[] used = [.. indices.Distinct().Order()];
                var places = used.Index().ToDictionary(vertex => vertex.Item, vertex => vertex.Index);
                return mesh with { Vertices = [.. used.Select(vertex => mesh.Vertices[vertex])], Indices = [.. indices.Select(vertex => places[vertex])], Numbers = [.. mesh.Numbers.Where(isKept)] };
            })],
            Looks = [.. left.Select(number => part.Looks[number])],
        };
    }
}
