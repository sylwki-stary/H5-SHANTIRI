using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>
/// Proporcje całej jednostki. Zmienia je tylko siatka, a kości i animacje zostają z gry. Wszystkie części zmieniają się tak samo, więc na liniach
/// cięcia nie robią się szpary, a hełm rośnie razem z głową. Jedynka to wielkość z gry.
/// </summary>
/// <param name="Head">Wielkość głowy.</param>
/// <param name="Shoulders">Szerokość barków.</param>
/// <param name="Arms">Grubość rąk.</param>
/// <param name="Hands">Wielkość dłoni.</param>
/// <param name="Torso">Grubość tułowia.</param>
/// <param name="Legs">Grubość nóg.</param>
public sealed record KitProportions(float Head = 1, float Shoulders = 1, float Arms = 1, float Hands = 1, float Torso = 1, float Legs = 1)
{
    public static KitProportions Original { get; } = new();

    [JsonIgnore]
    public bool IsOriginal => this == Original;
}

/// <summary>Miejsca, których proporcje da się zmienić w tej jednostce. Zależą od tego, jakie kości ma szkielet.</summary>
public sealed record KitRegions(bool Head, bool Shoulders, bool Arms, bool Hands, bool Torso, bool Legs)
{
    public bool HasAny => Head || Shoulders || Arms || Hands || Torso || Legs;
}
