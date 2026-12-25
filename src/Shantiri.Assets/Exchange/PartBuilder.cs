using System.Numerics;
using Shantiri.Assets.Content;

namespace Shantiri.Assets.Exchange;

/// <summary>Układa część z edytora w wierzchołki gry: liczy brakujące normalne i styczne, a współrzędne i wagi pakuje jak w plikach gry.</summary>
internal static class PartBuilder
{
    // Współrzędne tekstury to liczby 16-bitowe, po 2048 na jedno powtórzenie.
    private const float MaxTexture = short.MaxValue * GeometryReader.TextureScale;

    /// <param name="original">Wierzchołki z gry, na które wskazuje <paramref name="kept"/>.</param>
    /// <param name="kept">Dla każdego rogu numer wierzchołka z gry, który zostaje bez zmian, albo -1.</param>
    /// <param name="isSkinned">Część porusza się z kośćmi.</param>
    /// <param name="isTextureCut">Tekstura powtarza się na części więcej razy, niż mieści format gry.</param>
    public static GamePart Build(ImportedPart part, GameVertex[] original, int[] kept, bool isSkinned, out bool isTextureCut)
    {
        var shift = FindShift(part, out isTextureCut);
        var corners = part.Indices.Length;
        var normals = new Vector3[corners];
        // Styczne sumują się osobno dla tekstury zwykłej i odbitej w lustrze, bo dają przeciwne kierunki.
        var directions = new Dictionary<(int Vertex, Vector3 Normal, bool IsMirrored), (Vector3 U, Vector3 V)>();
        var isMirrored = new bool[corners];
        for (var i = 0; i < corners; i += 3)
        {
            var (a, b, c) = (part.Vertices[part.Indices[i]], part.Vertices[part.Indices[i + 1]], part.Vertices[part.Indices[i + 2]]);
            var (edge1, edge2) = (b.Position - a.Position, c.Position - a.Position);
            var (texture1, texture2) = (b.Texture - a.Texture, c.Texture - a.Texture);
            var flat = Vector3.Cross(edge1, edge2);
            var area = texture1.X * texture2.Y - texture2.X * texture1.Y;
            var (alongU, alongV) = (Vector3.Zero, Vector3.Zero);
            if (Math.Abs(area) > 1e-12f)
                (alongU, alongV) = ((edge1 * texture2.Y - edge2 * texture1.Y) * Math.Sign(area), (edge2 * texture1.X - edge1 * texture2.X) * Math.Sign(area));
            for (var corner = i; corner < i + 3; corner++)
            {
                normals[corner] = part.HasNormals ? part.Vertices[part.Indices[corner]].Normal : flat.LengthSquared() > 0 ? Vector3.Normalize(flat) : Vector3.UnitZ;
                isMirrored[corner] = area < 0;
                var key = (part.Indices[corner], normals[corner], area < 0);
                var known = directions.GetValueOrDefault(key);
                directions[key] = (known.U + alongU, known.V + alongV);
            }
        }

        var numbers = new Dictionary<GameVertex, int>();
        var (vertices, triangles, sources) = (new List<GameVertex>(), new List<int>(corners), new List<int>(corners / 3));
        for (var i = 0; i < corners; i += 3)
        {
            var (a, b, c) = (Add(i), Add(i + 1), Add(i + 2));
            if (a == b || b == c || a == c)
                continue;
            triangles.AddRange([a, b, c]);
            sources.Add(i / 3);
        }
        return new(vertices, triangles) { Sources = sources };

        int Add(int corner)
        {
            var vertex = kept[corner] >= 0 ? original[kept[corner]] : Create(corner);
            if (!numbers.TryGetValue(vertex, out var number))
            {
                numbers.Add(vertex, number = vertices.Count);
                vertices.Add(vertex);
            }
            return number;
        }

        GameVertex Create(int corner)
        {
            var vertex = part.Vertices[part.Indices[corner]];
            var normal = normals[corner];
            var (alongU, alongV) = directions[(part.Indices[corner], normal, isMirrored[corner])];
            // Gra trzyma oba kierunki z przeciwnym znakiem. Tak jest we wszystkich 9 sprawdzonych plikach siatek.
            var tangent = -Straighten(alongU, normal, Vector3.Zero);
            var binormal = -Straighten(alongV, normal, tangent);
            var (texture, texture2) = (vertex.Texture - shift, vertex.Texture2);
            return new(vertex.Position, new(PackTexture(texture.X), PackTexture(texture.Y), PackTexture(texture2.X), PackTexture(texture2.Y),
                PackDirection(normal), PackDirection(tangent), PackDirection(binormal)), isSkinned ? PackSkin(vertex.Skin) : null);
        }
    }

    /// <summary>Kierunek prostopadły do normalnej i do drugiego kierunku.</summary>
    private static Vector3 Straighten(Vector3 direction, Vector3 normal, Vector3 other)
    {
        var result = direction - normal * Vector3.Dot(direction, normal);
        result -= other * Vector3.Dot(result, other);
        if (result.LengthSquared() > 1e-16f)
            return Vector3.Normalize(result);
        // Bez współrzędnych tekstury kierunek nie ma znaczenia, byle był prostopadły.
        return other != Vector3.Zero ? Vector3.Cross(normal, other) : Vector3.Normalize(Vector3.Cross(normal, Math.Abs(normal.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
    }

    /// <summary>Całe powtórzenia, o które można przesunąć teksturę bez zmiany wyglądu, żeby zmieściła się w zakresie.</summary>
    private static Vector2 FindShift(ImportedPart part, out bool isCut)
    {
        var (min, max) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        foreach (var vertex in part.Vertices)
            (min, max) = (Vector2.Min(min, vertex.Texture), Vector2.Max(max, vertex.Texture));
        var shift = Fits(min) && Fits(max) ? Vector2.Zero : new Vector2(MathF.Round((min.X + max.X) / 2), MathF.Round((min.Y + max.Y) / 2));
        isCut = !Fits(min - shift) || !Fits(max - shift);
        return shift;

        static bool Fits(Vector2 value) => Math.Abs(value.X) <= MaxTexture && Math.Abs(value.Y) <= MaxTexture;
    }

    private static short PackTexture(float value) => (short)Math.Clamp(MathF.Round(value / GeometryReader.TextureScale), short.MinValue, short.MaxValue);

    // Odwrotność GeometryReader.UnpackDirection.
    private static uint PackDirection(Vector3 direction)
    {
        static uint Pack(float value) => (uint)Math.Clamp(MathF.Round(value * 127) + 128, 1, 255);
        return 0xFF000000 | Pack(direction.X) << 16 | Pack(direction.Y) << 8 | Pack(direction.Z);
    }

    /// <param name="skin">Od najsilniejszej kości.</param>
    private static SkinRecord PackSkin(GltfInfluence[] skin)
    {
        var (weights, bytes, bones) = (Vector4.Zero, 0u, 0u);
        for (var i = 0; i < 4; i++)
        {
            // W pustych miejscach pliki gry powtarzają jedną z kości, z wagą zero.
            var (bone, weight) = i < skin.Length ? skin[i] : new GltfInfluence(skin.Length > 0 ? skin[0].Joint : 0, skin.Length == 0 && i == 0 ? 1 : 0);
            weights[i] = weight;
            bytes |= (uint)Math.Clamp(MathF.Round(weight * 255), weight > 0 ? 1 : 0, 255) << i * 8;
            bones |= (uint)(bone & 255) << i * 8;
        }
        return new(weights, bytes, bones);
    }
}
