using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Zmienia kolory części w kopii jej tekstur. To pomoc edytora, a nie zachowanie gry: gra dostaje gotową teksturę. Tekstura z gry zostaje
/// nietknięta także w modzie, bo używają jej też inne części i modele.
/// </summary>
internal static class PartDyer
{
    // Barwy bliższe niż pierwsza wartość to ten sam kolor. Do drugiej zmiana słabnie, żeby na przejściach nie było ostrych plam.
    private const float SameHue = 25, OtherHue = 45;
    private const int HueStep = 10, MaxColors = 4;

    /// <summary>Kolor, który zajmuje mniejszą część powierzchni, to tylko szczegół.</summary>
    private const float SmallShare = 0.06f;

    /// <summary>Mniejszego fragmentu nie ma na liście, bo trudno go rozpoznać na obrazku.</summary>
    private const float SmallFragment = 0.02f;
    private const int MaxFragments = 12;

    /// <summary>Gdy lista obejmuje mniejszą część powierzchni, tekstura jest pocięta przypadkowo, a nie według materiałów, i podział by nie pomógł.</summary>
    private const float EnoughFragments = 0.75f;

    /// <summary>Mapy obrazów części, według numeru materiału. Materiał bez obrazu jej nie ma.</summary>
    public static Dictionary<int, TextureMap> CreateMaps(ReadyPart part) => part.Meshes.GroupBy(mesh => mesh.Material).Where(group => part.Materials[group.Key].Image >= 0)
        .ToDictionary(group => group.Key, group => CreateMap(part, group.Key, [.. group]));

    private static TextureMap CreateMap(ReadyPart part, int material, ImportedPart[] meshes)
    {
        var image = PngFile.Read(part.Images[part.Materials[material].Image].File);
        return new(meshes, image.Width, image.Height);
    }

    /// <param name="known">Wskazane już miejsca. Fragment, w którym leży takie miejsce, nadal się od niego nazywa.</param>
    public static PartFragment[] FindFragments(ReadyPart part, IReadOnlyDictionary<int, TextureMap> maps, IReadOnlyList<TextureSpot> known)
    {
        var found = new List<(TextureSpot Spot, float Area, int Material, int Number)>();
        foreach (var group in part.Meshes.GroupBy(mesh => mesh.Material).Where(group => maps.ContainsKey(group.Key)))
        {
            var map = maps[group.Key];
            var (areas, best) = (new float[map.Count], new (float Area, Vector2 Center)[map.Count]);
            foreach (var (number, mesh) in group.Index())
                for (var triangle = 0; triangle < mesh.Indices.Length / 3; triangle++)
                {
                    var fragment = map.Find(number, triangle);
                    var (a, b, c) = (mesh.Vertices[mesh.Indices[triangle * 3]], mesh.Vertices[mesh.Indices[triangle * 3 + 1]], mesh.Vertices[mesh.Indices[triangle * 3 + 2]]);
                    areas[fragment] += Vector3.Cross(b.Position - a.Position, c.Position - a.Position).Length();
                    var (side, other) = (b.Texture - a.Texture, c.Texture - a.Texture);
                    if (Math.Abs(side.X * other.Y - side.Y * other.X) is var area && area >= best[fragment].Area)
                        best[fragment] = (area, (a.Texture + b.Texture + c.Texture) / 3);
                }
            for (var number = 0; number < map.Count; number++)
                found.Add((known.FirstOrDefault(spot => spot.Material == group.Key && map.Find(new Vector2(spot.X, spot.Y)) == number)
                    ?? CreateSpot(group.Key, best[number].Center), areas[number], group.Key, number));
        }
        var total = found.Sum(fragment => fragment.Area);
        var large = found.Where(fragment => fragment.Area >= SmallFragment * total).OrderByDescending(fragment => fragment.Area).Take(MaxFragments).ToArray();
        return large.Length < 2 || large.Sum(fragment => fragment.Area) < EnoughFragments * total ? [] : [.. large
            .Select(fragment => new PartFragment(fragment.Spot, fragment.Area / total, maps[fragment.Material].Cut(PngFile.Read(part.Images[part.Materials[fragment.Material].Image].File), fragment.Number)))];
    }

    public static TextureSpot CreateSpot(int material, Vector2 place) => new(material, place.X - MathF.Floor(place.X), place.Y - MathF.Floor(place.Y));

