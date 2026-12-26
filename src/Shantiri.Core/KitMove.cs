using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Zmiana jednej animacji jednostki.</summary>
/// <param name="Clip">Klucz animacji z gry z <see cref="ModelAnimation.Key"/>.</param>
public sealed record KitMove(string Clip)
{
    public const float LeastSpeed = 0.25f, MostSpeed = 3;

    /// <summary>
    /// Ile razy szybciej gra ma odtwarzać animację. Chwilę ciosu i prędkość marszu gra liczy z tego samego pola, więc zmieniają się razem z nią.
    /// </summary>
    // H5-Render: docs/pseudocode/animation.md, VA 008B7CD0 (chwila ciosu) i 008B85E0 (marsz)
    public float Speed { get; init; } = 1;

    /// <summary>Ruch innej jednostki albo null, gdy zostaje własny.</summary>
    public KitLoan? Loan { get; init; }

    [JsonIgnore]
    public bool IsOriginal => Speed == 1 && Loan is null;
}

/// <param name="Name">Nazwa animacji u tamtej jednostki.</param>
/// <param name="File">Plik z obiektem BasicSkelAnim w grze.</param>
/// <param name="Model">Model, dla którego powstał ruch.</param>
public sealed record KitLoan(string Name, string File, string Model);

/// <summary>Kogo dotyczą zmienione ruchy, gdy ma je też inna jednostka.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<KitReach>))]
public enum KitReach
{
    /// <summary>Program pyta przy zapisie.</summary>
    Ask,

    /// <summary>Jednostka dostaje własne kopie ruchów.</summary>
    OnlyHere,

    /// <summary>Zmieniają się pliki, których używają wszystkie te jednostki.</summary>
    Everywhere,
}
