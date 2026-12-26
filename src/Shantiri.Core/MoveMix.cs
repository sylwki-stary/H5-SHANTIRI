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
/// <param name="Move">Klucz animacji tej samej jednostki.</param>
public sealed record MoveLayer(string Move, MovePart Part);

/// <summary>Z jakich ruchów jednostki składa się ruch. Puste złożenie to cały ruch z gry.</summary>
public sealed record MoveMix
{
    /// <summary>Od której sekundy ruchu z gry się zaczyna.</summary>
    public float From { get; init; }

    /// <summary>W której sekundzie ruchu z gry się kończy. Null oznacza jego koniec.</summary>
    public float? To { get; init; }

    public MoveLayer? Layer { get; init; }

    /// <summary>Klucze animacji, które grają po nim, po kolei.</summary>
    public IReadOnlyList<string> Next { get; init; } = [];

    [JsonIgnore]
    public bool IsEmpty => From == 0 && To is null && Layer is null && Next.Count == 0;

    public bool Equals(MoveMix? other) => other is not null && (From, To, Layer) == (other.From, other.To, other.Layer) && Next.SequenceEqual(other.Next);

    public override int GetHashCode() => HashCode.Combine(From, To, Layer, Next.Count);
}

/// <summary>Kawałek złożonego ruchu, który pochodzi z jednej animacji.</summary>
/// <param name="Move">Klucz animacji.</param>
/// <param name="Start">Początek w złożonym klipie.</param>
/// <param name="SourceStart">Która to sekunda animacji z gry.</param>
/// <param name="Hit">Pierwsze trafienie: numer znacznika w złożonym klipie i chwila w animacji z gry. Null, gdy kawałek go nie ma.</param>
public sealed record MoveSegment(string Move, float Start, float SourceStart, (int Index, float Time)? Hit);

/// <summary>Ruch po złożeniu, a przed zmianą tempa, siły i strony.</summary>
public sealed record MixedMove(AnimationContent Content, IReadOnlyList<MoveSegment> Segments);
