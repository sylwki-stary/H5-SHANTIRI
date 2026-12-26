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

    /// <summary>Nowy dźwięk albo null, gdy zostaje ten, który ma ruch.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KitSound? Sound { get; init; }

    [JsonIgnore]
    public bool IsOriginal => Speed == 1 && Loan is null && Sound is null;
}

/// <summary>Dźwięk animacji. Bez <paramref name="Path"/> i <paramref name="File"/> animacja jest cicha.</summary>
/// <param name="Name">Nazwa dla użytkownika.</param>
/// <param name="Path">Obiekt Sound w grze albo pusty tekst.</param>
/// <param name="File">Własne nagranie WAV albo OGG w folderze zestawu albo pusty tekst.</param>
public sealed record KitSound(string Name, string Path = "", string File = "")
{
    private const string Mark = ".dzwiek-";

    /// <summary>Głośność od 0 do 1 albo null, gdy zostaje zapisana w grze.</summary>
    public float? Volume { get; init; }

    [JsonIgnore]
    public bool IsSilent => Path.Length == 0 && File.Length == 0;

    /// <summary>Nazwa pliku, która dla tej samej treści jest zawsze taka sama.</summary>
    public static string CreateName(string name, byte[] content) =>
        $"{ModelKitStore.Clean(name, "Nagranie")}{Mark}{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))[..8].ToLowerInvariant()}{(content.AsSpan().StartsWith("OggS"u8) ? ".ogg" : ".wav")}";

    /// <summary>Czy ten plik zapisał program jako dźwięk jednostki.</summary>
    public static bool IsNameOf(string file) => file.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
        ? file[..^4] is var name && name.LastIndexOf(Mark, StringComparison.Ordinal) is > 0 and var at && name[(at + Mark.Length)..] is { Length: 8 } hash && hash.All(char.IsAsciiHexDigit) : false;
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
