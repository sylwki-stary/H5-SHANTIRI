using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Ruch jednostki na liście.</summary>
/// <param name="borrowed">Klucz w przepisie, gdy to ruch innej jednostki.</param>
/// <param name="unit">Nazwa tej jednostki.</param>
internal sealed class MoveRow(ModelAnimation animation, BorrowedMove? borrowed = null, string? unit = null) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ModelAnimation Animation { get; } = animation;
    public string Key { get; } = borrowed?.ToString() ?? animation.Key;
    public string? Unit { get; } = unit;
    public string Name => Animation.Name;

    /// <summary>Nazwa na liście, na której są też ruchy innych jednostek.</summary>
    public string Title => Unit is null ? Name : $"{Unit}: {Name}";
    public bool IsNew => NewMove.IsNew(Animation.Key);
    public bool IsChanged { get; private set; }
    public string Info => string.Join(", ", ((string[])[.. Name.Split(", ").Select(Describe), IsNew ? "nowy" : IsChanged ? "zmieniony" : ""]).Where(text => text.Length > 0).Distinct());

    public void Mark(bool isChanged)
    {
        if (isChanged == IsChanged)
            return;
        IsChanged = isChanged;
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Title}, {Info}";

    /// <summary>Kiedy gra używa ruchu o tej nazwie.</summary>
    // H5-Render: docs/engine/07-animation.md
    internal static string Describe(string name) => name.TrimEnd("0123456789".ToCharArray()).ToLowerInvariant() switch
    {
        "attack" => "atak wręcz",
        "rangeattack" => "strzał",
        "hit" => "otrzymanie ciosu",
        "death" => "śmierć",
        "idle" => "postawa",
        "stir" => "ożywienie postawy",
        "move" => "marsz",
        "happy" => "radość",
        "victory" => "zwycięstwo",
        "sorrow" => "smutek",
        "defeat" => "przegrana",
        "buff" => "dobry czar",
        "cast" => "czar",
        "specability" => "umiejętność",
        "defend" or "defence" => "obrona",
        _ => "",
    };
}

/// <summary>Która część ciała ma inny ruch.</summary>
/// <param name="Part">Null oznacza, że żadna.</param>
internal sealed record PartChoice(string Name, MovePart? Part)
{
    public static PartChoice[] All { get; } =
        [new("Całe ciało z tego ruchu", null), new("Nogi z innego ruchu", MovePart.Legs), new("Tułów i ręce z innego ruchu", MovePart.Torso), new("Same ręce z innego ruchu", MovePart.Arms)];
}

/// <summary>Ruch dołączony na końcu.</summary>
internal sealed record JoinedRow(int Index, string Name);

/// <summary>Stan widoku Animacje: projekty, a w otwartym jednostka, jej ruchy, przepis na każdy z nich, podgląd i zapis do moda. Pliki gry pozostają bez zmian.</summary>
internal sealed partial class MovesModel : INotifyPropertyChanged
{
    private const double SlowestPercent = 25, FastestPercent = 300;
    private static readonly (double, double) TempoLimit = (10, 1000);

    private readonly CoreSession _session;
    private readonly DispatcherTimer _settling = new() { Interval = TimeSpan.FromSeconds(0.7) }; // Ruch suwaka to jedna zmiana.
    private readonly PlaceRow _tempo, _windup, _strike, _back, _power;
    private readonly Dictionary<string, Stack<UnitMoveEdits>> _histories = [];

    private IResourceLibrary? _library;
    private MoveUnit? _unit;
    private IResourceLibrary? _unitLibrary; // Spis, z którego otwarto jednostkę.
    private string? _id, _typedName;
    private UnitMoveEdits _edits = new("", new Dictionary<string, MoveEdit>());
    private MoveCheck? _check;
    private (ModelAnimation Animation, AnimationContent Content)? _original;
    private (ModelAnimation Animation, ShownMove Shown)? _source; // Ruch po złożeniu, a przed zmianą tempa.
    private (string Key, string Field)? _lastEdit;
    private int _opening, _checking;
    private bool _isShaping, _isStale, _isSaving, _isFilling;

