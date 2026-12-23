using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Przesuwa wierzchołki razem z kośćmi. Liczy to procesor, tak jak w grze, bo kości bywa więcej, niż mieści karta.</summary>
internal static class Skinning
{
    // H5-Render: docs/pseudocode/skinned-model.md §2 i §3, VA 00C68BB0 (położenie), 00C6B0B0 (normalna).
    // Gra liczy normalne na liczbach 16-bitowych, a tu są zwykłe, więc cieniowanie może różnić się o ułamek odcienia.
    /// <param name="bones">Ruch kości. Puste, gdy siatka jest sztywna albo stoi w pozie z pliku.</param>
    /// <param name="place">Miejsce całego modelu.</param>
    public static MeshVertex[] Move(MeshPart mesh, Matrix4x4[] bones, Matrix4x4 place)
    {
        if (mesh.Skin.Length == 0 || bones.Length == 0)
            return place.IsIdentity ? mesh.Vertices : Array.ConvertAll(mesh.Vertices, vertex => vertex with
            {
                Position = Vector3.Transform(vertex.Position, place),
                Normal = Normalize(Vector3.TransformNormal(vertex.Normal, place)),
            });
        return Move(mesh, place.IsIdentity ? bones : Array.ConvertAll(bones, bone => bone * place));
    }

    private static MeshVertex[] Move(MeshPart mesh, Matrix4x4[] bones)
    {
        var result = new MeshVertex[mesh.Vertices.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var (vertex, skin) = (mesh.Vertices[i], mesh.Skin[i]);
            var first = Bone(skin, 0);
            if (Gate(skin, 1) == 0)
            {
                // Przy jednej kości waga się nie liczy.
                result[i] = vertex with
                {
                    Position = Vector3.Transform(vertex.Position, first),
                    Normal = Normalize(Vector3.TransformNormal(vertex.Normal, first)),
                };
                continue;
            }

            var (position, normal) = (Vector3.Zero, Vector3.Zero);
            for (var k = 0; k < 4 && (k == 0 || Gate(skin, k) != 0); k++)
            {
                var bone = Bone(skin, k);
                position += Vector3.Transform(vertex.Position, bone) * skin.Position[k];
                if (k < 3) // Czwarta kość nie obraca normalnej.
                    normal += Vector3.TransformNormal(vertex.Normal, bone) * Gate(skin, k);
            }
            result[i] = vertex with { Position = position, Normal = Normalize(normal) };
        }
        return result;

        static uint Gate(SkinWeights skin, int index) => skin.Normal >> index * 8 & 255;
        ref readonly Matrix4x4 Bone(SkinWeights skin, int index) => ref bones[Math.Min((int)(skin.Bones >> index * 8 & 255), bones.Length - 1)];
    }

    private static Vector3 Normalize(Vector3 value) => value.LengthSquared() is var length && length > 0 ? value / MathF.Sqrt(length) : value;
}