    /// <summary>Główne kolory części, od największego. Liczy się tylko to, co widać na siatce, a nie puste miejsca tekstury.</summary>
    /// <param name="spot">Fragment albo null, gdy chodzi o całą część.</param>
    public static PartColor[] FindColors(ReadyPart part, IReadOnlyDictionary<int, TextureMap> maps, TextureSpot? spot)
    {
        var wanted = spot is null || !maps.TryGetValue(spot.Material, out var chosen) ? -1 : chosen.Find(new Vector2(spot.X, spot.Y));
        if (spot is not null && wanted < 0)
            return []; // Cięcie zabrało części ten fragment.

        var pixels = new List<(Vector3 Color, float Weight)>();
        foreach (var group in part.Meshes.GroupBy(mesh => mesh.Material).Where(group => maps.ContainsKey(group.Key) && (spot is null || spot.Material == group.Key)))
        {
            var image = PngFile.Read(part.Images[part.Materials[group.Key].Image].File);
            foreach (var (number, mesh) in group.Index())
                foreach (var (triangle, corners) in mesh.Indices.Chunk(3).Index())
                {
                    if (spot is not null && maps[group.Key].Find(number, triangle) != wanted)
                        continue;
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
            if (hue is { } looked && (FindHue(KitDye.Parse(color.Color)) is not { } own || FindDistance(own, looked) > SameHue / 2 || found.Any(known => known.Hue is { } other && FindDistance(own, other) <= OtherHue)))
                return;
            found.Add((hue, color));
        }
    }

    /// <summary>
    /// Nowa siatka tej samej części pokazuje trochę inny kawałek tekstury, więc jej średnie kolory też są trochę inne. Zmiana koloru dostaje jego nową
    /// wartość, bo inaczej okno nie wiedziałoby, że ten kolor jest już zmieniony.
    /// </summary>
    /// <param name="find">Kolory fragmentu albo całej części.</param>
    public static IReadOnlyList<KitDye> Follow(IReadOnlyList<KitDye> dyes, Func<TextureSpot?, IReadOnlyList<PartColor>> find)
    {
        const float same = 0.2f; // Odległość w RGB od 0 do 1.
        var colors = dyes.Select(dye => dye.Spot).Distinct().Select(spot => (Spot: spot, Colors: find(spot))).ToArray();
        var moved = dyes.ToArray();
        for (var i = 0; i < moved.Length; i++)
        {
            var (dye, source) = (moved[i], KitDye.Parse(moved[i].Source));
            var known = colors.First(entry => entry.Spot == dye.Spot).Colors.Select(color => color.Color).ToArray();
            if (known.Contains(dye.Source))
                continue;
            var nearest = known.Where(color => !moved.Any(other => other.Spot == dye.Spot && other.Source == color)).Select(color => (Color: color, Value: KitDye.Parse(color)))
                .Where(color => IsSameHue(color.Value, source) && Vector3.Distance(color.Value, source) <= same).OrderBy(color => Vector3.Distance(color.Value, source)).FirstOrDefault();
            if (nearest.Color is not null)
                moved[i] = dye with { Source = nearest.Color };
        }
        return moved.SequenceEqual(dyes) ? dyes : moved;

        static bool IsSameHue(Vector3 a, Vector3 b) => (FindHue(a), FindHue(b)) switch
        {
            (null, null) => true,
            ({ } hue, { } other) => FindDistance(hue, other) <= SameHue,
            _ => false,
        };
    }

    /// <param name="original">Część przed dołożeniem obrazów z gry. Materiał, którego nowe kolory nie dotyczą, zostaje z niej, więc nie dostaje kopii tekstury.</param>
    public static ReadyPart Dye(ReadyPart original, ReadyPart part, IReadOnlyDictionary<int, TextureMap> maps, IReadOnlyList<KitDye> dyes)
    {
        var whole = Read(dyes.Where(dye => dye.Spot is null));
        // Nazwa mówi, jaki to kolor, więc kopie części w innych kolorach nie nadpisują sobie tekstur w modzie.
        var suffix = string.Concat(dyes.Select(dye => $"_{dye.Target.TrimStart('#')}"));
        var (materials, images, looks) = (part.Materials.ToArray(), part.Images.ToArray(), part.Looks.ToArray());
        for (var number = 0; number < materials.Length; number++)
        {
            if (materials[number].Image is not (>= 0 and var file))
                continue;
            var before = PngFile.Read(part.Images[file].File);
            var fragments = new Dictionary<int, ColorChange[]>();
            if (maps.TryGetValue(number, out var map))
                foreach (var group in dyes.Where(dye => dye.Spot?.Material == number).GroupBy(dye => map.Find(new Vector2(dye.Spot!.X, dye.Spot.Y))).Where(group => group.Key >= 0))
                    fragments.Add(group.Key, Read(group));
            var image = Change(before, whole, fragments, fragments.Count > 0 ? map!.FindWithMargin() : []);
            if (image.Pixels.AsSpan().SequenceEqual(before.Pixels))
            {
                materials[number] = original.Materials[number];
                continue;
            }
            materials[number] = materials[number] with { Name = materials[number].Name + suffix, Game = materials[number].Game is { } game ? game with { IsRepainted = true } : null };
            images[file] = new(materials[number].Name, PngFile.Write(image));
            var levels = DdsReader.ReadLevels(DdsWriter.Write(image, DdsWriter.ChooseFormat(image)));
            foreach (var (index, mesh) in part.Meshes.Index())
                if (mesh.Material == number)
                    looks[index] = looks[index] with { Texture = looks[index].Texture! with { Levels = levels } };
        }
        return part with { Materials = materials, Images = images, Looks = looks };
    }

    /// <param name="Hue">Barwa zmienianego koloru albo null, gdy to szarość.</param>
    /// <param name="Light">Jego jasność.</param>
    private readonly record struct ColorChange(float? Hue, float Light, Vector3 Target);

    private static ColorChange[] Read(IEnumerable<KitDye> dyes) =>
        [.. dyes.Select(dye => new ColorChange(FindHue(KitDye.Parse(dye.Source)), Math.Max(0.01f, FindLight(KitDye.Parse(dye.Source))), KitDye.Parse(dye.Target)))];

    /// <param name="whole">Zmiany całej części.</param>
    /// <param name="fragments">Zmiany fragmentów, według numeru.</param>
    /// <param name="owners">Fragment każdego piksela. Puste, gdy żaden nie ma własnych zmian.</param>
    private static TextureImage Change(TextureImage image, ColorChange[] whole, Dictionary<int, ColorChange[]> fragments, int[] owners)
    {
        var pixels = (byte[])image.Pixels.Clone();
        Parallel.For(0, image.Height, y =>
        {
            for (var i = y * image.Width * 4; i < (y + 1) * image.Width * 4; i += 4)
            {
                var color = new Vector3(pixels[i + 2], pixels[i + 1], pixels[i]) / 255;
                var (light, result) = (FindLight(color), color);
                foreach (var change in owners.Length > 0 && fragments.TryGetValue(owners[i / 4], out var own) ? own : whole)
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
