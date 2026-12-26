using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Tempo animacji i ruch pożyczony od innej jednostki. Należą do wariantu.</summary>
internal sealed partial class ModelKitModel
{
    private (IResourceLibrary Library, string Model, LoanUnitRow[] Rows)? _loanUnits; // Porównanie szkieletów całej gry trwa.
    private LoanUnitRow? _loanUnit;
    private int _lending;
    private (IModelWorkshop Workshop, IReadOnlyList<KitMove> Moves, bool HasEffects, bool IsOnMap)? _sharing;
    private IReadOnlyList<string> _sharers = [];

    public bool HasMoves => IsReady && _workshop!.CanMove;

    /// <summary>Widać zmianę tempa i ruchu.</summary>
    public bool IsRetiming
    {
        get => field && HasMoves;
        set
        {
            if (value == IsRetiming)
                return;
            field = value;
            if (value && ShownMove is null && FindIdle()?.Animation is { } idle)
                Player.SelectKey(idle.Key);
            Refresh();
        }
    }

    /// <summary>Animacja wybrana pod podglądem, jeśli da się ją zmienić.</summary>
    private ModelAnimation? ShownMove => HasMoves && Player.Selected?.Animation is { IsEffect: false, Effect: null } animation ? animation : null;
    private KitMove Retimed => ShownMove is { } animation ? _kit!.Look.FindMove(animation.Key) : new("");

    public bool HasMove => ShownMove is not null;
    public string MoveName => ShownMove is { } animation ? $"Animacja {animation.Name}" : "Wybierz animację pod podglądem.";
    public string MoveText => ShownMove is null ? "" : Retimed.Loan is { } loan ? $"Ruch pożyczony: {loan.Name}, {Path.GetFileName(loan.Model).Split('.')[0]}." : "Ruch tej jednostki z gry.";
    public string MoveProblem => IsRetiming ? Player.Problem : "";
    public PlaceRow SpeedRow { get; }
    public bool CanResetMove => HasMove && IsRetimed(Retimed);

    /// <summary>Animacja ma inne tempo albo ruch. Dźwięk zmienia się osobno.</summary>
    private static bool IsRetimed(KitMove move) => move.Speed != 1 || move.Loan is not null;
    public bool CanSpreadSpeed => HasMove && _animations.Any(animation => animation is { IsEffect: false, Effect: null } && _kit!.Look.FindMove(animation.Key).Speed != Retimed.Speed);

    public string ChangedMoves
    {
        get
        {
            if (!HasMoves || _kit!.Look.Moves.Where(IsRetimed).ToArray() is not { Length: > 0 } moves)
                return "";
            var all = _animations.Count(animation => animation is { IsEffect: false, Effect: null });
            // Wspólne tempo wszystkich animacji nie wymaga ich wyliczania.
            var changes = moves.Length > 1 && moves.Length == all && moves.All(move => move.Loan is null && move.Speed == moves[0].Speed) ? [$"wszystkie ({moves[0].Speed * 100:0}%)"]
                : moves.Select(move => $"{_animations.FirstOrDefault(animation => animation.Key == move.Clip)?.Name ?? "nieznana"} ({Describe(move)})").Distinct();
            return $"Zmienione animacje: {string.Join(", ", changes)}.";

            static string Describe(KitMove move) => string.Join(", ", (string[])[.. move.Loan is { } loan ? (string[])[$"ruch {loan.Name}"] : [], .. move.Speed != 1 ? (string[])[$"{move.Speed * 100:0}%"] : []]);
        }
    }

    public bool HasChangedMoves => ChangedMoves.Length > 0;

    private PlaceRow CreateSpeedRow() => new("Tempo", null, "%", KitMove.LeastSpeed * 100, KitMove.MostSpeed * 100, 1, (KitMove.LeastSpeed * 100, KitMove.MostSpeed * 100), () => Retimed.Speed * 100, value =>
    {
        if (!HasMove)
            return;
        // Krok zmiany, która jeszcze trwa, tak samo jak przy położeniu części.
        _placeStart ??= KitWork.Read(_kit!);
        Change(_kit! with { Look = _kit.Look.WithMove(Retimed with { Speed = (float)value / 100 }) });
        ShowView();
        ShowMove();
        _placing.Stop();
        _placing.Start();
    });

