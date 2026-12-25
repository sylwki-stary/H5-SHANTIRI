using System.Numerics;

namespace Shantiri.Core;

/// <summary>
/// Rysuje ikonę jednostki z modelu: przezroczyste tło, czarny obrys i światło z lewej, tak jak na ikonach z gry. Karta graficzna nie oddaje
/// przezroczystości, więc ten sam obraz powstaje na czarnym i na białym tle, a różnica mówi, gdzie jest model.
/// </summary>
// Wygląd zmierzono na ikonach z folderu Textures/Interface/CombatArena/Faces. To pomoc edytora, gra dostaje gotowy obrazek.
public static class IconPainter
{
    /// <summary>Tyle razy większy jest obraz przed zmniejszeniem.</summary>
    private const int Detail = 4;

    /// <summary>Grubość obrysu i odstęp od brzegu jako części boku. Obrys biegnie też tam, gdzie obrazek ucina postać.</summary>
    private const float Outline = 2.5f / 128, Inset = 3f / 128;

    /// <summary>Najcieńszy obrys, w pikselach gotowej ikony.</summary>
    private const float ThinnestOutline = 1;

    /// <param name="size">Bok ikony w pikselach.</param>
    /// <exception cref="RenderException">Karta graficzna nie mogła narysować modelu.</exception>
    public static TextureImage Paint(IModelRenderer renderer, ModelContent model, ModelPose? pose, SceneCamera camera, int size)
    {
        var side = size * Detail;
        // Cząsteczki i smugi zostają poza ikoną, bo na jasnym tle znikają. Światła efektów też, żeby jednostka nie świeciła bez powodu.
        var still = pose is null ? null : new ModelPose(pose.Bones, pose.Opacity);
        TextureImage Draw(float background) => renderer.Draw(model, new(CreateLight(camera.Yaw), camera, side, side, new(background), still) { SharpTextures = true });
        return Finish(Draw(0), Draw(1), size);
    }

    /// <summary>Światło idzie z lewej, z góry i trochę zza pleców patrzącego.</summary>
    // Kierunek promieni liczy się tak jak w scenie. H5-Render: docs/pseudocode/lighting.md §1, VA 00B72270
    private static SceneLight CreateLight(float yaw)
    {
        // Na małym obrazku zwykłe światło areny wychodzi za ciemne.
        const float light = 1.15f, shade = 1.4f;
        var arena = SceneLight.Default;
        return arena with
        {
            Pitch = 55, Yaw = yaw + 50,
            Light = arena.Light * light, Ambient = arena.Ambient * shade, Shade = arena.Shade * shade, IncidentShadow = arena.IncidentShadow * shade,
        };
    }

    /// <summary>Składa ikonę z obrazu na czarnym i na białym tle.</summary>
    private static TextureImage Finish(TextureImage dark, TextureImage bright, int size)
    {
        var side = dark.Width;
        var scale = side / size;
        var alpha = new float[side * side];
        var inset = (int)MathF.Round(Math.Max(Inset * size, ThinnestOutline) * scale);
        for (var y = inset; y < side - inset; y++)
            for (var x = inset; x < side - inset; x++)
            {
                var at = (y * side + x) * 4;
                var through = bright.Pixels[at] - dark.Pixels[at] + bright.Pixels[at + 1] - dark.Pixels[at + 1] + bright.Pixels[at + 2] - dark.Pixels[at + 2];
                alpha[y * side + x] = Math.Clamp(1 - through / (3 * 255f), 0, 1);
            }
        var outline = Spread(alpha, side, Math.Max(Outline * size, ThinnestOutline) * scale);

        // Kolory na czarnym tle są już pomnożone przez krycie, a czarny obrys nic do nich nie dodaje.
        var result = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var (color, covered) = (Vector3.Zero, 0f);
                for (var row = y * scale; row < (y + 1) * scale; row++)
                    for (var column = x * scale; column < (x + 1) * scale; column++)
                    {
                        var at = row * side + column;
                        covered += Math.Max(alpha[at], outline[at]);
                        if (alpha[at] > 0)
                            color += new Vector3(dark.Pixels[at * 4], dark.Pixels[at * 4 + 1], dark.Pixels[at * 4 + 2]);
                    }
                if (covered < 0.5f / 255)
                    continue;
                color /= covered;
                var to = (y * size + x) * 4;
                (result[to], result[to + 1], result[to + 2], result[to + 3]) = (Round(color.X), Round(color.Y), Round(color.Z), Round(covered / (scale * scale) * 255));
            }
        return new(size, size, result);

        static byte Round(float value) => (byte)Math.Clamp(MathF.Round(value), 0, 255);
    }

    /// <summary>Krycie obrysu: pełne do tej odległości od postaci, z wygładzonym brzegiem.</summary>
    private static float[] Spread(float[] alpha, int side, float radius)
    {
        const float solid = 0.5f;
        var reach = (int)MathF.Ceiling(radius) + 1;
        // Najpierw odległość w kolumnach, potem z nich najmniejsza w wierszach. Daje to samo co sprawdzanie całego koła, a trwa krócej.
        var columns = new int[side * side];
        Parallel.For(0, side, x =>
        {
            var last = -side;
            for (var y = 0; y < side; y++)
                columns[y * side + x] = y - (last = alpha[y * side + x] >= solid ? y : last);
            last = 2 * side;
            for (var y = side - 1; y >= 0; y--)
                columns[y * side + x] = Math.Min(columns[y * side + x], (last = alpha[y * side + x] >= solid ? y : last) - y);
        });
        var result = new float[side * side];
        Parallel.For(0, side, y =>
        {
            for (var x = 0; x < side; x++)
            {
                var nearest = float.MaxValue;
                for (var other = Math.Max(0, x - reach); other <= Math.Min(side - 1, x + reach); other++)
                    if (columns[y * side + other] <= reach)
                        nearest = Math.Min(nearest, (other - x) * (other - x) + columns[y * side + other] * columns[y * side + other]);
                result[y * side + x] = Math.Clamp(radius + 0.5f - MathF.Sqrt(nearest), 0, 1);
            }
        });
        return result;
    }
}
