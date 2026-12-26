using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Nazwa dla nowego ruchu.</summary>
/// <param name="Name">Null oznacza własną nazwę.</param>
internal sealed record NewNameChoice(string? Name, string Title, string When);

/// <summary>Ruchy, których jednostka nie ma w grze: wybór nazwy, dodawanie, usuwanie i postawa, od której zaczynają.</summary>
internal sealed partial class MovesModel
{
    private const string OwnNameText = "Tej nazwy gra nie zna, więc sama nie odtworzy ruchu. Zrobi to dopiero skrypt mapy.";

    private PlaceRow? _length;

    /// <summary>Otwarty jest wybór nazwy.</summary>
    public bool IsAdding
    {
        get;
        set
        {
            field = value;
            if (value)
                ShowNames();
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public IReadOnlyList<NewNameChoice> NameChoices { get; private set; } = [];

    public NewNameChoice? NewName
    {
        get => _isFilling ? null : field;
        set
        {
            if (_isFilling || value is null || value == field)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public bool HasOwnName => NewName is { Name: null };

    public string OwnName
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(NewNameText)));
            PropertyChanged?.Invoke(this, new(nameof(NewNameHint)));
            PropertyChanged?.Invoke(this, new(nameof(CanAddMove)));
        }
    } = "";

    private string WantedName => NewName?.Name ?? OwnName.Trim();

    /// <summary>Kiedy gra odtworzy ruch o tej nazwie.</summary>
    public string NewNameText => FindWhen(WantedName) ?? NewName?.When ?? "";

    /// <summary>Dlaczego nie można dodać ruchu o tej nazwie. Pusty tekst, gdy można.</summary>
    public string NewNameHint => _unit is not { } unit ? ""
        : !unit.CanAdd ? "Ta jednostka nie ma zestawu animacji, do którego mógłby trafić nowy ruch."
        : WantedName.Length == 0 ? "Wpisz nazwę ruchu."
        : !NewMove.IsValidName(WantedName) ? "Nazwa może mieć do 40 znaków: litery bez polskich znaków, cyfry i podkreślenia."
        : Moves.SelectMany(row => row.Name.Split(", ")).Contains(WantedName, StringComparer.OrdinalIgnoreCase) ? "Ta jednostka ma już ruch o tej nazwie."
        : unit.Added.Contains(WantedName, StringComparer.OrdinalIgnoreCase) ? "Ruch o tej nazwie jest już w modzie, ale nie pochodzi z tej zakładki."
        : "";

    public bool CanAddMove => IsReady && NewNameHint.Length == 0;

    /// <summary>Zaznaczonego ruchu nie ma w grze.</summary>
    public bool IsNewMove => SelectedKey is { } key && NewMove.IsNew(key);

    public string OriginalText => IsNewMove ? "Postawa" : "Ruch z gry";

    /// <summary>Ruch zaczyna od postawy.</summary>
    public bool HasStance => HasMove && Edit.Mix.Base == MoveMix.Stance;

    /// <summary>Długość ruchu od postawy. Klip z gry ma swoją.</summary>
    public IReadOnlyList<PlaceRow> LengthRows { get; private set; } = [];

    public bool Breathes
    {
        get => Edit.Mix.Breathes;
        set => Change("", edit => edit with { Mix = edit.Mix with { Breathes = value } });
    }

    public bool HasHit
    {
        get => Edit.Mix.HasHit;
        set => ChangeMix(mix => mix with { HasHit = value });
    }

    // Ustawione pozy i przesunięte trafienie zostają w swojej chwili, więc zmienia się tylko koniec ruchu.
    private PlaceRow LengthRow => _length ??= new("Długość", null, "s", 0.2, 5, 0.05, (0.1, 30), () => Math.Round(Edit.Mix.Length, 2),
        value => Change("Długość", edit => edit with { Mix = edit.Mix with { Length = (float)value } })) { Digits = 2 };

    /// <summary>Od czego zaczyna ruch po wyczyszczeniu zmian.</summary>
    private static MoveEdit FindStart(string key) => !NewMove.IsNew(key) ? new()
        : NewMove.FindName(key).StartsWith("attack", StringComparison.OrdinalIgnoreCase) ? NewMove.Start with { Mix = NewMove.Start.Mix with { HasHit = true } } : NewMove.Start;

    public void AddMove()
    {
        if (!CanAddMove)
            return;
        var key = NewMove.Create(WantedName).Key;
        Remember();
        _lastEdit = null;
        (IsAdding, OwnName) = (false, "");
        Put(_edits.Set(key, FindStart(key)), key);
    }

    /// <summary>Usuwa nowy ruch z projektu. „Cofnij” go przywraca.</summary>
    public void RemoveMove()
    {
        if (!IsNewMove)
            return;
        Remember();
        _lastEdit = null;
        Put(_edits.Remove(SelectedKey!));
    }

    /// <summary>Układa listę nazw, których jednostka jeszcze nie ma. Zostaje wybrana ta sama, jeśli dalej jest wolna.</summary>
    private void ShowNames()
    {
        var used = Moves.SelectMany(row => row.Name.Split(", ")).Concat(_unit?.Added ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        NewNameChoice[] choices = [.. NewMove.Names.Where(name => !used.Contains(name.Name)).Select(name => new NewNameChoice(name.Name, $"{name.Name} ({MoveRow.Describe(name.Name)})", name.When)), new(null, "własna nazwa", OwnNameText)];
        var chosen = NewName;
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(NewName)));
        NameChoices = choices;
        PropertyChanged?.Invoke(this, new(nameof(NameChoices)));
        _isFilling = false;
        NewName = choices.FirstOrDefault(choice => chosen is not null && choice.Name == chosen.Name) ?? choices[0];
    }

    private static string? FindWhen(string name) => NewMove.Names.FirstOrDefault(known => known.Name == name)?.When;

    /// <summary>Lista ruchów zgadza się z tym, które nowe są w przepisach.</summary>
    private bool HasAllMoves => Moves.Where(row => row.IsNew).Select(row => row.Name).SequenceEqual(FindNewNames());

    private IOrderedEnumerable<string> FindNewNames() => _edits.FindNew().Order(StringComparer.Ordinal);

    /// <summary>Układa listę od nowa: ruchy z gry, a za nimi nowe.</summary>
    private void ListMoves()
    {
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(SelectedMove)));
        Moves = [.. _unit!.Animations.Concat(FindNewNames().Select(NewMove.Create)).Select(animation => new MoveRow(animation))];
        MarkMoves();
        PropertyChanged?.Invoke(this, new(nameof(Moves)));
        _isFilling = false;
    }

    /// <summary>Pokazuje ruchy na podglądzie. Gdy szukanego nie ma, wybiera atak.</summary>
    private void PlayMoves(string? key, bool isSame)
    {
        ModelAnimation[] all = [.. Moves.Select(row => row.Animation)];
        var chosen = all.FirstOrDefault(animation => animation.Key == key) ?? all.FirstOrDefault(animation => animation.Name.StartsWith("attack", StringComparison.OrdinalIgnoreCase)) ?? all[0];
        Player.Show(_unitLibrary, _unit!.Model, all, new(chosen), isSame);
    }

    private string NewNote => !IsNewMove ? "" : NewMove.FindName(SelectedKey!) is var name && FindWhen(name) is { } when ? $"Nowy ruch. {when}" : OwnNameText;
}
