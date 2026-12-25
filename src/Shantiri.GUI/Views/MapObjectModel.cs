using System.ComponentModel;
using System.IO;
using System.Numerics;
using System.Text;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Stan widoku Projektant obiektów: szablony z gry, składany obiekt mapy, jego podgląd i zapis do moda. Pliki gry pozostają bez zmian.</summary>
internal sealed class MapObjectModel : INotifyPropertyChanged
{
    private readonly CoreSession _session;

    // Otwarcie innego szablonu nie gubi pracy. Opisy zostają do zamknięcia programu.
    private readonly Dictionary<string, Work> _works = new(StringComparer.OrdinalIgnoreCase);

    private IResourceLibrary? _library;
    private Work? _work;
    private PartRow? _part;
    private MapObjectLook? _look;
    private string? _path;
    private int _opening, _reading, _writing;
    private bool _isSaving, _isBlocked;
    private PosedModel? _ground;

    public MapObjectModel(CoreSession session)
    {
        _session = session;
        Player = new(session);
        Sound = new(session);
        Templates.Picked += file => Open(file.Path);
        Assets.Picked += file => SetBlock(file);
        Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or nameof(AnimationPlayer.Pose))
                PropertyChanged?.Invoke(this, new(nameof(Pose)));
        };
        session.PropertyChanged += (_, _) =>
        {
            PropertyChanged?.Invoke(this, new(nameof(SharpTextures)));
            if (_library != _session.Library)
                Open(_path);
        };
        Open(null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public TemplateList Templates { get; } = new();
    public AssetList Assets { get; } = new();
    public AnimationPlayer Player { get; }
    public SoundPreview Sound { get; }
    public SceneLighting Lighting { get; } = new();
    public IModelRenderer? Renderer => _session.Renderer;

    /// <summary>Ustawienie z widoku Obiekt.</summary>
    public bool SharpTextures => _session.SharpTextures;

    public bool IsReady { get; private set; }
    public bool IsEmpty => !IsReady;
    public string EmptyText { get; private set; } = "";

    public string Title => _work is null ? "" : Design!.Name.Trim() is { Length: > 0 } name ? name : $"Nowy obiekt: {TypeTitle}";
    public string Origin => _work is null ? "" : Design!.IsOwn ? "Twój obiekt. Zapis go zmieni." : $"Z szablonu {Design.File.ShortName}. Szablon się nie zmieni.";
    public string TypeTitle => Design?.Type.Title ?? "";
    public string About => Design?.Type.About ?? "";

    /// <summary>Działania budynków, które ma gra. Puste, gdy działanie wynika z samego typu.</summary>
    public IReadOnlyList<BehaviourChoice> Behaviours { get; private set; } = [];
    public bool HasBehaviours => Behaviours.Count > 0;

    public BehaviourChoice? Behaviour
    {
        get => Behaviours.FirstOrDefault(choice => choice.Value == Design?.Behaviour);
        set
        {
            // Przy wymianie listy pole wyboru zgłasza na chwilę brak wyboru.
            if (value is not null && Design is { } design && value.Value != design.Behaviour)
                Change(design.SetBehaviour(value.Value));
        }
    }

    // Podgląd

    public ModelContent? Model => _look?.Model;
    public bool HasModel => Model is not null;

    /// <summary>Kamera zostaje na miejscu, dopóki obiekt ma ten sam model.</summary>
    public string? Subject => _work is null ? null : $"{_path}#{Design!.Current.Find(MapObjectSlot.Model.Field)?.Link?.Path}";

    /// <summary>Dlaczego nie ma czego pokazać.</summary>
    public string LookText => !IsReady ? "" : _look?.Problem ?? "Wczytywanie…";

    /// <summary>Poza razem z polami mapy pod obiektem.</summary>
    public ModelPose? Pose
    {
        get
        {
            if (_ground is null || Model is not { } model || !ShowsTiles)
                return Player.Pose;
            var pose = Player.Pose ?? new([], [.. model.Parts.Select(_ => 1f)]);
            return pose with { Models = [.. pose.Models, _ground] };
        }
    }

    /// <summary>Jak daleko od środka modelu sięgają pola mapy. Początkowa kamera obejmuje je razem z obiektem.</summary>
    public float GroundReach => Design is { } design && Model is { } model ? TileGround.FindReach(design, (model.Min + model.Max) / 2) : 0;

    public bool ShowsTiles
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Pose)));
        }
    } = true;

    /// <summary>Kolory pól w podglądzie. Podaje je widok, bo są w motywie.</summary>
    public Func<TileColor, Vector3>? FindColor { get; init; }

    public bool CanBeOwned => Design?.Type.HasOwner == true;

    public bool ShowsOwned
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(ShowsOwned)));
            ReadLook(keepsAnimation: false);
        }
    }

    // Klocki

    public IReadOnlyList<PartRow> Parts { get; private set; } = [];

    /// <summary>Null także wtedy, gdy lista jest pusta. Klocek wraca, gdy znowu na niej jest.</summary>
    public PartRow? SelectedPart
    {
        get => _part is { } part && Parts.Contains(part) ? part : null;
        set
        {
            if (value is null || value == _part)
                return; // Lista traci zaznaczenie na chwilę, gdy dostaje nowe pozycje.
            var isSame = value.IsSame(_part);
            _part = value;
            if (isSame)
                return;
            if (_work is not null)
                _work.LastEdit = null; // Zmiana po powrocie do klocka cofa się osobno.
            ShowAssets();
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public bool PicksAsset => IsReady && SelectedPart is { Slot: not null };
    public bool PicksTiles => IsReady && SelectedPart is { Kind: PartKind.Tiles };
    public bool PicksTexts => IsReady && SelectedPart is { Kind: PartKind.Texts };
    public bool CanRemoveBlock => SelectedPart is { Slot: { } slot } && Design?.Current.Find(slot.Field) is { Link: not null } or { Object: not null };

    public string Name
    {
        get => Design?.Name ?? "";
        set
        {
            if (Design is { } design)
                Change(design with { Name = value }, nameof(Name));
        }
    }

    public string Description
    {
        get => Design?.Description ?? "";
        set
        {
            if (Design is { } design)
                Change(design with { Description = value }, nameof(Description));
        }
    }

    public IReadOnlyList<TileCell> Tiles { get; private set; } = [];
    public int TileColumns { get; private set; } = 1;

    /// <summary>Co wstawia kliknięcie pola.</summary>
    public MapTileUse Tool { get; private set; } = MapTileUse.Blocked;
    public bool PlacesBlocked { get => Tool == MapTileUse.Blocked; set => SetTool(value, MapTileUse.Blocked); }
    public bool PlacesEntry { get => Tool == MapTileUse.Entry; set => SetTool(value, MapTileUse.Entry); }
    public bool PlacesNothing { get => Tool == MapTileUse.Free; set => SetTool(value, MapTileUse.Free); }

    /// <summary>Obiekt z gry z tym samym modelem ma swoje pola.</summary>
    public bool CanTakeTiles => _look?.Use is { } use && use.Blocked.Count + use.Entries.Count > 0;
    public string TakeTilesText => $"Pola jak w obiekcie {_look?.Use?.Source.ShortName}";

    // Zapis

    /// <summary>Zapis XDB, który trafi do moda.</summary>
    public string Source { get; private set; } = "";

    public IReadOnlyList<MapObjectProblem> Problems { get; private set; } = [];
    public bool CanUndo => IsReady && _work!.Past.Count > 0;
    public bool CanRedo => IsReady && _work!.Future.Count > 0;

    /// <summary>Nazwa moda, do którego trafi obiekt.</summary>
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

    public bool CanSave => SaveHint.Length == 0;

    /// <summary>Dlaczego nie można teraz zapisać. Pusty tekst, gdy można.</summary>
    public string SaveHint => _isSaving ? "Zapisywanie…"
        : !IsReady ? ""
        : _session.GameFolder is not { IsReady: true } game ? "Najpierw wskaż folder gry."
        : game.FindModPath(ModName) is null ? "Wpisz nazwę moda, która może być nazwą pliku."
        : _isBlocked ? "Najpierw popraw to, co jest zaznaczone na czerwono."
        : !Design!.IsChanged ? "Obiekt nie ma jeszcze zmian do zapisania."
        : "";

    /// <summary>Wynik ostatniego zapisu.</summary>
    public string SaveResult { get; private set; } = "";
    public bool SaveFailed { get; private set; }

    private MapObjectDesign? Design => _work?.Design;

    /// <summary>Otwiera szablon albo własny obiekt.</summary>
    public void Show(string path)
    {
        if (path != _path || !IsReady && !_isSaving)
            Open(path);
    }

    private async void Open(string? path)
    {
        var opening = ++_opening;
        if (_library != _session.Library)
        {
            Lighting.Find(_session.Library);
            Templates.Show(_session.Library);
        }
        if (path != _path)
            SaveResult = "";
        (_library, _path, _work, _look, IsReady, Behaviours) = (_session.Library, path, null, null, false, []);
        Player.Show(_library, null, [], null);
        var file = path is null ? null : _library?.GetFile(path);
        EmptyText = path is null ? "Wybierz szablon z listy po lewej. Decyduje on o tym, jak obiekt działa w grze."
            : file is null ? _session.IsLibraryLoading ? "Wczytywanie spisu plików…" : $"Gra nie ma już pliku {path}."
            : _library is not { HasLinks: true } ? "Trwa odczyt powiązań między plikami. Obiekt otworzy się za chwilę."
            : "Wczytywanie…";
        ShowDesign();
        if (file is null || _library is not { HasLinks: true } library)
            return;

        MapObjectDesign? design = null;
        BehaviourChoice[] behaviours = [];
        try
        {
            (design, behaviours) = await Task.Run(() => (MapObjectDesign.Open(library, file), BehaviourChoice.Find(library, file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            EmptyText = $"Nie da się użyć tego obiektu jako szablonu. {e.Message}";
        }
        if (opening != _opening)
            return; // W tym czasie otwarto co innego.
        if (design is not null)
        {
            if (_works.TryGetValue(path!, out var work))
                work.Convert(old => old.Template == design.Template ? old : old.MoveTo(design, library));
            else
                _works[path!] = work = new() { Design = design };
            (_work, Behaviours, IsReady) = (work, behaviours, true);
            Templates.Select(file);
        }
        ShowDesign();
        ReadLook(keepsAnimation: false);
    }

    public async void Save()
    {
        if (!CanSave || _library is not { } library || Design is not { } design || _path is not { } path)
            return;
        var mod = _session.GameFolder!.FindModPath(ModName)!;
        // Od tej chwili obiekt jest nieczynny, żeby zmiana zrobiona w trakcie zapisu nie przepadła.
        (_isSaving, IsReady, EmptyText) = (true, false, "Zapisywanie moda…");
        ShowDesign();
        try
        {
            var result = await Task.Run(() => library.SaveMapObject(mod, design));
            _works.Remove(path); // Szablon wraca do stanu z gry, a własny obiekt otworzy się już z moda.
            (_isSaving, SaveFailed) = (false, false);
            if (_path == path)
                (_path, _work, _look, EmptyText) = (result.Path, null, null, "Wczytywanie zapisanego obiektu…");
            SaveResult = $"Zapisano w UserMODs/{Path.GetFileName(mod)}. Obiekt to {result.Path}, a w edytorze map szukaj go w folderze Shantiri."
                + (result.NeededMods.Count == 0 ? "" : $" Używa plików z innych modów, więc zostaw je w grze: {string.Join(", ", result.NeededMods)}.");
            ShowDesign();
            _session.RefreshGameFolder();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (_isSaving, SaveFailed, SaveResult) = (false, true, $"Nie zapisano moda. {e.Message}");
            IsReady = _work is not null;
            ShowDesign();
        }
    }

    public void RemoveBlock() => SetBlock(null);

    private void SetBlock(ResourceFile? file)
    {
        if (Design is { } design && SelectedPart?.Slot is { } slot)
            Change(design.SetBlock(slot, file), slot.Field);
    }

    /// <summary>Dopasowuje animacje i grunt do modelu.</summary>
    public void Fit()
    {
        if (Design is { } design)
            Change(design.Fit(_look?.Use));
    }

    public void TakeTiles()
    {
        if (Design is { } design && _look?.Use is { } use)
            Change(design.TakeTiles(use));
    }

    /// <summary>Drugie kliknięcie tym samym narzędziem zwalnia pole.</summary>
    public void Press(MapTile tile)
    {
        if (Design is { } design)
            Change(design.SetTile(tile, design.GetTile(tile) == Tool ? MapTileUse.Free : Tool));
    }

    public void Undo() => Return(CanUndo, work => work.Undo());

    public void Redo() => Return(CanRedo, work => work.Redo());

    private void Return(bool canReturn, Action<Work> step)
    {
        if (!canReturn)
            return;
        step(_work!);
        ShowDesign();
        ReadLook();
    }

    /// <param name="edit">Kolejne zmiany tego samego miejsca cofa się razem.</param>
    private void Change(MapObjectDesign design, string? edit = null)
    {
        if (!IsReady || _work is not { } work || design == work.Design)
            return;
        var isSameLook = MapObjectSlot.For(design.Type).All(slot => ReferenceEquals(design.Current.Find(slot.Field), work.Design.Current.Find(slot.Field)));
        work.Change(design, edit);
        SaveResult = "";
        ShowDesign();
        if (!isSameLook)
            ReadLook();
    }

    private void ShowDesign()
    {
        Parts = Design is not { } design ? [] :
        [
            .. MapObjectSlot.For(design.Type).Select(slot => new PartRow(slot, design)),
            new(PartKind.Tiles, "Pola na mapie", "IconTiles", $"zajęte: {design.Blocked.Except(design.Entries).Count()}, wejścia: {design.Entries.Count}"),
            new(PartKind.Texts, "Nazwa i opis", "IconText", design.Name.Trim() is { Length: > 0 } name ? name : "brak nazwy"),
        ];
        SelectedPart = Parts.FirstOrDefault(part => part.IsSame(_part)) ?? Parts.FirstOrDefault(); // Zmienia się na przykład opis klocka.
        ShowAssets();
        ShowTiles();
        ShowSource();
        ShowProblems();
    }

    private void ShowProblems()
    {
        Problems = IsReady ? Design!.FindProblems(_look) : [];
        _isBlocked = Problems.Any(problem => problem.IsBlocking);
        // Pusta nazwa to początek pracy, a nie błąd programu, więc na liście komunikatów są tylko ostrzeżenia.
        _session.Messages.Report("mapobject", [.. Problems.Where(problem => !problem.IsBlocking).Select(problem =>
            new Message(MessageSeverity.Warning, $"Projektant obiektów, {Title}: {problem.Text}", ViewIds.MapObject))]);
        // Najpierw pozycje, a potem zaznaczenie. Lista gubi na stałe zaznaczenie, które dostała przed swoją pozycją.
        PropertyChanged?.Invoke(this, new(nameof(Parts)));
        PropertyChanged?.Invoke(this, new(null));
    }

    private void ShowAssets()
    {
        if (SelectedPart?.Slot is not { } slot || _library is not { } library || Design is not { } design)
            return;
        var file = design.Current.Find(slot.Field)?.Link?.File;
        Assets.Show(library, slot.Type, file);
        ShowSound(library, slot.Type == "Sound" ? file : null);
    }

    private async void ShowSound(IResourceLibrary library, ResourceFile? file)
    {
        GameSound? sound = null;
        try
        {
            if (file is not null)
                sound = await Task.Run(() => library.ReadSound(file, file.Extension == ".xdb" ? library.ReadObject(file) : null));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Dźwięku nie da się odsłuchać, ale wstawić można.
        }
        if (file is null || Assets.Current == file)
            Sound.Show(sound);
    }

    private void ShowTiles()
    {
        const int least = 3, most = 12;
        if (Design is not { } design)
        {
            (Tiles, _ground) = ([], null);
            return;
        }
        // Plansza jest zawsze o jedno pole większa niż to, co na niej jest, więc można ją powiększyć, stawiając pole na brzegu.
        var used = design.Blocked.Concat(design.Entries).Concat(design.Holes).ToArray();
        var reach = Math.Clamp(used.Select(tile => Math.Max(Math.Abs(tile.X), Math.Abs(tile.Y)) + 1).DefaultIfEmpty(0).Max(), least, most);
        TileColumns = 2 * reach + 1;
        var holes = design.Holes.ToHashSet();
        Tiles =
        [
            .. from row in Enumerable.Range(0, TileColumns)
               from column in Enumerable.Range(0, TileColumns)
               let tile = new MapTile(column - reach, reach - row)
               select new TileCell(tile, design.GetTile(tile), holes.Contains(tile)),
        ];
        _ground = FindColor is { } color ? TileGround.Create(design, color) : null;
        PropertyChanged?.Invoke(this, new(nameof(Pose)));
    }

    /// <summary>Składa zapis pliku w tle, bo trzeba przeczytać szablon.</summary>
    private async void ShowSource()
    {
        var writing = ++_writing;
        if (!IsReady || _library is not { } library || Design is not { } design)
        {
            Source = "";
            return;
        }
        string source;
        try
        {
            var shown = design.Name.Trim().Length > 0 ? design : design with { Name = "Bez nazwy" };
            var files = await Task.Run(() => library.CreateMapObject(shown));
            source = Encoding.UTF8.GetString(files.Files[files.Path]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            source = e.Message;
        }
        if (writing != _writing)
            return;
        Source = source;
        PropertyChanged?.Invoke(this, new(nameof(Source)));
    }

    /// <param name="keepsAnimation">Ta sama animacja ma grać dalej, o ile obiekt nadal ją ma. Bez tego gra ta, którą widać na mapie.</param>
    private async void ReadLook(bool keepsAnimation = true)
    {
        var reading = ++_reading;
        if (!IsReady || _library is not { } library || Design is not { } design)
            return;
        var isOwned = ShowsOwned && CanBeOwned;
        var look = await Task.Run(() => design.ReadLook(library, isOwned));
        if (reading != _reading || !IsReady)
            return; // W tym czasie obiekt znowu się zmienił.
        var idle = MapObjectDesign.FindIdle(look.Animations, isFree: CanBeOwned && !isOwned) ?? look.Animations.FirstOrDefault();
        var wanted = keepsAnimation && Player.Selected is { Animation: not null } played && look.Animations.Any(animation => (animation.Name, animation.Source) == (played.Name, played.Source))
            ? played : idle is null ? null : new(idle);
        // Poza należy do modelu, więc podgląd oddaje starą, zanim dostanie nowy model.
        _look = null;
        Player.Show(library, null, [], null);
        PropertyChanged?.Invoke(this, new(nameof(Pose)));
        _look = look;
        PropertyChanged?.Invoke(this, new(nameof(GroundReach)));
        PropertyChanged?.Invoke(this, new(nameof(Subject)));
        PropertyChanged?.Invoke(this, new(nameof(Model)));
        Player.Show(library, look.Model, look.Animations, wanted);
        ShowProblems();
    }

    private void SetTool(bool isOn, MapTileUse tool)
    {
        if (!isOn)
            return;
        Tool = tool;
        PropertyChanged?.Invoke(this, new(nameof(PlacesBlocked)));
        PropertyChanged?.Invoke(this, new(nameof(PlacesEntry)));
        PropertyChanged?.Invoke(this, new(nameof(PlacesNothing)));
    }

    /// <summary>Opis jednego obiektu razem z poprzednimi i cofniętymi wersjami.</summary>
    private sealed class Work
    {
        public required MapObjectDesign Design { get; set; }
        public Stack<MapObjectDesign> Past { get; private set; } = [];
        public Stack<MapObjectDesign> Future { get; private set; } = [];
        public string? LastEdit { get; set; }

        public void Change(MapObjectDesign design, string? edit)
        {
            if (edit is null || edit != LastEdit)
                Past.Push(Design);
            Future.Clear();
            (Design, LastEdit) = (design, edit);
        }

        public void Undo()
        {
            Future.Push(Design);
            (Design, LastEdit) = (Past.Pop(), null);
        }

        public void Redo()
        {
            Past.Push(Design);
            (Design, LastEdit) = (Future.Pop(), null);
        }

        /// <summary>Przenosi wszystkie wersje do nowego spisu plików.</summary>
        public void Convert(Func<MapObjectDesign, MapObjectDesign> convert) =>
            (Design, Past, Future) = (convert(Design), new(Past.Reverse().Select(convert)), new(Future.Reverse().Select(convert)));
    }
}

internal enum PartKind
{
    Block,
    Tiles,
    Texts,
}

/// <summary>Kafelek z klockiem obiektu.</summary>
internal sealed record PartRow(PartKind Kind, string Title, string Icon, string Value)
{
    public PartRow(MapObjectSlot slot, MapObjectDesign design) : this(PartKind.Block, slot.Title, slot.Type switch
    {
        "Model" => "IconModel",
        "AnimSet" => "IconAnimation",
        "Effect" => "IconEffect",
        "Sound" => "IconSound",
        _ => "IconTexture",
    }, design.Current.Find(slot.Field) switch
    {
        { Link: { File: { } file } } => file.ShortName,
        { Link: { } link } => $"brak pliku {link.Path}",
        { Object: not null } => "zapisany w szablonie",
        _ => "brak",
    }) => (Slot, About, IsMissing) = (slot, slot.About, design.Current.Find(slot.Field)?.Link is { IsMissing: true });

    public MapObjectSlot? Slot { get; }
    public string About { get; } = "";
    public bool IsMissing { get; }

    public bool IsSame(PartRow? other) => other is not null && (Kind, Slot) == (other.Kind, other.Slot);

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Title}: {Value}";
}

/// <summary>Pole planszy.</summary>
internal sealed record TileCell(MapTile Tile, MapTileUse Use, bool IsHole)
{
    public bool IsCenter => Tile == default;

    /// <summary>Wygląd pola w motywie.</summary>
    public string Look => Use == MapTileUse.Free && IsHole ? "Hole" : Use.ToString();

    /// <summary>Litera mówi to samo co kolor.</summary>
    public string Mark => Use switch { MapTileUse.Blocked => "Z", MapTileUse.Entry => "W", _ => IsCenter ? "+" : "" };

    public string Text => $"Pole {Tile.X}, {Tile.Y}: {Use switch { MapTileUse.Blocked => "zajęte", MapTileUse.Entry => "wejście", _ => "wolne" }}"
        + (IsHole ? ". Grunt rysuje tu model." : "") + (IsCenter ? ". Tu stoi obiekt." : "");
}

/// <summary>Działanie budynku z gry.</summary>
/// <param name="Value">Wartość pola Type, na przykład BUILDING_WINDMILL.</param>
/// <param name="Example">Nazwa budynku, który tak działa.</param>
internal sealed record BehaviourChoice(string Value, string Example)
{
    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Example.Length == 0 ? Value : $"{Example} ({Value})";

    /// <summary>
    /// Zbiera działania ze zwykłych budynków gry. W innych typach działanie wynika z typu, a pole Type tylko je opisuje, więc nie ma czego wybierać.
    /// </summary>
    public static BehaviourChoice[] Find(IResourceLibrary library, ResourceFile template) => template.ObjectType != "AdvMapBuildingShared" ? [] :
    [
        .. library.Files.Where(file => file.ObjectType == template.ObjectType).Select(file => Read(library, file)).OfType<BehaviourChoice>()
            .GroupBy(choice => choice.Value).Select(same => same.OrderBy(choice => choice.Example.Length == 0).First())
            .OrderBy(choice => choice.Example.Length == 0).ThenBy(choice => choice.Example, StringComparer.CurrentCultureIgnoreCase).ThenBy(choice => choice.Value, StringComparer.Ordinal),
    ];

    private static BehaviourChoice? Read(IResourceLibrary library, ResourceFile file)
    {
        try
        {
            var source = library.ReadObject(file);
            return source.Find(MapObjectDesign.BehaviourField)?.Text is { Length: > 0 } value ? new(value, MapObjectDesign.IsOwnFile(file) ? "" : MapObjectDesign.ReadText(library, source, 0)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
