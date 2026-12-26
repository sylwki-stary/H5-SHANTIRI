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

    /// <summary>Przy innej sile i w ustawionych pozach stopy zostają tam, gdzie stawia je gra.</summary>
    public bool HoldsFeet { get; init; } = true;

    /// <summary>Przy innej sile i w ustawionych pozach dłonie nie puszczają broni.</summary>
    public bool HoldsWeapon { get; init; } = true;

    /// <summary>Z czego składa się ruch, zanim zmieni się jego tempo, siła i strona.</summary>
    public MoveMix Mix { get; init; } = new();

    /// <summary>Znaczniki przesunięte w złożonym ruchu.</summary>
    public IReadOnlyList<MovedMarker> Markers { get; init; } = [];

    /// <summary>Pozy ustawione ręcznie w złożonym ruchu, w kolejności dodania.</summary>
    public IReadOnlyList<MovePose> Poses { get; init; } = [];

    /// <summary>Dźwięk i efekt przesuwają się razem z trafieniem.</summary>
    public bool FollowsHit { get; init; } = true;

    /// <summary>O ile sekund później gra dźwięk. Ujemna wartość to wcześniej.</summary>
    public float SoundShift { get; init; }

    /// <summary>O ile sekund później gra efekt.</summary>
    public float EffectShift { get; init; }

    /// <summary>Ruch jest taki sam jak w grze.</summary>
    [JsonIgnore]
    public bool IsOriginal => !ChangesPoses && Mix.IsEmpty && SoundShift == 0 && EffectShift == 0;

    /// <summary>Zmienia się coś w samym ruchu, nie licząc jego złożenia.</summary>
    [JsonIgnore]
    public bool ChangesPoses => Tempo != 1 || Windup != 1 || Strike != 1 || Back != 1 || Power != 1 || IsMirrored || IsReversed || Markers.Count > 0 || Poses.Count > 0;

    public MoveEdit MoveMarker(int index, float time) => this with { Markers = [.. Markers.Where(marker => marker.Index != index), new(index, time)] };

    public MoveEdit SetPose(int index, MovePose pose) => this with { Poses = [.. Poses.Select((known, i) => i == index ? pose : known)] };

    public MoveEdit RemovePose(int index) => this with { Poses = [.. Poses.Where((_, i) => i != index)] };

    public bool Equals(MoveEdit? other) => other is not null
        && (Tempo, Windup, Strike, Back, Power) == (other.Tempo, other.Windup, other.Strike, other.Back, other.Power)
        && (IsMirrored, IsReversed, HoldsFeet, HoldsWeapon) == (other.IsMirrored, other.IsReversed, other.HoldsFeet, other.HoldsWeapon)
        && (Mix, FollowsHit, SoundShift, EffectShift) == (other.Mix, other.FollowsHit, other.SoundShift, other.EffectShift)
        && Markers.SequenceEqual(other.Markers) && Poses.SequenceEqual(other.Poses);

    public override int GetHashCode() => HashCode.Combine(Tempo, Windup, Strike, Back, Power, IsMirrored, IsReversed, Mix) ^ Poses.Count;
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
        Moves = Moves.Where(move => move.Key != key).Concat(edit.IsOriginal && !NewMove.IsNew(key) ? [] : [new(key, edit)]).ToDictionary(),
    };

    /// <summary>Usuwa ruch, którego nie ma w grze.</summary>
    public UnitMoveEdits Remove(string key) => this with { Moves = Moves.Where(move => move.Key != key).ToDictionary() };

    /// <summary>Nazwy ruchów, których jednostka nie ma w grze.</summary>
    public IReadOnlyList<string> FindNew() => [.. Moves.Keys.Where(NewMove.IsNew).Select(NewMove.FindName)];

    /// <summary>Pliki postaci, od których są pożyczone ruchy.</summary>
    public IReadOnlyList<string> FindDonors() =>
        [.. Moves.Values.SelectMany(edit => edit.Mix.FindMoves()).Select(BorrowedMove.Parse).OfType<BorrowedMove>().Select(move => move.Unit).Distinct(StringComparer.OrdinalIgnoreCase)];

    public bool Equals(UnitMoveEdits? other) => other is not null && Path == other.Path && Reach == other.Reach
        && Moves.Count == other.Moves.Count && Moves.All(move => other.Moves.TryGetValue(move.Key, out var edit) && edit == move.Value);

    public override int GetHashCode() => HashCode.Combine(Path, Reach, Moves.Count);
}
