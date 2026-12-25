using System.Globalization;
using System.Numerics;

namespace Shantiri.Core;

/// <summary>Zmiana jednego koloru części na inny. Cienie, brud i wzór tkaniny zostają. Kolory są zapisane jak w sieci, na przykład #1f5b78.</summary>
/// <param name="Source">Średni kolor z tekstury części.</param>
/// <param name="Target">Nowy średni kolor.</param>
public sealed record KitDye(string Source, string Target)
{
    /// <summary>
    /// Gotowe kolory. Są ciemne jak tekstury z gry, bo gra rozjaśnia je światłem. Jaśniejsze wyglądałyby w niej jak plastik.
    /// </summary>
    public static IReadOnlyList<(string Name, string Color)> Samples { get; } =
    [
        ("Niebieski", "#1c5674"), ("Turkusowy", "#1b6a6c"), ("Zielony", "#33502a"), ("Złoty", "#7a5418"), ("Brązowy", "#4a3020"),
        ("Czerwony", "#701f1a"), ("Bordowy", "#4a1522"), ("Fioletowy", "#452a5c"), ("Szarobiały", "#7c7a76"), ("Czarny", "#1f1d1d"),
    ];

    public static Vector3 Parse(string color)
    {
        if (color.Length != 7 || color[0] != '#' || !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException($"„{color}” to nie jest zapis koloru.");
        return new Vector3(value >> 16 & 255, value >> 8 & 255, value & 255) / 255;
    }

    public static string Format(Vector3 color)
    {
        var bytes = Vector3.Round(Vector3.Clamp(color, Vector3.Zero, Vector3.One) * 255);
        return $"#{(int)bytes.X:x2}{(int)bytes.Y:x2}{(int)bytes.Z:x2}";
    }

    /// <returns>Barwa w stopniach, nasycenie i jasność od 0 do 1.</returns>
    public static (float Hue, float Saturation, float Value) ToHsv(Vector3 color)
    {
        var (max, min) = (Math.Max(color.X, Math.Max(color.Y, color.Z)), Math.Min(color.X, Math.Min(color.Y, color.Z)));
        var chroma = max - min;
        if (chroma <= 0)
            return (0, 0, max);
        var hue = max == color.X ? (color.Y - color.Z) / chroma : max == color.Y ? (color.Z - color.X) / chroma + 2 : (color.X - color.Y) / chroma + 4;
        return ((hue * 60 + 360) % 360, chroma / max, max);
    }

    public static Vector3 FromHsv(float hue, float saturation, float value)
    {
        return new(Get(5), Get(3), Get(1));

        float Get(int offset)
        {
            var step = (offset + hue / 60) % 6;
            return value - value * saturation * Math.Clamp(Math.Min(step, 4 - step), 0, 1);
        }
    }
}

/// <summary>Kolor, który widać na części.</summary>
/// <param name="Share">Jaką część powierzchni zajmuje, od 0 do 1.</param>
public sealed record PartColor(string Color, float Share);
