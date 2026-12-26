using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Trójkąty z miejscami na teksturze, po których maluje się pędzlem albo na które trafia obrazek.</summary>
internal sealed record PaintSurface(Vector3[] Places, Vector3[] Normals, Vector2[] Textures, int[] Indices)
{
    public static PaintSurface Create(IEnumerable<ImportedPart> meshes) => Join([.. meshes.Select(mesh => (mesh.Vertices.Select(vertex => (vertex.Position, vertex.Normal, vertex.Texture)), (IEnumerable<int>)mesh.Indices))]);

    public static PaintSurface Create(IEnumerable<MeshPart> meshes) => Join([.. meshes.Select(mesh => (mesh.Vertices.Select(vertex => (vertex.Position, vertex.Normal, vertex.Texture)), mesh.Indices.Select(index => (int)index)))]);

    private static PaintSurface Join((IEnumerable<(Vector3 Place, Vector3 Normal, Vector2 Texture)> Vertices, IEnumerable<int> Indices)[] meshes)
    {
        var (vertices, indices) = (new List<(Vector3 Place, Vector3 Normal, Vector2 Texture)>(), new List<int>());
        foreach (var mesh in meshes)
        {
            var first = vertices.Count;
            vertices.AddRange(mesh.Vertices);
            indices.AddRange(mesh.Indices.Select(index => index + first));
        }
        return new([.. vertices.Select(vertex => vertex.Place)], [.. vertices.Select(vertex => vertex.Normal)], [.. vertices.Select(vertex => vertex.Texture)], [.. indices]);
    }

    /// <summary>Kierunek ściany pomnożony przez jej powierzchnię. O stronie decydują normalne, bo w grze i po odbiciu kolejność wierzchołków bywa różna.</summary>
    /// <param name="corner">Numer pierwszego rogu trójkąta w <see cref="Indices"/>.</param>
    public Vector3 FindFace(int corner)
    {
        var (a, b, c) = (Indices[corner], Indices[corner + 1], Indices[corner + 2]);
        var face = Vector3.Cross(Places[b] - Places[a], Places[c] - Places[a]);
        return Vector3.Dot(face, Normals[a] + Normals[b] + Normals[c]) < 0 ? -face : face;
    }
}

/// <summary>
/// Maluje po modelu: przelicza miejsce w przestrzeni na piksele tekstury. Wynik jest osobnym obrazem z przezroczystością, więc tekstura z gry
/// zostaje nietknięta. To pomoc edytora, a nie zachowanie gry: gra dostaje gotową teksturę.
/// </summary>
internal static class PartPainter
{
    // Na mniejszej teksturze obrazek i cienki pędzel byłyby rozmazane, więc jej kopia dostaje boki dwa razy dłuższe.
    private const int SmallTexture = 512, LargestDecal = 2048;

    // Karta graficzna miesza sąsiednie piksele, więc kolor musi wyjść trochę poza trójkąt.
    private const float Margin = 1.5f;

    // Ściana ustawiona prawie bokiem do obrazka rozciągałaby go w smugi.
    private const float LeastFacing = 0.15f, FullFacing = 0.4f;

    /// <summary>Rozmiar obrazu, na którym maluje się po teksturze tej wielkości.</summary>
    public static (int Width, int Height) FindSize(int width, int height) => Math.Max(width, height) <= SmallTexture ? (width * 2, height * 2) : (width, height);

    /// <summary>Czy w zasięgu pędzla jest jakiś trójkąt.</summary>
    public static bool Reaches(PaintSurface surface, Vector3 center, float radius)
    {
        for (var i = 0; i < surface.Indices.Length; i += 3)
            if (IsNear(surface.Places[surface.Indices[i]], surface.Places[surface.Indices[i + 1]], surface.Places[surface.Indices[i + 2]], center, radius))
                return true;
        return false;
    }

