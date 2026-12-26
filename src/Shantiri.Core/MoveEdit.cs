using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Znacznik klipu przesunięty w inne miejsce ruchu.</summary>
/// <param name="Index">Numer znacznika w klipie z gry.</param>
/// <param name="Time">Chwila klipu z gry, w sekundach. Znacznik trzyma się więc pozy, a nie zegara, i nie ucieka po zmianie tempa.</param>
public sealed record MovedMarker(int Index, float Time);

/// <summary>Przepis na zmieniony ruch. Nie zawiera żadnych danych z gry, więc zawsze da się wrócić do oryginału.</summary>
public sealed record MoveEdit
{
    /// <summary>Tempo całego ruchu. Dwa oznacza dwa razy szybciej.</summary>
    public float Tempo { get; init; } = 1;

    /// <summary>Dodatkowe tempo przed trafieniem.</summary>
    public float Windup { get; init; } = 1;

    /// <summary>Dodatkowe tempo samego uderzenia.</summary>
    public float Strike { get; init; } = 1;

    /// <summary>Dodatkowe tempo po trafieniu.</summary>
    public float Back { get; init; } = 1;

    /// <summary>Ile razy większe są wychylenia ciała.</summary>
    public float Power { get; init; } = 1;

    public bool IsMirrored { get; init; }
    public bool IsReversed { get; init; }

    /// <summary>Przy innej sile stopy zostają tam, gdzie stawia je gra.</summary>
    public bool HoldsFeet { get; init; } = true;

    /// <summary>Przy innej sile dłonie nie puszczają broni.</summary>
    public bool HoldsWeapon { get; init; } = true;

    public IReadOnlyList<MovedMarker> Markers { get; init; } = [];

    /// <summary>Ruch jest taki sam jak w grze.</summary>
    [JsonIgnore]
    public bool IsOriginal => Tempo == 1 && Windup == 1 && Strike == 1 && Back == 1 && Power == 1 && !IsMirrored && !IsReversed && Markers.Count == 0;

    public MoveEdit MoveMarker(int index, float time) => this with { Markers = [.. Markers.Where(marker => marker.Index != index), new(index, time)] };

    public bool Equals(MoveEdit? other) => other is not null
        && (Tempo, Windup, Strike, Back, Power) == (other.Tempo, other.Windup, other.Strike, other.Back, other.Power)
        && (IsMirrored, IsReversed, HoldsFeet, HoldsWeapon) == (other.IsMirrored, other.IsReversed, other.HoldsFeet, other.HoldsWeapon)
        && Markers.SequenceEqual(other.Markers);

    public override int GetHashCode() => HashCode.Combine(Tempo, Windup, Strike, Back, Power, IsMirrored, IsReversed, Markers.Count);
}

/// <summary>Zmienione ruchy jednej jednostki, według <see cref="ModelAnimation.Key"/>.</summary>
/// <param name="Path">Plik postaci.</param>
public sealed record UnitMoveEdits(string Path, IReadOnlyDictionary<string, MoveEdit> Moves)
{
    /// <summary>Kogo dotyczy zapis: tej jednostki czy wszystkich, które mają te same ruchy.</summary>
    public KitReach Reach { get; init; }

    public MoveEdit Find(string key) => Moves.GetValueOrDefault(key) ?? new();

    /// <summary>Ruch bez zmian znika z listy.</summary>
    public UnitMoveEdits Set(string key, MoveEdit edit) => this with
    {
        Moves = Moves.Where(move => move.Key != key).Concat(edit.IsOriginal ? [] : [new(key, edit)]).ToDictionary(),
    };
}

/// <summary>Zmienione ruchy wszystkich jednostek.</summary>
public sealed record MoveLibrary
{
    public IReadOnlyList<UnitMoveEdits> Units { get; init; } = [];

    public UnitMoveEdits Find(string path) => Units.FirstOrDefault(unit => unit.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) ?? new(path, new Dictionary<string, MoveEdit>());

    public MoveLibrary Set(UnitMoveEdits unit) => this with
    {
        Units = [.. Units.Where(other => !other.Path.Equals(unit.Path, StringComparison.OrdinalIgnoreCase)), .. unit.Moves.Count == 0 ? (UnitMoveEdits[])[] : [unit]],
    };
}
