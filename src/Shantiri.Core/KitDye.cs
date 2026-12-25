using System.Globalization;
using System.Numerics;

namespace Shantiri.Core;

/// <summary>Zmiana jednego koloru części na inny. Cienie, brud i wzór tkaniny zostają. Kolory są zapisane jak w sieci, na przykład #1f5b78.</summary>
/// <param name="Source">Średni kolor z tekstury części.</param>
/// <param name="Target">Nowy średni kolor.</param>
public sealed record KitDye(string Source, string Target)
{
    /// <summary>Fragment części, którego dotyczy zmiana, albo null, gdy całej. Kolory fragmentu zastępują w nim kolory całej części.</summary>
    public TextureSpot? Spot { get; init; }

    public static Vector3 Parse(string color) => TryParse(color, out var value) ? value : throw new InvalidDataException($"„{color}” to nie jest zapis koloru.");

    public static bool TryParse(string color, out Vector3 value)
    {
        var code = color.Length == 7 && color[0] == '#' && int.TryParse(color.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number) ? number : -1;
        value = new Vector3(code >> 16 & 255, code >> 8 & 255, code & 255) / 255;
        return code >= 0;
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

/// <summary>Miejsce na teksturze części. Wskazuje fragment, w którym leży.</summary>
/// <param name="Material">Numer materiału części.</param>
/// <param name="X">Od 0 do 1.</param>
/// <param name="Y">Od 0 do 1.</param>
public sealed record TextureSpot(int Material, float X, float Y);

/// <summary>Fragment części, który ma na teksturze osobne miejsce, na przykład but.</summary>
/// <param name="Share">Jaką część powierzchni zajmuje, od 0 do 1.</param>
/// <param name="Picture">Wycinek tekstury. Poza fragmentem jest przezroczysty.</param>
public sealed record PartFragment(TextureSpot Spot, float Share, TextureImage Picture);

/// <summary>Kolor, który widać na części.</summary>
/// <param name="Share">Jaką część powierzchni zajmuje, od 0 do 1.</param>
public sealed record PartColor(string Color, float Share);
