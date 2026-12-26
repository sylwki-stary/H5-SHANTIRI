using System.Numerics;

namespace Shantiri.Core;

/// <summary>Obrazek naklejony na część, na przykład herb na tarczy. Zostaje osobno, więc można go dalej przesuwać i zmieniać.</summary>
/// <param name="File">Nazwa pliku PNG w folderze zestawu.</param>
/// <param name="Triangle">Numer trójkąta części, na którym leży środek obrazka.</param>
/// <param name="B">Udział drugiego wierzchołka tego trójkąta w położeniu środka.</param>
/// <param name="C">Udział trzeciego wierzchołka.</param>
/// <param name="Size">Szerokość obrazka w jednostkach gry, w wielkości z pliku części.</param>
/// <param name="Turn">Obrót w stopniach, zgodnie z zegarem.</param>
/// <param name="Opacity">Krycie, od 0 do 1.</param>
public sealed record KitDecal(string Id, string Name, string File, int Triangle, float B, float C, float Size, float Turn = 0, float Opacity = 1)
{
    /// <summary>Obrazek jest odbity jak w lustrze.</summary>
    public bool IsFlipped { get; init; }
}

/// <summary>Pędzel do malowania po modelu.</summary>
/// <param name="Color">Kolor zapisany jak #RRGGBB.</param>
/// <param name="Size">Od 0 do 1. Największy ma średnicę piątej części wielkości modelu.</param>
/// <param name="Softness">0 to ostry brzeg, a 1 to kolor, który słabnie już od środka.</param>
/// <param name="Opacity">Krycie, od 0 do 1. Kolejne miejsca tego samego pociągnięcia nie nakładają się na siebie.</param>
/// <param name="IsErasing">Zamiast malować, usuwa to, co namalowano.</param>
public sealed record KitBrush(string Color, float Size, float Softness, float Opacity, bool IsErasing = false)
{
    // Małe pędzle są gęściej na suwaku, bo nimi maluje się szczegóły.
    private const float Least = 0.002f, Most = 0.1f;

    /// <summary>Promień jako udział wielkości modelu.</summary>
    public float Radius => Least + Math.Clamp(Size, 0, 1) * Math.Clamp(Size, 0, 1) * (Most - Least);
}

/// <summary>Wskazane miejsce modelu.</summary>
/// <param name="Part">Numer części modelu.</param>
/// <param name="Share">Udziały wierzchołków trójkąta.</param>
public readonly record struct ModelHit(int Part, int Triangle, Vector3 Share);
