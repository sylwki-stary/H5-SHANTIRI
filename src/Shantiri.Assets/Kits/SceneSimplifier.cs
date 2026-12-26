using System.Numerics;
using Shantiri.Assets.Exchange;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Lżejsza wersja całego pliku .glb. Powstaje przed dopasowaniem do jednostki, więc dopasowanie trwa wtedy krócej. Pliku na dysku nie zmienia. To pomoc
/// edytora, a nie zachowanie gry.
/// </summary>
internal static class SceneSimplifier
{
    /// <param name="limit">Najwięcej trójkątów we wszystkich siatkach razem. Wzór z pliku dla Blendera się nie liczy.</param>
    /// <returns>Ta sama scena, gdy już się w tej liczbie mieści.</returns>
    public static GltfScene Simplify(GltfScene scene, int limit, CancellationToken cancellation = default)
    {
        // Ta sama siatka może być na scenie kilka razy, a każda sztuka to osobne trójkąty.
        (int Node, GltfPrimitive Part)[] parts = [.. scene.Nodes.Index().Where(node => node.Item.Mesh >= 0 && !PartReader.IsPattern(node.Item.Name))
            .SelectMany(node => scene.Meshes[node.Item.Mesh].Primitives.Select(part => (node.Index, part)))];
        if (parts.Sum(part => part.Part.Indices.Length / 3) <= limit)
            return scene;
        var simple = MeshSimplifier.Simplify([.. parts.Select(part =>
        {
            var (positions, own) = (part.Part.Positions, part.Part);
            // Siatkę ze szkieletem ustawiają w glTF same kości, a miejsce węzła się nie liczy.
            if (scene.Nodes[part.Node].Skin < 0 || own.Skin.Length == 0)
            {
                var place = scene.GetPlace(part.Node);
                positions = [.. positions.Select(position => Vector3.Transform(position, place))];
            }
            return new DenseMesh(positions, own.Texture.Length > 0 ? own.Texture : new Vector2[positions.Length], own.Skin.Length > 0 ? own.Skin : [.. Enumerable.Repeat<GltfInfluence[]>([], positions.Length)], own.Indices);
        })], limit, cancellation);
        var (nodes, meshes) = (scene.Nodes.ToArray(), scene.Meshes.ToList());
        foreach (var group in parts.Zip(simple, (part, mesh) => (part.Node, Part: Take(part.Part, mesh))).GroupBy(part => part.Node, part => part.Part))
        {
            var node = nodes[group.Key];
            nodes[group.Key] = node with { Mesh = meshes.Count };
            meshes.Add(new(scene.Meshes[node.Mesh].Name, [.. group.Where(part => part.Indices.Length > 0)]));
        }
        return scene with { Nodes = nodes, Meshes = meshes };
    }

    private static GltfPrimitive Take(GltfPrimitive part, SimpleMesh mesh)
    {
        return new(Pick(part.Positions), Pick(part.Normals), Pick(part.Texture), Pick(part.Texture2), Pick(part.Skin), mesh.Indices, part.Material);

        T[] Pick<T>(T[] values) => values.Length == 0 ? [] : [.. mesh.Vertices.Select(vertex => values[vertex])];
    }
}
