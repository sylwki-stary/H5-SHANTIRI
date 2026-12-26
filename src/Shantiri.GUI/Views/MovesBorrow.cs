using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Ruch, który może zastąpić zaznaczony.</summary>
/// <param name="Key">Null oznacza ruch z gry.</param>
internal sealed record BaseChoice(string Name, string? Key);

/// <summary>Jednostka, od której pożycza się ruchy.</summary>
/// <param name="CanRemove">Żaden zmieniony ruch z niej nie korzysta.</param>
internal sealed record DonorRow(string Path, string Name, bool CanRemove);

/// <summary>Ruchy innych jednostek: wybór jednostki i listy, w których są jej ruchy.</summary>
internal sealed partial class MovesModel
{
    private readonly Dictionary<string, MoveUnit> _donors = new(StringComparer.OrdinalIgnoreCase);
    private bool _isAddingDonor;

    /// <summary>Wybór jednostki, od której przyjdą ruchy.</summary>
    public UnitPicker DonorPicker { get; } = new();

    /// <summary>Ruchy tej jednostki, a za nimi pożyczone.</summary>
    public IReadOnlyList<MoveRow> Sources { get; private set; } = [];

    public IReadOnlyList<DonorRow> Donors { get; private set; } = [];

    /// <summary>Otwarty jest wybór jednostki.</summary>
    public bool IsBorrowing
    {
        get;
        set
        {
            (field, BorrowProblem) = (value, "");
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public string BorrowProblem { get; private set; } = "";
    public bool CanAddDonor => IsReady && !_isAddingDonor && DonorPicker.Unit is { } row && !IsUnit(row.File.Path) && !_donors.ContainsKey(row.File.Path);

    public IReadOnlyList<BaseChoice> BaseChoices { get; private set; } = [];

    /// <summary>Od którego ruchu zaczyna się ten.</summary>
    public BaseChoice? Base
    {
        get => _isFilling ? null : BaseChoices.FirstOrDefault(choice => choice.Key == Edit.Mix.Base);
        set
        {
            // Kawałek i przesunięte znaczniki dotyczyły poprzedniego klipu.
            if (value is not null && value.Key != Edit.Mix.Base)
                Change("", edit => edit with { Mix = edit.Mix with { Base = value.Key, From = 0, To = null }, Markers = [] });
        }
    }

    private bool IsUnit(string path) => UnitPath.Equals(path, StringComparison.OrdinalIgnoreCase);

    /// <summary>Jednostki dodane w projekcie i te, z których korzystają zmienione ruchy.</summary>
    private string[] FindDonorPaths() => [.. (Project?.Donors ?? []).Concat(_edits.FindDonors()).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Otwiera jednostki projektu. Ta, której już nie ma, nie blokuje reszty, a powód widać przy ruchu, który z niej korzysta.</summary>
    private static Dictionary<string, MoveUnit> OpenDonors(IMoveStudio studio, IResourceLibrary library, MoveUnit unit, string[] paths)
    {
        var result = new Dictionary<string, MoveUnit>();
        foreach (var path in paths)
            try
            {
                result[path] = studio.OpenDonor(library, unit, path);
            }
            catch (Exception e) when (IsDiskProblem(e))
            {
            }
        return result;
    }

    private void SetDonors(Dictionary<string, MoveUnit> donors)
    {
        _donors.Clear();
        foreach (var (path, donor) in donors)
            _donors[path] = donor;
    }

    public async void AddDonor()
    {
        if (!CanAddDonor || _unit is not { } unit || _unitLibrary is not { } library || _session.MoveStudio is not { } studio)
            return;
        var (id, path) = (_id!, DonorPicker.Unit!.File.Path);
        (_isAddingDonor, BorrowProblem) = (true, "");
        PropertyChanged?.Invoke(this, new(null));
        MoveUnit? donor = null;
        var problem = "";
        try
        {
            donor = await Task.Run(() => studio.OpenDonor(library, unit, path));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problem = e.Message;
        }
        _isAddingDonor = false;
        if (_id == id && _unit == unit)
        {
            if (donor is not null)
            {
                _donors[path] = donor;
                _session.Moves = _session.Moves.Update(id, project => project with { Donors = [.. project.Donors, path] });
                IsBorrowing = false;
                ShowSources();
            }
            BorrowProblem = problem;
        }
        PropertyChanged?.Invoke(this, new(null));
    }

    public void RemoveDonor(DonorRow row)
    {
        if (!row.CanRemove)
            return;
        _donors.Remove(row.Path);
        _session.Moves = _session.Moves.Update(_id!, project => project with { Donors = [.. project.Donors.Where(path => !path.Equals(row.Path, StringComparison.OrdinalIgnoreCase))] });
        ShowSources();
    }

    /// <summary>Układa listy ruchów od nowa.</summary>
    private void ShowSources()
    {
        // Lista gubi na stałe zaznaczenie, które dostała, zanim ma jego pozycję. Dlatego najpierw je oddaje, a dostaje na końcu.
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(LayerMove)));
        Sources = [.. Moves.Where(row => !row.IsNew), // Nowe ruchy nie mogą składać się jeden z drugiego.
            .. _donors.OrderBy(donor => donor.Value.File.ShortName, StringComparer.CurrentCultureIgnoreCase)
            .SelectMany(donor => donor.Value.Animations.Select(animation => new MoveRow(animation, new BorrowedMove(donor.Key, animation.Key), donor.Value.File.ShortName)))];
        PropertyChanged?.Invoke(this, new(nameof(Sources)));
        _isFilling = false;
        ShowBases();
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Marsz da się zastąpić tylko marszem, bo gra sama przesuwa przy nim jednostkę.</summary>
    private void ShowBases()
    {
        var used = _edits.FindDonors();
        DonorRow[] donors = [.. _donors.Select(donor => new DonorRow(donor.Key, donor.Value.File.ShortName, !used.Contains(donor.Key, StringComparer.OrdinalIgnoreCase))).OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)];
        if (!donors.SequenceEqual(Donors))
            Donors = donors;
        var isMarch = !IsNewMove && IsMarch(Player.Selected?.Animation?.Name);
        BaseChoice[] choices = [.. IsNewMove ? [] : (BaseChoice[])[new("Ten ruch z gry", null)], .. isMarch ? [] : (BaseChoice[])[new("Nieruchoma postawa", MoveMix.Stance)], .. Sources.Where(row => row.Key != SelectedKey && IsMarch(row.Animation.Name) == isMarch).OrderBy(row => row.Unit is null).Select(row => new BaseChoice(row.Title, row.Key))];
        if (Edit.Mix.Base is { } key && choices.All(choice => choice.Key != key))
            choices = [.. choices, new("nieznany ruch", key)];
        // Nowa lista zamknęłaby tę, która jest właśnie rozwinięta.
        if (choices.SequenceEqual(BaseChoices))
            return;
        var isFilling = _isFilling;
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(Base)));
        BaseChoices = choices;
        PropertyChanged?.Invoke(this, new(nameof(BaseChoices)));
        _isFilling = isFilling;

        static bool IsMarch(string? names) => names?.Split(", ").Any(name => name.StartsWith("move", StringComparison.OrdinalIgnoreCase)) == true;
    }

    /// <summary>Co z ruchem innej jednostki nie przechodzi.</summary>
    private string BorrowNote
    {
        get
        {
            var mix = Edit.Mix;
            var isBorrowed = mix.FindMoves().Any(key => BorrowedMove.Parse(key) is not null);
            return string.Join('\n',
            [
                .. IsNewMove && mix.Base != MoveMix.Stance ? (string[])["Dźwięk przychodzi z ruchu, od którego zaczyna ten. Ruch tej samej jednostki daje też swój efekt."] : [],
                .. !IsNewMove && mix.Base is not null ? (string[])["Ruch jest nowy, a dźwięk i efekt zostają własne. Możesz je przesunąć w części „Dźwięk i efekt”."] : [],
                .. isBorrowed ? (string[])["Efekty innej jednostki nie przechodzą razem z jej ruchem, bo trzymają się jej kości."] : [],
            ]);
        }
    }
}
