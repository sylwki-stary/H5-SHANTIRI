using System.ComponentModel;

namespace Shantiri.Core;

/// <summary>Wspólny stan programu, który Host składa z modułów i przekazuje do GUI.</summary>
public sealed class CoreSession : INotifyPropertyChanged
{
    private readonly SettingsStore _store;
    private readonly IResourceReader? _reader;
    private AppSettings _settings;
    private MapObjectProjects _projects;
    private MoveLibrary _moves;
    private CancellationTokenSource _loading = new();
    private readonly Dictionary<string, ProjectFolder> _folders = [];
    private readonly Dictionary<string, ResourceVersion> _versions = new(StringComparer.OrdinalIgnoreCase);

    public CoreSession(IEnumerable<IShantiriModule> modules, SettingsStore store, IResourceReader? reader = null, IModelRenderer? renderer = null,
        IAnimator? animator = null, ISoundPlayer? sounds = null, IModelExchange? exchange = null, IModelDesigner? modelDesigner = null, IMoveStudio? moveStudio = null)
    {
        Modules = [.. modules];
        var duplicate = Modules.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new ArgumentException($"Moduł dodany dwa razy: {duplicate.Key}", nameof(modules));

        _store = store;
        _reader = reader;
        (Renderer, Animator, Sounds, Exchange, ModelDesigner, MoveStudio) = (renderer, animator, sounds, exchange, modelDesigner, moveStudio);
        Kits = new(store.KitsFolder);
        PartLibrary = new(store.LibraryFolder);
        _settings = store.Load(out var error);
        if (error is not null)
            ReportSettings($"Nie odczytano ustawień, użyto domyślnych. {error}");
        if (GraphicsOptions is { } graphics)
            graphics.Settings = _settings.Graphics;
        CacheBudget.Choose(_settings.Cache);
        _projects = store.LoadProjects(out var damage);
        if (damage is not null)
            Messages.Report("projects", new Message(MessageSeverity.Warning, $"Nie odczytano projektów. Plik został obok jako projects.damaged.json. {damage}", ViewIds.MapObject));
        _moves = store.LoadMoves(out var loss);
        if (loss is not null)
            Messages.Report("moves", new Message(MessageSeverity.Warning, $"Nie odczytano zmienionych ruchów. Plik został obok jako moves.damaged.json. {loss}", ViewIds.Moves));
        ApplyGameFolder();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<IShantiriModule> Modules { get; }

    public MessageLog Messages { get; } = new();

    /// <summary>Rysuje podgląd modeli. Null w testach, które go nie potrzebują.</summary>
    public IModelRenderer? Renderer { get; }

    /// <summary>Wybór karty graficznej. Null, gdy to, co rysuje podgląd, nie daje wyboru.</summary>
    public IGraphicsOptions? GraphicsOptions => Renderer as IGraphicsOptions;

    /// <summary>Porusza modelami w podglądzie. Null w testach, które go nie potrzebują.</summary>
    public IAnimator? Animator { get; }

    /// <summary>Odtwarza dźwięki. Null w testach, które go nie potrzebują.</summary>
    public ISoundPlayer? Sounds { get; }

    /// <summary>Wymienia modele z edytorami grafiki. Null w testach, które tego nie potrzebują.</summary>
    public IModelExchange? Exchange { get; }

    /// <summary>Tnie modele na części i składa z nich nowe. Null w testach, które tego nie potrzebują.</summary>
    public IModelDesigner? ModelDesigner { get; }

    /// <summary>Zmienia ruchy jednostek i zapisuje je w modach. Null w testach, które tego nie potrzebują.</summary>
    public IMoveStudio? MoveStudio { get; }

    /// <summary>Zestawy części na dysku.</summary>
    public ModelKitStore Kits { get; }

    /// <summary>Biblioteka części wspólna dla wszystkich zestawów. Zawartość czyta dopiero widok, który ją pokazuje.</summary>
    public PartLibrary PartLibrary { get; }

    /// <summary>Nazwa moda, do którego trafiają zmiany. Zostaje do zamknięcia programu, żeby kolejne obiekty trafiały do tego samego.</summary>
    public string ModName { get; set; } = "SHANTIRI";

    /// <summary>Wskazany folder gry, także nieprawidłowy, albo null, gdy użytkownik żadnego nie wskazał.</summary>
    public GameFolder? GameFolder { get; private set; }

    /// <summary>Spis plików gry albo null, gdy nie ma folderu lub trwa pierwszy odczyt.</summary>
    public IResourceLibrary? Library
    {
        get;
        private set
        {
            field = value;
            UpdatePreview();
        }
    }

    /// <summary>
    /// Spis do oglądania plików: <see cref="Library"/> z wersjami, które użytkownik wybrał ręcznie. Projektant i zapis moda go nie używają,
    /// bo muszą zaczynać od tego, co wczyta gra.
    /// </summary>
    public IResourceLibrary? PreviewLibrary { get; private set; }

    /// <summary>Ile plików widać w innej wersji, niż wczyta gra.</summary>
    public int ChosenVersions { get; private set; }

    public bool IsLibraryLoading { get; private set; }

    /// <summary>Spis jest już gotowy, a w tle trwa odczyt typów i powiązań plików XDB.</summary>
    public bool AreLinksLoading { get; private set; }

    /// <summary>Trwający albo zakończony odczyt spisu i powiązań. Nie zgłasza wyjątków: problemy trafiają do <see cref="Messages"/>.</summary>
    public Task LibraryLoading { get; private set; } = Task.CompletedTask;

    /// <summary>Szkielet, siatka i widok bez tekstur, wspólne dla wszystkich podglądów 3D.</summary>
    public PreviewOptions Preview { get; } = new();

    /// <summary>Podgląd ma ostrzejsze tekstury niż gra ze zwykłymi ustawieniami.</summary>
    public bool SharpTextures
    {
        get => _settings.SharpTextures;
        set
        {
            if (value == _settings.SharpTextures)
                return;
            SaveSettings(_settings with { SharpTextures = value });
            PropertyChanged?.Invoke(this, new(nameof(SharpTextures)));
        }
    }

    /// <summary>Karta graficzna i jakość podglądu.</summary>
    public GraphicsSettings Graphics
    {
        get => _settings.Graphics;
        set
        {
            if (value == _settings.Graphics)
                return;
            SaveSettings(_settings with { Graphics = value });
            if (GraphicsOptions is { } graphics)
                graphics.Settings = value;
            PropertyChanged?.Invoke(this, new(nameof(Graphics)));
        }
    }

    /// <summary>Ile gotowych obrazów i części zostaje w pamięci.</summary>
    public CacheSize Cache
    {
        get => _settings.Cache;
        set
        {
            if (value == _settings.Cache)
                return;
            SaveSettings(_settings with { Cache = value });
            CacheBudget.Choose(value);
            PropertyChanged?.Invoke(this, new(nameof(Cache)));
        }
    }

    /// <summary>Głośność wszystkich dźwięków, od 0 do 1.</summary>
    public float SoundVolume
    {
        get => _settings.SoundVolume;
        set
        {
            if (value == _settings.SoundVolume)
                return;
            SaveSettings(_settings with { SoundVolume = Math.Clamp(value, 0, 1) });
            PropertyChanged?.Invoke(this, new(nameof(SoundVolume)));
        }
    }

    /// <summary>Czy sceny i mapy grają razem ze swoją muzyką.</summary>
    public bool SceneMusic
    {
        get => _settings.SceneMusic;
        set
        {
            if (value == _settings.SceneMusic)
                return;
            SaveSettings(_settings with { SceneMusic = value });
            PropertyChanged?.Invoke(this, new(nameof(SceneMusic)));
        }
    }

    /// <summary>Czy animacje i sceny grają razem ze swoimi dźwiękami.</summary>
    public bool AnimationSounds
    {
        get => _settings.AnimationSounds;
        set
        {
            if (value == _settings.AnimationSounds)
                return;
            SaveSettings(_settings with { AnimationSounds = value });
            PropertyChanged?.Invoke(this, new(nameof(AnimationSounds)));
        }
    }

    /// <summary>Otwarte obiekty, ulubione i układ okna. Zapisuje się przy każdej zmianie.</summary>
    public Workspace Workspace
    {
        get => _settings.Workspace;
        set
        {
            if (value != _settings.Workspace)
                SaveSettings(_settings with { Workspace = value });
        }
    }

    /// <summary>Projekty obiektów mapy. Zapisują się przy każdej zmianie.</summary>
    public MapObjectProjects Projects
    {
        get => _projects;
        set
        {
            if (value == _projects)
                return;
            _projects = value;
            if (_store.Save(value) is { } error)
                Messages.Report("projects", new Message(MessageSeverity.Warning, $"Nie zapisano projektów. {error}", ViewIds.MapObject));
            else
                Messages.Report("projects");
        }
    }

    /// <summary>Zmienione ruchy jednostek, także te, których nie ma jeszcze w modzie. Zapisują się przy każdej zmianie.</summary>
    public MoveLibrary Moves
    {
        get => _moves;
        set
        {
            if (value == _moves)
                return;
            _moves = value;
            if (_store.Save(value) is { } error)
                Messages.Report("moves", new Message(MessageSeverity.Warning, $"Nie zapisano zmienionych ruchów. {error}", ViewIds.Moves));
            else
                Messages.Report("moves");
        }
    }

    /// <summary>Folder projektu na dysku. Nazywa się jak projekt, więc po zmianie nazwy projektu zmienia ją także on, o ile nikt go nie używa.</summary>
    public ProjectFolder? GetProjectFolder(string id)
    {
        if (_projects.Find(id) is not { } project)
            return null;
        var name = _projects.FindFolder(project);
        if (!_folders.TryGetValue(id, out var folder))
            _folders[id] = folder = new(Path.Combine(_store.ProjectsFolder, project.Folder ?? name));
        if (name != project.Folder && (project.Folder is null || folder.TryMove(Path.Combine(_store.ProjectsFolder, name))))
            Projects = _projects.Update(id, item => item with { Folder = name });
        return folder;
    }

    public void SetGameFolder(string? path)
    {
        SaveSettings(_settings with { GameFolder = path });
        ApplyGameFolder();
    }

    /// <summary>Od teraz podgląd pokazuje tę wersję pliku. Wybór wygrywającej wersji przywraca to, co wczyta gra.</summary>
    public void ChooseVersion(ResourceFile file, ResourceVersion version)
    {
        if (version == file.Winner)
            _versions.Remove(file.Path);
        else
            _versions[file.Path] = version;
        UpdatePreview();
        PropertyChanged?.Invoke(this, new(nameof(PreviewLibrary)));
    }

    /// <summary>Wszystkie pliki znów widać tak, jak wczyta je gra.</summary>
    public void ClearChosenVersions()
    {
        _versions.Clear();
        UpdatePreview();
        PropertyChanged?.Invoke(this, new(nameof(PreviewLibrary)));
    }

    private void UpdatePreview()
    {
        PreviewLibrary = _versions.Count == 0 ? Library : Library?.WithVersions(_versions);
        ChosenVersions = _versions.Keys.Count(path => PreviewLibrary?.GetFile(path)?.Chosen is not null);
        // Wybór zmienia też wygląd modeli, które używają pliku, więc musi być widoczny w całym programie.
        Messages.Report("versions", ChosenVersions == 0 ? [] :
            [new(MessageSeverity.Info, $"Podgląd używa ręcznie wybranych wersji plików: {ChosenVersions:N0}. Gra wczyta inne.", ViewIds.Assets)]);
    }

    private void SaveSettings(AppSettings settings)
    {
        _settings = settings;
        if (_store.Save(_settings) is { } error)
            ReportSettings($"Nie zapisano ustawień. {error}");
        else
            Messages.Report("settings");
    }

    /// <summary>Sprawdza folder jeszcze raz, na przykład po dodaniu moda do gry.</summary>
    public void RefreshGameFolder() => ApplyGameFolder();

    private void ApplyGameFolder()
    {
        var previous = GameFolder?.Path;
        GameFolder = _settings.GameFolder is { } path ? GameFolder.Check(path) : null;
        if (GameFolder is { IsReady: true })
            Messages.Report("game");
        else
            Messages.Report("game", new Message(MessageSeverity.Error, GameFolder?.Problem ?? "Nie wskazano folderu gry.", ViewIds.Settings));

        // Przy odświeżaniu tego samego folderu stary spis zostaje, aż powstanie nowy.
        if (GameFolder is not { IsReady: true } || GameFolder.Path != previous)
        {
            // Wybrane wersje pochodzą z archiwów, których inna gra nie ma.
            if (GameFolder?.Path != previous)
                _versions.Clear();
            Library = null;
        }
        _loading.Cancel();
        _loading = new();
        LibraryLoading = LoadLibraryAsync(GameFolder, _loading.Token);
        PropertyChanged?.Invoke(this, new(null)); // null: zmieniło się kilka właściwości
    }

    private async Task LoadLibraryAsync(GameFolder? game, CancellationToken cancellation)
    {
        AreLinksLoading = false;
        if (_reader is null || game is not { IsReady: true })
        {
            IsLibraryLoading = false;
            Messages.Report("library");
            return;
        }

        IsLibraryLoading = true;
        IResourceLibrary? library = null;
        var problems = new List<string>();
        try
        {
            library = await Task.Run(() => _reader.Load(game, cancellation), cancellation);
            problems.AddRange(library.Problems);
        }
        catch (Exception e)
        {
            problems.Add($"Nie odczytano plików gry. {e.Message}");
        }

        // Nowszy odczyt zastąpił ten.
        if (cancellation.IsCancellationRequested)
            return;
        IsLibraryLoading = false;
        AreLinksLoading = library is not null;
        ShowLibrary(library, problems);
        if (library is null)
            return;

        // Przeglądać można od razu. Odczyt wszystkich plików XDB trwa dłużej.
        try
        {
            library = await Task.Run(() => library.WithLinks(cancellation), cancellation);
        }
        catch (Exception e)
        {
            problems.Add($"Nie odczytano powiązań między plikami. {e.Message}");
        }
        if (cancellation.IsCancellationRequested)
            return;
        AreLinksLoading = false;
        ShowLibrary(library, problems);
    }

    private void ShowLibrary(IResourceLibrary? library, IEnumerable<string> problems)
    {
        Library = library;
        Messages.Report("library", [.. problems.Select(text => new Message(MessageSeverity.Warning, text, ViewIds.Settings))]);
        PropertyChanged?.Invoke(this, new(null));
    }

    private void ReportSettings(string text) =>
        Messages.Report("settings", new Message(MessageSeverity.Warning, text, ViewIds.Settings));
}