    public MovesModel(CoreSession session)
    {
        _session = session;
        _tempo = CreateTempo("Tempo całego ruchu", edit => edit.Tempo, (edit, value) => edit with { Tempo = value });
        _windup = CreateTempo("Tempo zamachu", edit => edit.Windup, (edit, value) => edit with { Windup = value });
        _strike = CreateTempo("Tempo uderzenia", edit => edit.Strike, (edit, value) => edit with { Strike = value });
        _back = CreateTempo("Tempo powrotu", edit => edit.Back, (edit, value) => edit with { Back = value });
        _power = CreateRow("Siła ruchu", 0, 200, (0, 300), edit => edit.Power, (edit, value) => edit with { Power = value });
        Start = new(session);
        DonorPicker.Changed += () => PropertyChanged?.Invoke(this, new(nameof(CanAddDonor)));
        Start.Created += (name, path) => Change(projects => projects.Add(name, new UnitMoveEdits(path, new Dictionary<string, MoveEdit>())));
        Player = new(session) { FindReader = FindReader };
        Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AnimationPlayer.Pose))
            {
                PropertyChanged?.Invoke(this, new(nameof(OriginalPose)));
                FollowPlace();
            }
            else if (e.PropertyName == nameof(AnimationPlayer.IsPlaying))
            {
                _shownPose = ChosenPose;
                ShowPose();
            }
            else if (e.PropertyName is null)
                ShowMove();
        };
        _settling.Tick += (_, _) => Settle();
        session.PropertyChanged += (_, _) =>
        {
            PropertyChanged?.Invoke(this, new(nameof(SharpTextures)));
            if (_library != _session.Library)
                FollowLibrary();
        };
        FollowLibrary();
        Start.Show();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Zmieniła się lista, nazwa albo stan projektów.</summary>
    public event Action? ProjectsChanged;

    /// <summary>Zaraz zmieni się projekt.</summary>
    public event Action? Leaving;

    /// <summary>Projekt się zmienił.</summary>
    public event Action? Moved;

    public AnimationPlayer Player { get; }
    public SceneLighting Lighting { get; } = new();
    public IModelRenderer? Renderer => _session.Renderer;
    public PreviewOptions Preview => _session.Preview;
    public bool SharpTextures => _session.SharpTextures;

    // Projekty

    public MovesStart Start { get; }
    public bool IsStart => _id is null;
    public bool IsProject => _id is not null;
    private MoveProject? Project => _session.Moves.Find(_id);
    private string UnitPath => _edits.Path;

    /// <summary>Nazwa zakładki. Zajęta albo pusta zostaje w polu, ale projekt trzyma poprzednią.</summary>
    public string ProjectName
    {
        get => _typedName ?? Project?.Name ?? "";
        set
        {
            _typedName = value;
            if (Project is { } project && ProjectNameHint.Length == 0 && value.Trim() != project.Name)
            {
                _session.Moves = _session.Moves.Update(project.Id, item => item with { Name = value.Trim() });
                ProjectsChanged?.Invoke();
            }
            PropertyChanged?.Invoke(this, new(nameof(ProjectNameHint)));
        }
    }

    public string ProjectNameHint => IsStart ? "" : ProjectName.Trim().Length == 0 ? "Wpisz nazwę projektu."
        : !_session.Moves.IsNameFree(ProjectName, _id) ? "Masz już projekt o tej nazwie." : "";

    public string UnitText => IsStart ? "" : $"Jednostka: {Title}";

    /// <summary>Przechodzi do projektu, a przy null do ekranu startowego.</summary>
    public void Go(string? id)
    {
        if (id != _id)
            Change(projects => projects.Show(id));
    }

    public void Close(string id) => Change(projects => projects.Close(id));

    /// <summary>Usuwa projekt. Ruchy zapisane w modzie zostają.</summary>
    public void Remove(string id)
    {
        Change(projects => projects.Remove(id));
        _histories.Remove(id);
    }

    /// <summary>Robi drugi projekt z tymi samymi zmianami, na przykład żeby spróbować innej wersji ruchu.</summary>
    public void Copy(string id) => Change(projects => projects.Find(id) is { } project ? projects.Copy(project) : projects);

    /// <summary>Pokazuje projekt tej jednostki, a gdy go nie ma, zaczyna nowy.</summary>
    public void Open(string path)
    {
        if (_session.Moves.FindFor(path) is { } known)
            Go(known.Id);
        else if (_session.Library?.GetFile(path) is { } file)
            Change(projects => projects.Add(file.ShortName, new UnitMoveEdits(file.Path, new Dictionary<string, MoveEdit>())));
    }

    private void Change(Func<MoveProjects, MoveProjects> change)
    {
        Settle();
        var projects = change(_session.Moves);
        var moves = projects.CurrentId != _id;
        if (moves)
            Leaving?.Invoke();
        _session.Moves = projects;
        if (moves)
            Load();
        Start.Show();
        ProjectsChanged?.Invoke();
        if (moves)
            Moved?.Invoke();
    }

    public IReadOnlyList<MoveRow> Moves { get; private set; } = [];

    public MoveRow? SelectedMove
    {
        get => _isFilling ? null : Moves.FirstOrDefault(row => row.Animation == Player.Selected?.Animation);
        set
        {
            if (value is null || value.Animation == Player.Selected?.Animation)
                return;
            _lastEdit = null;
            Player.SelectKey(value.Animation.Key);
            ShowMove();
        }
    }

    public ModelContent? Model => _unit?.Model;
    public bool IsReady => _unit is not null;
    public bool IsEmpty => !IsReady;
    public string EmptyText { get; private set; } = "";
    public string Title => IsStart ? "Podgląd" : _unit?.File.ShortName ?? UnitPath[(UnitPath.LastIndexOf('/') + 1)..];

    /// <summary>Ruchy, które są tylko w modzie. Tutaj da się zmieniać te z gry.</summary>
    public string AddedText => _unit is { Added: { Count: > 0 } added } ? $"Tylko w modzie, bez zmian w tej zakładce: {string.Join(", ", added)}." : "";

    /// <summary>Przepis zaznaczonego ruchu.</summary>
    private MoveEdit Edit => SelectedKey is { } key ? _edits.Find(key) : new();
    private string? SelectedKey => _unit is null ? null : Player.Selected?.Animation?.Key;

    /// <summary>Klip z gry, od którego liczy się zmiana.</summary>
    private AnimationContent? Original => _original is { } original && original.Animation == Player.Selected?.Animation ? original.Content : null;

    private AnimationContent? Source => _source is { } source && source.Animation == Player.Selected?.Animation ? source.Shown.Source : null;

    /// <summary>Cały klip, z którego wybiera się kawałek: z gry albo ten, który go zastąpił.</summary>
    private AnimationContent? Whole => _source is { } source && source.Animation == Player.Selected?.Animation ? source.Shown.Base ?? Original : Original;

    public bool HasMove => IsReady && Original is not null;
    public MoveTiming? Timing { get; private set; }

    /// <summary>Suwaki. Zamach, uderzenie i powrót ma tylko ruch, w którym gra zapisała chwilę trafienia.</summary>
    public IReadOnlyList<PlaceRow> Rows { get; private set; } = [];
    public bool CanMirror => _unit?.Abilities.Mirror == true;
    public bool CanHoldFeet => _unit?.Abilities.Feet == true && (Edit.Power != 1 || Edit.Poses.Count > 0);
    public bool CanHoldWeapon => _unit?.Abilities.Weapon == true && (Edit.Power != 1 || Edit.Poses.Count > 0);

    public bool IsMirrored
    {
        get => Edit.IsMirrored;
        set => Change("", edit => edit with { IsMirrored = value });
    }

    public bool IsReversed
    {
        get => Edit.IsReversed;
        set => Change("", edit => edit with { IsReversed = value });
    }

    public bool HoldsFeet
    {
        get => Edit.HoldsFeet;
        set => Change("", edit => edit with { HoldsFeet = value });
    }

    public bool HoldsWeapon
    {
        get => Edit.HoldsWeapon;
        set => Change("", edit => edit with { HoldsWeapon = value });
    }

    // Składanie

    /// <summary>Początek i koniec kawałka, który zostaje z ruchu.</summary>
    public IReadOnlyList<PlaceRow> TrimRows { get; private set; } = [];

    public bool CanMix => _unit?.Abilities.Parts == true && Sources.Count > 1;

    public PartChoice Part
    {
        get => PartChoice.All.First(choice => choice.Part == Edit.Mix.Layer?.Part);
        set
        {
            if (value is null || value.Part == Edit.Mix.Layer?.Part)
                return;
            // Nogi najczęściej mają iść, a ręce uderzać.
            var wanted = value.Part == MovePart.Legs ? "move" : "attack";
            var move = Edit.Mix.Layer?.Move ?? Sources.Where(row => row.Key != SelectedKey).OrderByDescending(row => row.Name.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)).FirstOrDefault()?.Key;
            ChangeMix(mix => mix with { Layer = value.Part is { } part && move is not null ? new(move, part) : null });
        }
    }

    public bool HasLayer => Edit.Mix.Layer is not null;

    public MoveRow? LayerMove
    {
        get => _isFilling ? null : Sources.FirstOrDefault(row => row.Key == Edit.Mix.Layer?.Move);
        set
        {
            if (value is not null && Edit.Mix.Layer is { } layer && layer.Move != value.Key)
                ChangeMix(mix => mix with { Layer = layer with { Move = value.Key } });
        }
    }

    public IReadOnlyList<JoinedRow> Joined { get; private set; } = [];

    /// <summary>Marsz przesuwa jednostkę z jedną prędkością przez cały klip, więc nic nie da się do niego dołączyć.</summary>
    public bool CanJoin => HasMove && Original!.MovementSpeed == 0;

    public void Join(MoveRow row)
    {
        if (CanJoin)
            ChangeMix(mix => mix with { Next = [.. mix.Next, row.Key] });
    }

    public void RemoveJoined(JoinedRow row) => ChangeMix(mix => mix with { Next = [.. mix.Next.Index().Where(item => item.Index != row.Index).Select(item => item.Item)] });

    // Przesunięte znaczniki dotyczyły poprzedniego złożenia. Ustawione pozy zostają przy swojej chwili ruchu, także po przycięciu jego początku.
    private void ChangeMix(Func<MoveMix, MoveMix> change, string field = "") => Change(field, edit => change(edit.Mix) is var mix && mix == edit.Mix ? edit : edit with
    {
        Mix = mix,
        Markers = [],
        Poses = mix.From == edit.Mix.From ? edit.Poses : [.. edit.Poses.Select(pose => pose with { Time = pose.Time + edit.Mix.From - mix.From })],
    });

    // Dźwięk i efekt

    public IReadOnlyList<PlaceRow> ScoreRows { get; private set; } = [];
    public bool HasScore => HasMove && (ScoreRows.Count > 0 || Edit.Mix.Next.Count > 0);

    public bool FollowsHit
    {
        get => Edit.FollowsHit;
        set => Change("", edit => edit with { FollowsHit = value });
    }

    public string LengthText => Timing is not { } timing || Original is not { } original ? ""
        : IsNewMove ? $"Trwa {timing.Duration:0.00} s."
        : Math.Abs(timing.Duration - original.Clip.Duration) < 0.005 ? $"Trwa {timing.Duration:0.00} s, tyle co w grze." : $"Trwa {timing.Duration:0.00} s, a w grze {original.Clip.Duration:0.00} s.";

    /// <summary>Czego ta zmiana nie obejmuje.</summary>
    public string MoveNote
    {
        get
        {
            if (Timing is not { } timing || Original is not { } original)
                return "";
            var edit = Edit;
            return string.Join('\n',
            [
                .. NewNote is { Length: > 0 } about ? (string[])[about] : [],
                .. BorrowNote is { Length: > 0 } note ? (string[])[note] : [],
                .. timing.HasHit ? [] : (string[])["Ten klip nie ma znacznika trafienia, więc zamach, uderzenie i powrót nie mają osobnego tempa."],
                // H5-Render: docs/pseudocode/sound.md §11, VA 00B1A260
                .. (IsNewMove ? Whole : original)?.Sound is { IsLooped: true } && !edit.IsOriginal ? (string[])["Dźwięk tego ruchu gra w pętli przez cały czas, więc się nie przesuwa."] : [],
                .. edit.Mix.Next.Count > 0 && timing.Markers.Count(marker => marker.Marker.Text == MoveTiming.Hit) > 1 ? (string[])["Ruch ma kilka trafień, a gra zna tylko jedno. Obrażenia i reakcja wroga wypadają przy ostatnim, więc wcześniejszy cios wygląda jak nieudany."] : [],
                .. CanJoin ? [] : (string[])["Do marszu nie da się dołączyć innego ruchu, bo gra przesuwa jednostkę z jedną prędkością przez cały klip."],
                .. edit.IsMirrored ? (string[])["Pozostałe ruchy dalej zaczynają się w zwykłej postawie, więc przejście może być widoczne. Najlepiej odbić też postawę i marsz."] : [],
                .. edit.Poses.Count > 0 && (edit.IsMirrored || edit.Power != 1) ? (string[])["Lustro i siła nie zmieniają ustawionych póz."] : [],
            ]);
        }
    }

    public bool CanReset => HasMove && Edit != FindStart(SelectedKey!);
    public bool CanUndo => IsReady && _histories.TryGetValue(_id!, out var history) && history.Count > 0;

    /// <summary>Widać oryginał obok zmienionego ruchu.</summary>
    public bool IsComparing
    {
        get => field && IsReady;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public ModelContent? OriginalModel => IsComparing ? Model : null;

    /// <summary>Oryginał gra w swoim tempie od tej samej chwili, więc od razu widać różnicę.</summary>
    public ModelPose? OriginalPose
    {
        get
        {
            if (OriginalModel is not { } model || Original is not { Clip.Duration: > 0 } content)
                return null;
            var time = Player.Elapsed * content.SpeedFactor;
            var repeats = MathF.Floor(time / content.Clip.Duration);
            return _session.Animator?.GetPose(model, content, time - repeats * content.Clip.Duration, repeats * content.Clip.Duration);
        }
    }

    public string ModName
    {
        get => _session.ModName;
        set
        {
            _session.ModName = value;
            PropertyChanged?.Invoke(this, new(nameof(CanSave)));
            PropertyChanged?.Invoke(this, new(nameof(SaveHint)));
        }
    }

    public string Problem { get; private set; } = "";
    public bool CanSave => IsReady && SaveHint.Length == 0;
    public bool CanRestore => IsReady && !_isSaving && _library is { HasLinks: true } && _check is { IsSaved: true };

    /// <summary>Dlaczego nie można teraz zapisać. Pusty tekst, gdy można.</summary>
    public string SaveHint => _isSaving ? "Zapisywanie…"
        : _session.GameFolder is not { IsReady: true } game ? "Najpierw wskaż folder gry."
        : game.FindModPath(ModName) is null ? "Wpisz nazwę moda, która może być nazwą pliku."
        : !IsReady ? ""
        : _edits.Moves.Count == 0 ? "Żaden ruch tej jednostki nie jest jeszcze zmieniony."
        : _library is not { HasLinks: true } || _check is null ? "Sprawdzam zmiany…"
        : _check.Blocked.Count > 0 ? "Najpierw popraw to, co jest wyżej na czerwono."
        : _edits.Reach == KitReach.Ask && _check.Sharers.Count > 0 ? "Wybierz, kto ma dostać zmianę."
        : _check.IsInGame ? "Gra ma już te ruchy."
        : "";

    public string BlockedText => _check is { } check ? string.Join('\n', check.Blocked) : "";

    /// <summary>Kto jeszcze ma te ruchy.</summary>
    public string SharersText => _check is not { Sharers.Count: > 0 } check ? "" : $"Te same ruchy mają też: {ShortenList(check.Sharers)}. Kto ma dostać zmianę?";
    public string ReplacedText => _check is not { Replaced.Count: > 0 } check ? "" : $"Zapis zastąpi ruchy z pliku .glb: {string.Join(", ", check.Replaced)}.";

    /// <summary>W modzie mieszczą się ruchy jednostki tylko z jednego projektu.</summary>
    public string OtherProjectText => IsReady && Project is { Saved: null } && _session.Moves.FindSaved(UnitPath) is { } other
        ? $"W modzie są teraz ruchy tej jednostki z projektu „{other.Name}”.{(_edits.Moves.Count > 0 ? " Zapis je zastąpi." : "")}" : "";

    public bool CanChooseReach => IsReady && _edits.Moves.Count > 0;
    public bool ChangesOnlyHere { get => _edits.Reach == KitReach.OnlyHere; set => ChooseReach(value, KitReach.OnlyHere); }

    /// <summary>Gdy nikt inny nie ma tych ruchów, nie ma o co pytać.</summary>
    public bool ChangesEverywhere { get => _edits.Reach == KitReach.Everywhere || _edits.Reach == KitReach.Ask && _check is { Sharers.Count: 0 }; set => ChooseReach(value, KitReach.Everywhere); }

    private void ChooseReach(bool isChosen, KitReach reach)
    {
        if (!isChosen || !CanChooseReach || _edits.Reach == reach)
            return;
        Remember();
        _lastEdit = null;
        Put(_edits with { Reach = reach });
    }

    /// <summary>Wynik ostatniego zapisu.</summary>
    public string Result { get; private set; } = "";
    public bool HasFailed { get; private set; }

    /// <summary>Wczytuje jednostkę projektu, który jest na wierzchu. Po zmianie spisu plików wczytuje ją jeszcze raz.</summary>
    private async void Load()
    {
        var opening = ++_opening;
        Settle();
        if (_session.Moves.CurrentId != _id)
        {
            (_unit, _check, _original, _source, Timing, _lastEdit, Result, Problem, HasFailed) = (null, null, null, null, null, null, "", "", false);
            _checking++;
            (_id, _typedName) = (_session.Moves.CurrentId, null);
            _edits = Project?.Edits ?? new("", new Dictionary<string, MoveEdit>());
            (Moves, Sources, BaseChoices, Donors, EmptyText) = ([], [], [], [], IsStart ? "" : "Wczytywanie…");
            Player.Show(_library, null, [], null);
            PropertyChanged?.Invoke(this, new(null));
        }
        if (IsStart || _library is not { } library)
            return;
        if (library.GetFile(UnitPath) is not { } file || _session.MoveStudio is not { } studio)
        {
            Fail($"Gra nie ma już pliku {UnitPath}, od którego zaczyna ten projekt.");
            return;
        }
        MoveUnit unit;
        Dictionary<string, MoveUnit> donors;
        var paths = FindDonorPaths();
        try
        {
            (unit, donors) = await Task.Run(() => studio.Open(library, file) is var opened ? (opened, OpenDonors(studio, library, opened, paths)) : default);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            // Pełny spis przyjdzie za chwilę i otworzy jednostkę jeszcze raz.
            if (opening == _opening)
                Fail(library.HasLinks ? e.Message : "Czekam na odczyt powiązań między plikami…");
            return;
        }
        if (opening != _opening)
            return; // W tym czasie otwarto co innego.
        var shown = Player.Selected;
        var isSame = _unit is not null;
        (_unit, _unitLibrary, EmptyText) = (unit, library, "");
        (_original, _source) = (null, null);
        _isFilling = true;
        SetDonors(donors);
        PropertyChanged?.Invoke(this, new(nameof(PoseBone)));
        ReadPoseBones();
        PropertyChanged?.Invoke(this, new(nameof(PoseBones)));
        _isFilling = false;
        ListMoves();
        ShowSources();
        PlayMoves(isSame ? shown?.Animation?.Key : null, isSame);
        PropertyChanged?.Invoke(this, new(null));
        Check();

        void Fail(string text)
        {
            if (_unit is not null)
                return;
            EmptyText = text;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    /// <summary>Widok zniknął z ekranu albo program się zamyka, więc zmiana nie może czekać.</summary>
    public void Settle()
    {
        if (!_settling.IsEnabled)
            return;
        _settling.Stop();
        _session.Moves = _session.Moves.Update(_id!, project => project with { Edits = _edits });
        ProjectsChanged?.Invoke();
        Check();
    }

    public void MoveMarker(int index, float time) => Change($"znacznik {index}", edit => edit.MoveMarker(index, time));

    public void Reset() => Change("", _ => FindStart(SelectedKey!));

    public void Undo()
    {
        if (!CanUndo)
            return;
        _lastEdit = null;
        Put(_histories[_id!].Pop());
        // Cofnięta zmiana może korzystać z jednostki, którą w tym czasie usunięto z projektu.
        if (_edits.FindDonors().Any(path => !_donors.ContainsKey(path)))
            Load();
    }

    /// <summary>Kolejne ruchy tego samego suwaka po puszczeniu myszy cofają się osobno.</summary>
    public void EndEdit() => _lastEdit = null;

    public async void Save()
    {
        if (!CanSave || _unit is not { } unit || _library is not { } library)
            return;
        Settle();
        var (id, edits, mod) = (_id!, _edits, _session.GameFolder!.FindModPath(ModName)!);
        await Write(id, edits, () => _session.MoveStudio!.Save(library, unit, edits, mod),
            files => $"Zapisano w UserMODs/{Path.GetFileName(mod)}: {ResourceText.Count(edits.Moves.Count, "ruch", "ruchy", "ruchów")}, {ResourceText.Count(files.Count, "plik", "pliki", "plików")}. {(edits.Reach == KitReach.OnlyHere ? "Dotyczą tylko tej jednostki. " : "")}Gra pokaże je po ponownym uruchomieniu.");
    }

    /// <summary>Zdejmuje ruchy tej jednostki z modów. Zmiany w projekcie, z którego były, też znikają, ale „Cofnij” je przywraca.</summary>
    public async void Restore()
    {
        if (!CanRestore || _unit is not { } unit || _library is not { } library)
            return;
        Settle();
        var id = _id!;
        var isOwn = Project is { Saved: not null } || _session.Moves.FindSaved(UnitPath) is null;
        var isDone = await Write(id, null, () => _session.MoveStudio!.Restore(library, unit), _ => $"Gra ma znowu oryginalne ruchy tej jednostki.{(isOwn ? "" : " Zmiany w tym projekcie zostały.")}");
        if (isDone && isOwn && _id == id && _edits.Moves.Count > 0)
        {
            Remember();
            Put(_edits with { Moves = new Dictionary<string, MoveEdit>() });
        }
    }

    /// <param name="edits">Ruchy, które po zapisie będą w modzie, albo null, gdy mają z niego zniknąć.</param>
    private async Task<bool> Write(string id, UnitMoveEdits? edits, Func<IReadOnlyList<string>> write, Func<IReadOnlyList<string>, string> describe)
    {
        (_isSaving, Result, HasFailed) = (true, "", false);
        PropertyChanged?.Invoke(this, new(null));
        try
        {
            Result = describe(await Task.Run(write));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            (Result, HasFailed) = ($"Nie zapisano moda. {e.Message}", true);
        }
        _isSaving = false;
        if (!HasFailed)
        {
            _check = null; // Policzy je od nowa świeży spis.
            _checking++;
            MarkSaved(id, edits);
            _session.RefreshGameFolder();
        }
        PropertyChanged?.Invoke(this, new(null));
        return !HasFailed;
    }

    private void MarkSaved(string id, UnitMoveEdits? edits)
    {
        var projects = _session.Moves.MarkSaved(id, edits);
        if (projects.Items.SequenceEqual(_session.Moves.Items))
            return;
        _session.Moves = projects;
        Start.Show();
        ProjectsChanged?.Invoke();
    }

    private void FollowLibrary()
    {
        _library = _session.Library;
        Lighting.Find(_library);
        Start.Picker.Follow(_library);
        DonorPicker.Follow(_library);
        if (_library is null)
            (_unit, _original, _source, Timing, _check, Moves, Sources) = (null, null, null, null, null, [], []);
        Load();
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <param name="field">Kolejne zmiany tego samego pola cofa się razem. Pusty tekst to zawsze osobna zmiana.</param>
    private void Change(string field, Func<MoveEdit, MoveEdit> change)
    {
        if (SelectedKey is not { } key || !HasMove)
            return;
        var (before, after) = (Edit, change(Edit));
        if (after == before)
            return;
        if (field.Length == 0 || _lastEdit != (key, field))
            Remember();
        _lastEdit = field.Length == 0 ? null : (key, field);
        // Sam wybór „stopy na ziemi” przy zwykłej sile nic nie zmienia, więc taki przepis znika.
        Put(_edits.Set(key, after));
    }

    private void Remember()
    {
        if (!_histories.TryGetValue(_id!, out var history))
            _histories[_id!] = history = [];
        history.Push(_edits);
    }

    /// <param name="wanted">Klucz ruchu, który ma być zaznaczony. Null, gdy zostaje ten sam.</param>
    private void Put(UnitMoveEdits edits, string? wanted = null)
    {
        (_edits, _check, Result, HasFailed) = (edits, null, "", false);
        if (HasAllMoves)
            MarkMoves();
        else
        {
            var chosen = wanted ?? SelectedKey;
            ListMoves();
            ShowSources();
            PlayMoves(chosen, isSame: true);
        }
        _checking++; // Sprawdzenie, które jeszcze trwa, dotyczy poprzedniego stanu.
        _settling.Stop();
        _settling.Start();
        ShowMove();
        Reshape();
    }

    private void MarkMoves()
    {
        foreach (var row in Moves)
            row.Mark(_edits.Moves.ContainsKey(row.Animation.Key));
    }

    private void ShowMove()
    {
        var previous = Timing;
        Timing = Source is { } source ? new(source.Clip, Edit) : null;
        ShowBases();
        // Liczenie od nowa daje taki sam klip, a nowe suwaki uciekłyby spod myszy.
        if (FindRowsOf() != _rowsOf)
            CreateRows();
        Joined = [.. Edit.Mix.Next.Index().Select(item => new JoinedRow(item.Index, Sources.FirstOrDefault(row => row.Key == item.Item)?.Title ?? "nieznany ruch"))];
        // Zatrzymany podgląd zostaje przy tej samej pozie, choć po zmianie tempa wypada ona w innej chwili.
        if (previous is not null && Timing is not null && previous != Timing && !Player.IsPlaying && !Player.IsHeld && _lastEdit is not null)
            _keptPose = previous.ToSource(Player.Time);
        PlaceRow[] rows = Timing is null ? [] : Timing.HasHit ? [_tempo, _windup, _strike, _back, _power] : [_tempo, _power];
        // Nowa lista zabrałaby suwak spod myszy.
        if (!rows.SequenceEqual(Rows))
            Rows = rows;
        foreach (var row in rows.Concat(LengthRows).Concat(TrimRows).Concat(ScoreRows))
            row.Refresh();
        _blend?.Refresh();
        _shownPose = ChosenPose;
        PropertyChanged?.Invoke(this, new(null));
    }

    private (AnimationContent? Original, float? Length, bool HasStance, bool HasSound, bool HasEffect) _rowsOf; // Ruch z gry, długość całego klipu i to, co się przesuwa. Dla nich powstały suwaki z sekundami.

    private (AnimationContent?, float?, bool, bool, bool) FindRowsOf()
    {
        var own = IsNewMove ? Whole : Original; // Nowy ruch bierze dźwięk i efekt od tego, od którego zaczyna.
        var hasStance = HasStance;
        return (Original, hasStance ? null : Whole?.Clip.Duration, hasStance, own?.Sound is { IsLooped: false }, own?.Effect is not null);
    }

    private void CreateRows()
    {
        _rowsOf = FindRowsOf();
        LengthRows = _rowsOf.HasStance ? [LengthRow] : [];
        const double shortest = 0.1, most = 5;
        var length = Math.Round(_rowsOf.Length ?? 0, 2);
        TrimRows = _rowsOf is not { Original: not null, Length: not null } ? [] :
        [
            Create("Początek kawałka", 0, length, (0, Math.Max(0, length - shortest)), () => Edit.Mix.From,
                value => ChangeMix(mix => mix with { From = (float)Math.Min(value, (mix.To ?? length) - shortest) }, "Początek")),
            Create("Koniec kawałka", 0, length, (Math.Min(shortest, length), length), () => Edit.Mix.To ?? length,
                value => ChangeMix(mix => mix with { To = value >= length ? null : (float)Math.Max(value, mix.From + shortest) }, "Koniec")),
        ];
        ScoreRows =
        [
            .. !_rowsOf.HasSound ? [] : (PlaceRow[])[Create("Dźwięk później o", -1, 1, (-most, most), () => Edit.SoundShift, value => Change("Dźwięk", edit => edit with { SoundShift = (float)value }))],
            .. !_rowsOf.HasEffect ? [] : (PlaceRow[])[Create("Efekt później o", -1, 1, (-most, most), () => Edit.EffectShift, value => Change("Efekt", edit => edit with { EffectShift = (float)value }))],
        ];

        static PlaceRow Create(string name, double minimum, double maximum, (double, double) limit, Func<double> read, Action<double> write) =>
            new(name, null, "s", minimum, maximum, 0.02, limit, () => Math.Round(read(), 2), write) { Digits = 2 };
    }

    private float? _keptPose;

    /// <summary>Liczy zaznaczony ruch od nowa. Gdy suwak jest szybszy niż obliczenia, liczy tylko ostatni stan.</summary>
    private async void Reshape()
    {
        _isStale = true;
        if (_isShaping)
            return;
        _isShaping = true;
        while (_isStale)
        {
            _isStale = false;
            if (_unit is not { } unit || _unitLibrary is not { } library || Player.Selected?.Animation is not { } animation)
                break;
            var edit = _edits.Find(animation.Key);
            try
            {
                var shown = await Task.Run(() => _session.MoveStudio!.Show(library, unit, animation, edit));
                // Ruch, który dopiero się czyta, pokaże sam odczyt, już z tymi zmianami.
                if (_unit != unit || Player.Selected?.Animation != animation || Original is null)
                    continue;
                Problem = "";
                _source = (animation, shown);
                Player.Swap(unit.Model, shown.Content);
                if (_keptPose is { } pose && Timing is { } timing && !_isStale)
                    (_keptPose, Player.Time) = (null, timing.ToNew(pose));
            }
            catch (Exception e) when (IsDiskProblem(e))
            {
                Problem = $"Nie da się pokazać tego ruchu. {e.Message}";
                PropertyChanged?.Invoke(this, new(nameof(Problem)));
            }
        }
        _isShaping = false;
    }

    private Func<AnimationContent>? FindReader(ModelAnimation animation)
    {
        if (_unit is not { } unit || _unitLibrary is not { } library || _session.MoveStudio is not { } studio)
            return null;
        var edit = _edits.Find(animation.Key);
        return () =>
        {
            var original = studio.Show(library, unit, animation, NewMove.IsNew(animation.Key) ? NewMove.Start : new()).Content;
            var shown = studio.Show(library, unit, animation, edit);
            (_original, _source) = ((animation, original), (animation, shown));
            return shown.Content;
        };
    }

    /// <summary>Sprawdza w tle, kogo dotyczy zapis i czy gra ma już te ruchy.</summary>
    private async void Check()
    {
        if (_unit is not { } unit || _library is not { HasLinks: true } library || library != _unitLibrary)
            return;
        var checking = ++_checking;
        var edits = _edits;
        MoveCheck? check = null;
        var problem = "";
        try
        {
            check = await Task.Run(() => _session.MoveStudio!.Check(library, unit, edits));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problem = $"Nie da się sprawdzić zmian. {e.Message}";
        }
        if (checking != _checking)
            return;
        (_check, Problem) = (check, problem);
        // Mod mógł się zmienić poza tą zakładką, więc decyduje to, co naprawdę jest w grze.
        if (check is { IsInGame: true })
            MarkSaved(_id!, edits);
        else if (check is { IsSaved: false } || check is not null && Project?.Saved == edits)
            MarkSaved(_id!, null);
        PropertyChanged?.Invoke(this, new(null));
    }

    private PlaceRow CreateTempo(string name, Func<MoveEdit, float> read, Func<MoveEdit, float, MoveEdit> write) => CreateRow(name, SlowestPercent, FastestPercent, TempoLimit, read, write);

    private PlaceRow CreateRow(string name, double minimum, double maximum, (double, double) limit, Func<MoveEdit, float> read, Func<MoveEdit, float, MoveEdit> write) =>
        new(name, null, "%", minimum, maximum, 5, limit, () => Math.Round(read(Edit) * 100, 1), value => Change(name, edit => write(edit, (float)Math.Round(value / 100, 2))));

    private static string ShortenList(IReadOnlyList<string> names) => names.Count <= 6 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(6))} i jeszcze {names.Count - 6}";

    private static bool IsDiskProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;
}
