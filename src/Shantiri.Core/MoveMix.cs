using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Część ciała, którą porusza drugi ruch.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MovePart>))]
public enum MovePart
{
    /// <summary>Nogi razem z biodrami, które niosą ciało.</summary>
    Legs,

    /// <summary>Tułów, głowa, ręce i broń.</summary>
    Torso,

    /// <summary>Same ręce i broń.</summary>
    Arms,
}

/// <summary>Drugi ruch, który porusza częścią ciała.</summary>
/// <param name="Move">Klucz animacji tej samej jednostki albo <see cref="BorrowedMove"/>.</param>
public sealed record MoveLayer(string Move, MovePart Part);

/// <summary>Ruch innej jednostki. W przepisie jest zapisany jednym tekstem, tak jak klucz własnego ruchu.</summary>
/// <param name="Unit">Plik postaci, do której należy.</param>
/// <param name="Key">Klucz animacji tamtej postaci.</param>
public sealed record BorrowedMove(string Unit, string Key)
{
    private const char Mark = '>'; // Tego znaku nie może być w ścieżce.

    /// <summary>Null, gdy to klucz własnego ruchu.</summary>
    public static BorrowedMove? Parse(string key) => key.IndexOf(Mark) is > 0 and var at ? new(key[..at], key[(at + 1)..]) : null;

    public override string ToString() => $"{Unit}{Mark}{Key}";
}

/// <summary>Z jakich ruchów jednostki składa się ruch. Puste złożenie to cały ruch z gry.</summary>
public sealed record MoveMix
{
    /// <summary>W miejscu klucza ruchu: jednostka stoi w swojej postawie.</summary>
    public const string Stance = "=";

    /// <summary>Klucz ruchu, który zastępuje cały ten ruch. Null oznacza ruch z gry.</summary>
    public string? Base { get; init; }

    /// <summary>Ile sekund trwa postawa. Liczy się tylko przy <see cref="Stance"/>.</summary>
    public float Length { get; init; } = 1.5f;

    /// <summary>Postawa porusza się tak, jak w klipie z gry. Bez tego trwa jej pierwsza klatka.</summary>
    public bool Breathes { get; init; }

    /// <summary>Postawa ma w połowie znacznik trafienia, który potem można przesunąć.</summary>
    public bool HasHit { get; init; }

    /// <summary>Od której sekundy ruchu z gry się zaczyna.</summary>
    public float From { get; init; }

    /// <summary>W której sekundzie ruchu z gry się kończy. Null oznacza jego koniec.</summary>
    public float? To { get; init; }

    public MoveLayer? Layer { get; init; }

    /// <summary>Klucze animacji, które grają po nim, po kolei.</summary>
    public IReadOnlyList<string> Next { get; init; } = [];

    [JsonIgnore]
    public bool IsEmpty => Base is null && From == 0 && To is null && Layer is null && Next.Count == 0;

    /// <summary>Klucze wszystkich ruchów, z których jest złożony, poza ruchem z gry.</summary>
    public IEnumerable<string> FindMoves() => [.. Base is null ? [] : (string[])[Base], .. Layer is null ? [] : (string[])[Layer.Move], .. Next];

    public bool Equals(MoveMix? other) => other is not null && (Base, Length, Breathes, HasHit, From, To, Layer) == (other.Base, other.Length, other.Breathes, other.HasHit, other.From, other.To, other.Layer) && Next.SequenceEqual(other.Next);

    public override int GetHashCode() => HashCode.Combine(Base, Length, From, To, Layer, Next.Count);
}

/// <summary>Kawałek złożonego ruchu, który pochodzi z jednej animacji.</summary>
/// <param name="Move">Klucz animacji.</param>
/// <param name="Start">Początek w złożonym klipie.</param>
/// <param name="SourceStart">Która to sekunda animacji z gry.</param>
/// <param name="Hit">Pierwsze trafienie: numer znacznika w złożonym klipie i chwila w animacji z gry. Null, gdy kawałek go nie ma.</param>
public sealed record MoveSegment(string Move, float Start, float SourceStart, (int Index, float Time)? Hit);

/// <summary>Ruch po złożeniu, a przed zmianą tempa, siły i strony.</summary>
public sealed record MixedMove(AnimationContent Content, IReadOnlyList<MoveSegment> Segments)
{
    /// <summary>Cały klip, z którego wycięto kawałek. Null, gdy to klip z gry.</summary>
    public AnimationContent? Base { get; init; }
}
