using System.Numerics;

namespace Shantiri.Core;

/// <summary>Tłumaczy, dlaczego czegoś nie widać, gdy przyczyna jest w samych plikach gry.</summary>
// Gra używa takich modeli celowo: jako miejsca na efekt, niewidzialnej przeszkody albo postaci, która ma tylko głos.
internal static class InvisibleModel
{
    // Punkty na boku trójkąta, w których sprawdzana jest tekstura.
    private const int Steps = 8;
    private const float Smallest = 1e-6f;

    // Gra rysuje dopiero punkty o takim kryciu. H5-Render: docs/pseudocode/materials.md, VA 00898E10
    private const int AlphaThreshold = 0x78;

    /// <returns>Null, gdy pliki gry tego nie tłumaczą, więc winny jest program.</returns>
    public static string? Explain(ModelContent model)
    {
        if (model.Scene is { } scene)
            return model.Parts.Count == 0 && scene.Props.All(prop => prop.Model.Parts.Count == 0) && scene.Actors.All(actor => actor.Model.Parts.Count == 0)
                ? "Ta scena nie ma w plikach gry żadnego modelu do pokazania." : null;
        if (Vector3.Distance(model.Min, model.Max) < Smallest)
            return "Model ma w spoczynku zerową wielkość i rośnie dopiero w animacji.";
        // Każda część może być niewidoczna z innego powodu, na przykład jezioro z przezroczystym brzegiem.
        var reasons = model.Parts.Select(ExplainPart).Distinct().ToArray();
        return reasons.Contains(null) ? null : string.Join(' ', reasons);
    }

    private static string? ExplainPart(ModelPart part) => part.Material switch
    {
        { Kind: MaterialKind.ReflectingWater } => "Ta woda pokazuje tylko odbicie, a w samym modelu nie ma co się odbić.",
        { IsAdditive: true, Texture: null } => "Model świeci samą teksturą, a jej nie ma.",
        _ => IsTransparent(part) ? "Model jest przezroczysty: jego tekstura nie ma w tych miejscach krycia." : null,
    };

    private static bool IsTransparent(ModelPart part)
    {
        if (part.Material is not { Texture.Levels: [{ } image, ..], Alpha: var alpha and (MaterialAlpha.Test or MaterialAlpha.Transparent or MaterialAlpha.Overlay) } material)
            return false;
        var limit = alpha == MaterialAlpha.Test ? AlphaThreshold : 1;
        var (vertices, indices) = (part.Mesh.Vertices, part.Mesh.Indices);
        for (var at = 0; at + 2 < indices.Length; at += 3)
        {
            var (a, b, c) = (vertices[indices[at]].Texture, vertices[indices[at + 1]].Texture, vertices[indices[at + 2]].Texture);
            for (var i = 0; i <= Steps; i++)
                for (var j = 0; i + j <= Steps; j++)
                    if (FindAlpha(image, material.Texture, a + (b - a) * i / Steps + (c - a) * j / Steps) >= limit)
                        return false;
        }
        return true;
    }

    private static byte FindAlpha(TextureImage image, ModelTexture texture, Vector2 place)
    {
        return image.Pixels[(Find(place.Y, image.Height, texture.WrapY) * image.Width + Find(place.X, image.Width, texture.WrapX)) * 4 + 3];

        static int Find(float place, int size, bool wraps) => Math.Clamp((int)((wraps ? place - MathF.Floor(place) : place) * size), 0, size - 1);
    }
}