    private static bool IsNear(Vector3 a, Vector3 b, Vector3 c, Vector3 center, float radius) =>
        Vector3.DistanceSquared(Vector3.Clamp(center, Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c))), center) <= radius * radius;

    /// <summary>Nakłada na maskę pociągnięcia jedno miejsce pędzla.</summary>
    /// <param name="mask">Krycie każdego piksela, od 0 do 255. Zostaje większe, więc kolejne miejsca się nie nakładają.</param>
    /// <returns>Czy pędzel czegoś dotknął.</returns>
    public static bool Dab(PaintSurface surface, byte[] mask, int width, int height, Vector3 center, Vector3 facing, float radius, float softness)
    {
        var isTouched = false;
        var hard = radius * (1 - Math.Clamp(softness, 0, 1));
        for (var i = 0; i < surface.Indices.Length; i += 3)
        {
            var (a, b, c) = (surface.Places[surface.Indices[i]], surface.Places[surface.Indices[i + 1]], surface.Places[surface.Indices[i + 2]]);
            if (!IsNear(a, b, c, center, radius) || Vector3.Dot(surface.FindFace(i), facing) <= 0)
                continue; // Druga strona tarczy zostaje czysta.
            Fill(surface, i, width, height, (pixel, share) =>
            {
                var away = Vector3.Distance(a * share.X + b * share.Y + c * share.Z, center);
                if (away >= radius)
                    return;
                var strength = away <= hard ? 1 : Smooth((radius - away) / (radius - hard));
                var value = (byte)MathF.Round(strength * 255);
                if (value > mask[pixel])
                    (mask[pixel], isTouched) = (value, true);
            });
        }
        return isTouched;
    }

    /// <summary>Obraz po pociągnięciu pędzla.</summary>
    public static TextureImage Paint(TextureImage before, byte[] mask, KitBrush brush)
    {
        var pixels = (byte[])before.Pixels.Clone();
        var color = KitDye.Parse(brush.Color) * 255;
        for (var pixel = 0; pixel < mask.Length; pixel++)
            if (mask[pixel] > 0)
                if (brush.IsErasing)
                    pixels[pixel * 4 + 3] = (byte)MathF.Round(pixels[pixel * 4 + 3] * (1 - mask[pixel] / 255f * brush.Opacity));
                else
                    Blend(pixels.AsSpan(pixel * 4, 4), color.Z, color.Y, color.X, mask[pixel] / 255f * brush.Opacity);
        return before with { Pixels = pixels };
    }

    /// <summary>Kładzie obrazek na każdej ścianie, która jest do niego zwrócona, także po drugiej stronie szwu tekstury.</summary>
    /// <param name="layer">Obraz z przezroczystością, na który trafia wynik.</param>
    /// <param name="normal">W tę stronę zwrócony jest obrazek.</param>
    /// <param name="up">Góra obrazka, prostopadła do <paramref name="normal"/>.</param>
    /// <param name="isFlipped">Obrazek odbity jak w lustrze.</param>
    public static void Stamp(PaintSurface surface, TextureImage layer, TextureImage picture, Vector3 center, Vector3 normal, Vector3 up, float size, float opacity, bool isFlipped)
    {
        var right = Vector3.Cross(up, normal) * (isFlipped ? -1 : 1);
        var (halfWidth, halfHeight) = (size / 2, size / 2 * picture.Height / picture.Width);
        var depth = Math.Max(halfWidth, halfHeight);
        // Duży obrazek zmniejszony do kilku pikseli tekstury migotałby, więc bierze się z niego średnią.
        var levels = CreateLevels(picture);
        for (var i = 0; i < surface.Indices.Length; i += 3)
        {
            var (a, b, c) = (surface.Places[surface.Indices[i]] - center, surface.Places[surface.Indices[i + 1]] - center, surface.Places[surface.Indices[i + 2]] - center);
            var face = surface.FindFace(i);
            var facing = Vector3.Dot(face, normal) / Math.Max(1e-20f, face.Length());
            if (facing <= LeastFacing)
                continue;
            var (first, second, third) = (Project(a), Project(b), Project(c));
            var (min, max) = (Vector3.Min(first, Vector3.Min(second, third)), Vector3.Max(first, Vector3.Max(second, third)));
            if (min.X > 1 || max.X < 0 || min.Y > 1 || max.Y < 0 || min.Z > depth || max.Z < -depth)
                continue;
            var strength = opacity * Smooth((facing - LeastFacing) / (FullFacing - LeastFacing));
            var level = levels[FindLevel(surface, i, layer, levels, first, second, third)];
            Fill(surface, i, layer.Width, layer.Height, (pixel, share) =>
            {
                var at = first * share.X + second * share.Y + third * share.Z;
                if (at.X < 0 || at.X >= 1 || at.Y < 0 || at.Y >= 1 || Math.Abs(at.Z) > depth)
                    return;
                var color = Read(level, at.X, at.Y, isCut: true);
                Blend(layer.Pixels.AsSpan(pixel * 4, 4), color.X, color.Y, color.Z, color.W / 255 * strength);
            });
        }

        // Miejsce na obrazku od 0 do 1 i odległość od jego płaszczyzny.
        Vector3 Project(Vector3 place) => new(0.5f + Vector3.Dot(place, right) / (2 * halfWidth), 0.5f - Vector3.Dot(place, up) / (2 * halfHeight), Vector3.Dot(place, normal));
    }

    /// <summary>Tekstura z nałożonym obrazem. Jej własna przezroczystość zostaje, bo wycina kształt.</summary>
    public static TextureImage Merge(TextureImage image, TextureImage layer)
    {
        var (width, height) = (Math.Max(image.Width, layer.Width), Math.Max(image.Height, layer.Height));
        (image, layer) = (Resize(image, width, height), Resize(layer, width, height, isCut: true));
        var pixels = (byte[])image.Pixels.Clone();
        Parallel.For(0, height, y =>
        {
            for (var i = y * width * 4; i < (y + 1) * width * 4; i += 4)
                if (layer.Pixels[i + 3] is > 0 and var cover)
                    for (var channel = 0; channel < 3; channel++)
                        pixels[i + channel] = (byte)((pixels[i + channel] * (255 - cover) + layer.Pixels[i + channel] * cover + 127) / 255);
        });
        return new(width, height, pixels);
    }

    public static TextureImage CreateLayer(int width, int height) => new(width, height, new byte[width * height * 4]);

    public static bool IsEmpty(TextureImage layer) => !Enumerable.Range(0, layer.Pixels.Length / 4).Any(pixel => layer.Pixels[pixel * 4 + 3] > 0);

    /// <summary>Ten sam obraz w innym rozmiarze, z łagodnymi przejściami.</summary>
    /// <param name="isCut">Krycie wycina kształt, więc kolor przezroczystych pikseli się nie liczy.</param>
    public static TextureImage Resize(TextureImage image, int width, int height, bool isCut = false)
    {
        if (image.Width == width && image.Height == height)
            return image;
        var pixels = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                var color = Read(image, (x + 0.5f) / width, (y + 0.5f) / height, isCut);
                var at = (y * width + x) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = ((byte)(color.X + 0.5f), (byte)(color.Y + 0.5f), (byte)(color.Z + 0.5f), (byte)(color.W + 0.5f));
            }
        });
        return new(width, height, pixels);
    }

    /// <summary>Obrazek do naklejania. Większy niż największa tekstura nic by nie dał.</summary>
    public static TextureImage Limit(TextureImage picture)
    {
        while (Math.Max(picture.Width, picture.Height) > LargestDecal)
            picture = Halve(picture);
        return picture;
    }

    private static int FindLevel(PaintSurface surface, int corner, TextureImage layer, IReadOnlyList<TextureImage> levels, Vector3 a, Vector3 b, Vector3 c)
    {
        var (u, v, w) = (surface.Textures[surface.Indices[corner]], surface.Textures[surface.Indices[corner + 1]], surface.Textures[surface.Indices[corner + 2]]);
        var texels = Math.Abs((v.X - u.X) * (w.Y - u.Y) - (v.Y - u.Y) * (w.X - u.X)) * layer.Width * layer.Height;
        var source = Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) * levels[0].Width * levels[0].Height;
        return texels <= 0 ? levels.Count - 1 : Math.Clamp((int)MathF.Round(MathF.Log2(Math.Max(1, source / texels)) / 2), 0, levels.Count - 1);
    }

    private static List<TextureImage> CreateLevels(TextureImage picture)
    {
        var levels = new List<TextureImage> { picture };
        while (Math.Min(levels[^1].Width, levels[^1].Height) >= 8)
            levels.Add(Halve(levels[^1]));
        return levels;
    }

    private static TextureImage Halve(TextureImage image)
    {
        var (width, height) = (image.Width / 2, image.Height / 2);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var (sum, cover) = (Vector3.Zero, 0f);
                foreach (var (stepX, stepY) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
                {
                    var from = ((y * 2 + stepY) * image.Width + x * 2 + stepX) * 4;
                    var alpha = image.Pixels[from + 3];
                    (sum, cover) = (sum + new Vector3(image.Pixels[from], image.Pixels[from + 1], image.Pixels[from + 2]) * alpha, cover + alpha);
                }
                // Kolor przezroczystych pikseli jest przypadkowy, więc się nie liczy.
                var color = cover > 0 ? sum / cover : Vector3.Zero;
                var at = (y * width + x) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = ((byte)(color.X + 0.5f), (byte)(color.Y + 0.5f), (byte)(color.Z + 0.5f), (byte)(cover / 4 + 0.5f));
            }
        return new(width, height, pixels);
    }

    /// <summary>Kolor z czterech sąsiednich pikseli. Kolejność kanałów jak w obrazie: niebieski, zielony, czerwony, krycie.</summary>
    private static Vector4 Read(TextureImage image, float u, float v, bool isCut)
    {
        var (x, y) = (Math.Clamp(u * image.Width - 0.5f, 0, image.Width - 1), Math.Clamp(v * image.Height - 0.5f, 0, image.Height - 1));
        var (left, top) = ((int)x, (int)y);
        var (right, bottom) = (Math.Min(left + 1, image.Width - 1), Math.Min(top + 1, image.Height - 1));
        var color = Vector4.Lerp(Vector4.Lerp(Get(left, top), Get(right, top), x - left), Vector4.Lerp(Get(left, bottom), Get(right, bottom), x - left), y - top);
        return isCut && color.W > 0 ? new(new Vector3(color.X, color.Y, color.Z) * (255 / color.W), color.W) : color;

        Vector4 Get(int column, int row)
        {
            var at = (row * image.Width + column) * 4;
            var alpha = image.Pixels[at + 3];
            var weight = isCut ? alpha / 255f : 1;
            return new(image.Pixels[at] * weight, image.Pixels[at + 1] * weight, image.Pixels[at + 2] * weight, alpha);
        }
    }

    /// <summary>Kładzie kolor na przezroczystym obrazie.</summary>
    private static void Blend(Span<byte> pixel, float blue, float green, float red, float strength)
    {
        var below = pixel[3] / 255f * (1 - strength);
        var total = strength + below;
        if (total <= 0)
            return;
        pixel[0] = (byte)MathF.Round((blue * strength + pixel[0] * below) / total);
        pixel[1] = (byte)MathF.Round((green * strength + pixel[1] * below) / total);
        pixel[2] = (byte)MathF.Round((red * strength + pixel[2] * below) / total);
        pixel[3] = (byte)MathF.Round(total * 255);
    }

    /// <summary>Piksele tekstury pod trójkątem i tuż obok niego, razem z udziałami wierzchołków. Miejsca poza teksturą zawijają się, tak jak w grze.</summary>
    private static void Fill(PaintSurface surface, int corner, int width, int height, Action<int, Vector3> paint)
    {
        var size = new Vector2(width, height);
        var (a, b, c) = (surface.Textures[surface.Indices[corner]] * size, surface.Textures[surface.Indices[corner + 1]] * size, surface.Textures[surface.Indices[corner + 2]] * size);
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (!float.IsFinite(area) || Math.Abs(area) < 1e-6f)
            return;
        var (min, max) = (Vector2.Min(a, Vector2.Min(b, c)) - new Vector2(Margin), Vector2.Max(a, Vector2.Max(b, c)) + new Vector2(Margin));
        // Odległość od boku w pikselach to udział wierzchołka pomnożony przez wysokość trójkąta.
        var heights = new Vector3(Math.Abs(area) / Math.Max(1e-3f, Vector2.Distance(b, c)), Math.Abs(area) / Math.Max(1e-3f, Vector2.Distance(c, a)), Math.Abs(area) / Math.Max(1e-3f, Vector2.Distance(a, b)));
        for (var y = (int)MathF.Floor(min.Y); y <= max.Y; y++)
            for (var x = (int)MathF.Floor(min.X); x <= max.X; x++)
            {
                var point = new Vector2(x + 0.5f, y + 0.5f);
                var second = ((point.X - a.X) * (c.Y - a.Y) - (point.Y - a.Y) * (c.X - a.X)) / area;
                var third = ((b.X - a.X) * (point.Y - a.Y) - (b.Y - a.Y) * (point.X - a.X)) / area;
                var share = new Vector3(1 - second - third, second, third);
                if (share.X * heights.X < -Margin || share.Y * heights.Y < -Margin || share.Z * heights.Z < -Margin)
                    continue;
                // Poza trójkątem liczy się jego najbliższe miejsce.
                var inside = Vector3.Max(share, Vector3.Zero);
                paint(Wrap(y, height) * width + Wrap(x, width), inside / (inside.X + inside.Y + inside.Z));
            }

        static int Wrap(int value, int size) => (value % size + size) % size;
    }

    private static float Smooth(float value) => Math.Clamp(value, 0, 1) is var x ? x * x * (3 - 2 * x) : 0;
}