    /// <summary>Daje to samo tempo wszystkim animacjom jednostki.</summary>
    public void SpreadSpeed()
    {
        if (!CanSpreadSpeed)
            return;
        EndPlacing();
        var speed = Retimed.Speed;
        SetLook(_animations.Where(animation => animation is { IsEffect: false, Effect: null }).Aggregate(_kit!.Look, (look, animation) => look.WithMove(look.FindMove(animation.Key) with { Speed = speed })));
    }

    public void ResetMove()
    {
        if (CanResetMove)
            SetLook(_kit!.Look.WithMove(Retimed with { Speed = 1, Loan = null }));
    }

    public void ResetMoves()
    {
        if (HasChangedMoves)
            SetLook(_kit!.Look with { Moves = [.. _kit.Look.Moves.Where(move => move.Sound is not null).Select(move => move with { Speed = 1, Loan = null })] });
    }

    private void ShowMove()
    {
        SpeedRow.Refresh();
        foreach (var name in new[] { nameof(HasMove), nameof(MoveName), nameof(MoveText), nameof(MoveProblem), nameof(CanResetMove), nameof(CanSpreadSpeed), nameof(ChangedMoves), nameof(HasChangedMoves), nameof(SelectedLoan) })
            PropertyChanged?.Invoke(this, new(name));
        ShowSounds();
    }

    // Pożyczony ruch

    /// <summary>Widać wybór ruchu z innej jednostki.</summary>
    public bool IsLending
    {
        get => field && IsRetiming;
        set
        {
            if (value == IsLending)
                return;
            field = value;
            if (value)
                FindLoanUnits();
            Refresh();
        }
    }

    public string LoanText { get; private set; } = "";
    public IReadOnlyList<LoanUnitRow> LoanUnits { get; private set; } = [];
    public bool HasLoanUnits => LoanUnits.Count > 0;

    public LoanUnitRow? SelectedLoanUnit
    {
        get => _isFilling ? null : _loanUnit;
        set
        {
            if (_isFilling || value is null || value == _loanUnit)
                return;
            _loanUnit = value;
            FindLoans(value);
        }
    }

    public IReadOnlyList<LoanRow> Loans { get; private set; } = [];

    /// <summary>Wybrany ruch od razu widać na modelu.</summary>
    public LoanRow? SelectedLoan
    {
        get => _isFilling ? null : Loans.FirstOrDefault(row => row.Loan == Retimed.Loan);
        set
        {
            if (_isFilling || value is null || !HasMove || value.Loan == Retimed.Loan)
                return;
            EndPlacing();
            // Własny ruch wskazany z listy to po prostu brak zmiany.
            var isOwn = value.Loan.Model == _kit!.Model && ShownMove!.Field.Link?.Path == value.Loan.File;
            SetLook(_kit.Look.WithMove(Retimed with { Loan = isOwn ? null : value.Loan }));
        }
    }

    private async void FindLoanUnits()
    {
        if (_library is not { } library || _kit is not { } kit || _workshop is not { } workshop || _session.ModelDesigner is not { } designer)
            return;
        if (_loanUnits is { } known && known.Library == library && known.Model == kit.Model)
        {
            Show(known.Rows, "");
            return;
        }
        if (!library.HasLinks)
        {
            Show([], "Jednostki pojawią się, gdy skończy się odczyt powiązań między plikami.");
            return;
        }
        var lending = ++_lending;
        Show([], "Szukam jednostek z pasującym szkieletem.");
        try
        {
            LoanUnitRow[] rows = await Task.Run(() => (LoanUnitRow[])[new(workshop.Model, "ta jednostka"),
                .. designer.FindRelatives(library, kit).Where(relative => relative.Copy is null && relative.Model.Path != workshop.Model.Path)
                    .Select(relative => new LoanUnitRow(relative.Model, $"{relative.Shared} z {relative.Bones} kości"))]);
            if (lending != _lending || workshop != _workshop)
                return;
            _loanUnits = (library, kit.Model, rows);
            Show(rows, "");
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Show([], e.Message);
        }

        void Show(LoanUnitRow[] rows, string text)
        {
            LoanText = text;
            // Od razu widać jednostkę, od której jest pożyczony ruch.
            _loanUnit = rows.FirstOrDefault(row => row.Model.Path == Retimed.Loan?.Model) ?? rows.FirstOrDefault(row => row == _loanUnit) ?? rows.Skip(1).FirstOrDefault() ?? rows.FirstOrDefault();
            Fill(nameof(SelectedLoanUnit), nameof(LoanUnits), () => LoanUnits = rows);
            PropertyChanged?.Invoke(this, new(nameof(HasLoanUnits)));
            PropertyChanged?.Invoke(this, new(nameof(LoanText)));
            if (_loanUnit is not null)
                FindLoans(_loanUnit);
        }
    }

