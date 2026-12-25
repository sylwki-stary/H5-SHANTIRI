using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Zmienia kolory własnej części w kopii jej tekstur. To pomoc edytora, a nie zachowanie gry: gra dostaje gotową teksturę. Tekstur z gry nie
/// rusza, bo używają ich też inne modele.
/// </summary>
internal static class PartDyer
{
    // Barwy bliższe niż pierwsza wartość to ten sam kolor. Do drugiej zmiana słabnie, żeby na przejściach nie było ostrych plam.
    private const float SameHue = 25, OtherHue = 45;
    private const int HueStep = 10, MaxColors = 4;

    /// <summary>Kolor, który zajmuje mniejszą część powierzchni, to tylko szczegół.</summary>
    private const float SmallShare = 0.06f;

    public static bool CanDye(ReadyPart part) => part.Images.Count > 0;

    /// <summary>Główne kolory części, od największego. Liczy się tylko to, co widać na siatce, a nie puste miejsca tekstury.</summary>
    public static PartColor[] FindColors(ReadyPart part)
    {
        var pixels = new List<(Vector3 Color, float Weight)>();
        foreach (var group in part.Meshes.GroupBy(mesh => mesh.Material).Where(group => part.Materials[group.Key].Image >= 0))
        {
            var image = PngFile.Read(part.Images[part.Materials[group.Key].Image].File);
            foreach (var mesh in group)
                foreach (var corners in mesh.Indices.Chunk(3))
                {
                    var (a, b, c) = (mesh.Vertices[corners[0]], mesh.Vertices[corners[1]], mesh.Vertices[corners[2]]);
                    var area = Vector3.Cross(b.Position - a.Position, c.Position - a.Position).Length();
                    const int steps = 5;
                    for (var i = 0; i < steps; i++)
                        for (var k = 0; k < steps - i; k++)
                        {
                            var (u, v) = ((i + 1 / 3f) / steps, (k + 1 / 3f) / steps);
                            pixels.Add((Read(image, a.Texture * (1 - u - v) + b.Texture * u + c.Texture * v), area));
                        }
                }
        }
        var total = pixels.Sum(pixel => pixel.Weight);
        if (total <= 0)
            return [];
        var found = new List<(float? Hue, PartColor Color)>();
        Add(null);
        foreach (var (hue, _) in Enumerable.Range(0, 360 / HueStep).Select(step => (float)step * HueStep).Select(hue => (Hue: hue, Weight: pixels.Sum(pixel => pixel.Weight * FindShare(pixel.Color, hue))))
            .OrderByDescending(entry => entry.Weight))
            if (found.All(known => known.Hue is not { } other || FindDistance(hue, other) > OtherHue))
                Add(hue);
        return [.. found.Select(entry => entry.Color).OrderByDescending(color => color.Share).Take(MaxColors)];

        void Add(float? hue)
        {
            var (sum, weight) = (Vector3.Zero, 0f);
            foreach (var pixel in pixels)
            {
                var share = pixel.Weight * FindShare(pixel.Color, hue);
                (sum, weight) = (sum + pixel.Color * share, weight + share);
            }
            if (weight < SmallShare * total)
                return;
            var color = new PartColor(KitDye.Format(sum / weight), weight / total);
            // Sam skraj sąsiedniego koloru to nie osobny kolor.
            if (hue is { } wanted && (FindHue(KitDye.Parse(color.Color)) is not { } own || FindDistance(own, wanted) > SameHue / 2 || found.Any(known => known.Hue is { } other && FindDistance(own, other) <= OtherHue)))
                return;
            found.Add((hue, color));
        }
    }