    private async void FindLoans(LoanUnitRow unit)
    {
        if (_workshop is not { } workshop)
            return;
        try
        {
            var loans = await Task.Run(() => workshop.FindLoans(unit.Model.Path));
            if (workshop != _workshop || unit != _loanUnit)
                return;
            LoanText = loans.Count == 0 ? "Gra nie ma animacji tego modelu." : "";
            LoanRow[] rows = [.. loans.Select(loan => new LoanRow(loan))];
            Fill(nameof(SelectedLoan), nameof(Loans), () => Loans = rows);
            PropertyChanged?.Invoke(this, new(nameof(LoanText)));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            LoanText = e.Message;
            PropertyChanged?.Invoke(this, new(nameof(LoanText)));
        }
    }

    // Kogo dotyczy zmiana

    /// <summary>Zmienione animacje ma w grze także inna jednostka.</summary>
    public bool HasSharers => IsReady && _sharers.Count > 0;
    public string SharersText => !HasSharers ? "" : $"Te same animacje mają w grze: {string.Join(", ", _sharers.Take(5).Select(path => Path.GetFileName(path).Split('.')[0]).Distinct())}{(_sharers.Count > 5 ? " i inne" : "")}. Kto ma dostać nowy ruch, dźwięki i efekty?";
    public bool ChangesOnlyHere { get => _kit?.Reach == KitReach.OnlyHere; set => ChooseReach(value, KitReach.OnlyHere); }
    public bool ChangesEverywhere { get => _kit?.Reach == KitReach.Everywhere; set => ChooseReach(value, KitReach.Everywhere); }
    private bool AsksForReach => HasSharers && _kit!.Reach == KitReach.Ask;

    private void ChooseReach(bool isChosen, KitReach reach)
    {
        if (!isChosen || !IsReady || _kit!.Reach == reach)
            return;
        EndPlacing();
        Change(_kit with { Reach = reach });
        Refresh();
    }

    /// <summary>Animacje tej jednostki dostają coś nowego.</summary>
    private static bool ChangesMoves(ModelKit kit) => kit.Look.Moves.Count > 0
        || kit.Look.Choices.Values.Concat(kit.Look.Additions).Any(id => kit.FindPart(id) is { Effects.Count: > 0 });

    private async void FindSharers()
    {
        if (!IsReady || _library is not { HasLinks: true })
            return;
        var (workshop, kit) = (_workshop!, _kit!);
        var hasEffects = ChangesMoves(kit with { Look = kit.Look with { Moves = [] } });
        if (_sharing == (workshop, kit.Look.Moves, hasEffects, kit.IsOnMap))
            return;
        _sharing = (workshop, kit.Look.Moves, hasEffects, kit.IsOnMap);
        var sharing = _sharing;
        IReadOnlyList<string> sharers = [];
        try
        {
            if (ChangesMoves(kit))
                sharers = await Task.Run(() => workshop.FindSharers(kit, kit.Look));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            // Zepsuty plik po drodze zgłosi zapis.
        }
        if (sharing != _sharing || _sharers.SequenceEqual(sharers))
            return;
        _sharers = sharers;
        Refresh();
    }

    private string DescribeReach(ModelKit kit) => !HasSharers ? "" : kit.Reach == KitReach.OnlyHere ? "\nRuch, dźwięki i efekty zmieniły się tylko tej jednostce. Pozostałe mają nadal te z gry." : "";
}

/// <summary>Jednostka, od której można pożyczyć ruch.</summary>
internal sealed record LoanUnitRow(ResourceFile Model, string Fit)
{
    // Jednostki różnych frakcji mają w grze te same nazwy plików, a rozróżnia je folder.
    public override string ToString() => $"{Model.ShortName} ({Path.GetFileName(Model.Folder)}), {Fit}";
}

/// <summary>Ruch do pożyczenia.</summary>
internal sealed record LoanRow(KitLoan Loan)
{
    public override string ToString() => Loan.Name;
}