    public static ReadyPart Dye(ReadyPart part, IReadOnlyList<KitDye> dyes)
    {
        (float? Hue, float Light, Vector3 Target)[] changes = [.. dyes.Select(dye => (FindHue(KitDye.Parse(dye.Source)), Math.Max(0.01f, FindLight(KitDye.Parse(dye.Source))), KitDye.Parse(dye.Target)))];
        // Nazwa mówi, jaki to kolor, więc kopie części w innych kolorach nie nadpisują sobie tekstur w modzie.
        var suffix = string.Concat(dyes.Select(dye => $"_{dye.Target.TrimStart('#')}"));
        var (materials, images, looks) = (part.Materials.ToArray(), part.Images.ToArray(), part.Looks.ToArray());
        for (var number = 0; number < materials.Length; number++)
        {
            if (materials[number].Image is not (>= 0 and var file))
                continue;
            var image = Change(PngFile.Read(part.Images[file].File), changes);
            materials[number] = materials[number] with { Name = materials[number].Name + suffix, Game = materials[number].Game is { } game ? game with { IsRepainted = true } : null };
            images[file] = new(materials[number].Name, PngFile.Write(image));
            var levels = DdsReader.ReadLevels(DdsWriter.Write(image, DdsWriter.ChooseFormat(image)));
            foreach (var (index, mesh) in part.Meshes.Index())
                if (mesh.Material == number)
                    looks[index] = looks[index] with { Texture = looks[index].Texture! with { Levels = levels } };
        }
        return part with { Materials = materials, Images = images, Looks = looks };
    }

    private static TextureImage Change(TextureImage image, (float? Hue, float Light, Vector3 Target)[] changes)
    {
        var pixels = (byte[])image.Pixels.Clone();
        Parallel.For(0, image.Height, y =>
        {
            for (var i = y * image.Width * 4; i < (y + 1) * image.Width * 4; i += 4)
            {
                var color = new Vector3(pixels[i + 2], pixels[i + 1], pixels[i]) / 255;
                var (light, result) = (FindLight(color), color);
                foreach (var change in changes)
                    // Jaśniejsze i ciemniejsze miejsca tkaniny zostają tyle samo razy jaśniejsze i ciemniejsze.
                    result += (change.Target * (light / change.Light) - color) * FindShare(color, change.Hue);
                result = Vector3.Round(Vector3.Clamp(result, Vector3.Zero, Vector3.One) * 255);
                (pixels[i], pixels[i + 1], pixels[i + 2]) = ((byte)result.Z, (byte)result.Y, (byte)result.X);
            }
        });
        return image with { Pixels = pixels };
    }

    private static Vector3 Read(TextureImage image, Vector2 place)
    {
        var (x, y) = ((int)((place.X - MathF.Floor(place.X)) * image.Width), (int)((place.Y - MathF.Floor(place.Y)) * image.Height));
        var i = (Math.Min(y, image.Height - 1) * image.Width + Math.Min(x, image.Width - 1)) * 4;
        return new Vector3(image.Pixels[i + 2], image.Pixels[i + 1], image.Pixels[i]) / 255;
    }

    /// <summary>Jak bardzo piksel należy do koloru, od 0 do 1.</summary>
    /// <param name="hue">Barwa w stopniach albo null, gdy chodzi o szarości, na przykład stal.</param>
    private static float FindShare(Vector3 color, float? hue)
    {
        var (own, saturation, value) = KitDye.ToHsv(color);
        // Barwa prawie czarnego i prawie szarego piksela jest przypadkowa.
        var strength = Smooth((saturation - 0.15f) / 0.2f) * Smooth(value * saturation / 0.04f);
        return hue is { } wanted ? strength * (1 - Smooth((FindDistance(own, wanted) - SameHue) / (OtherHue - SameHue))) : 1 - strength;
    }

    private static float? FindHue(Vector3 color) => KitDye.ToHsv(color) is var (hue, saturation, _) && saturation > 0.25f ? hue : null;

    private static float FindDistance(float a, float b) => Math.Abs((a - b + 540) % 360 - 180);

    private static float FindLight(Vector3 color) => Vector3.Dot(color, new(0.299f, 0.587f, 0.114f));

    private static float Smooth(float value) => Math.Clamp(value, 0, 1) is var x ? x * x * (3 - 2 * x) : 0;
}
