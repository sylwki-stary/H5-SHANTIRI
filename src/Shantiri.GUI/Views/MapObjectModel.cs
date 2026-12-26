using System.ComponentModel;
using System.IO;
using System.Numerics;
using System.Text;
using System.Windows.Threading;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Stan widoku Projektant obiektów: projekty, składany obiekt mapy, jego podgląd i zapis do moda. Pliki gry pozostają bez zmian.</summary>
internal sealed partial class MapObjectModel : INotifyPropertyChanged
{
    private const int FilesShown = 3;

    private readonly CoreSession _session;

    // Przejście do innej zakładki nie gubi kroków do cofnięcia. Zostają do zamknięcia programu, a same zmiany zapisuje projekt.
    private readonly Dictionary<string, Work> _works = [];
    private readonly DispatcherTimer _saving = new() { Interval = TimeSpan.FromSeconds(1) };

    // Spis gry i ten sam spis z plikami projektu na wierzchu. Obiekt czyta się z drugiego, a zapisuje według pierwszego.
    private IResourceLibrary? _library, _view;
    private IReadOnlyDictionary<string, byte[]>? _viewFiles;
    private Work? _work;
    private PartRow? _part;
    private MapObjectLook? _look;
    private IReadOnlyList<MapObjectMotion> _motions = [];
    private string? _id, _typedName;
    private (IResourceLibrary Library, string Type, IReadOnlyList<MapObjectExample> Objects)? _examples;
    private int _opening, _reading, _writing, _branching, _scanning;
    private bool _isSaving, _isBlocked, _isFilling;
    private (string Place, ResourceFile? File)? _picked;
    private readonly FolderQueue _folders;
    private PosedModel? _ground;

    public MapObjectModel(CoreSession session)
    {
        _session = session;
        Player = new(session);
        Sound = new(session);
        Start = new(session);
        Library = new(session);
        Start.Created += Create;
        _folders = new(session);
        Branch.Moved += () =>
        {
            _picked = null;
            if (_work is not null)
                _work.LastEdit = null; // Powrót do tego samego miejsca to już osobna zmiana.
            BranchNote = "";
            ShowAssets();
            ShowBranchState();
        };
        _saving.Tick += (_, _) => SaveProject();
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
                Open();
        };
        Open();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Zmieniła się lista zakładek albo nazwa którejś z nich.</summary>
    public event Action? ProjectsChanged;

    /// <summary>Zaraz zmieni się projekt na wierzchu.</summary>
    public event Action? Leaving;

    /// <summary>Zmienił się projekt na wierzchu.</summary>
    public event Action? Moved;

    public MapObjectStart Start { get; }

    /// <summary>Zamiast projektu widać ekran startowy.</summary>
    public bool IsStart => _id is null;
    public bool IsProject => _id is not null;

    private MapObjectProject? Project => _session.Projects.Find(_id);

    public AssetList Assets { get; } = new();

    /// <summary>Wszystko, do czego prowadzi wybrany klocek.</summary>
    public BranchTree Branch { get; } = new();
    public AnimationPlayer Player { get; }
    public SoundPreview Sound { get; }
    public SceneLighting Lighting { get; } = new();
    public IModelRenderer? Renderer => _session.Renderer;

    /// <summary>Ustawienie z widoku Obiekt.</summary>
    public PreviewOptions Preview => _session.Preview;
    public bool SharpTextures => _session.SharpTextures;

    public bool IsReady { get; private set; }
    public bool IsEmpty => !IsReady;
    public string EmptyText { get; private set; } = "";

    public string Title => _work is null ? "" : Design!.Name.Trim() is { Length: > 0 } name ? name : $"Nowy obiekt: {TypeTitle}";
    public string Origin => _work is null ? "" : $"{TypeTitle}. " + (Design!.IsOwn ? "Obiekt jest już w modzie, a zapis go zmieni." : Design.IsBlank ? "Od czystego pliku."
        : $"Z obiektu {Design.File.ShortName}, który się nie zmieni.");
    public string TypeTitle => Design?.Type.Title ?? "";
    public string About => Design?.Type.About ?? "";

    // Projekt

    /// <summary>Nazwa zakładki. Od niej powstaje nazwa pliku. Zajęta albo pusta zostaje w polu, ale projekt trzyma poprzednią.</summary>
    public string ProjectName
    {
        get => _typedName ?? Project?.Name ?? "";
        set
        {
            _typedName = value;
            if (Project is { } project && ProjectNameHint.Length == 0 && value.Trim() != project.Name)
                Rename(project, value.Trim());
            PropertyChanged?.Invoke(this, new(nameof(ProjectNameHint)));
        }
    }

    public string ProjectNameHint => IsStart ? "" : ProjectName.Trim().Length == 0 ? "Wpisz nazwę projektu."
        : !_session.Projects.IsNameFree(ProjectName, _id) ? "Masz już projekt o tej nazwie." : "";

    /// <summary>Pliki odłożone do projektu.</summary>
    public IReadOnlyList<ShelfRow> Shelf { get; private set; } = [];
    public bool IsShelfEmpty => Shelf.Count == 0;

    public ShelfRow? SelectedShelf
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(CanInsertShelf)));
            PropertyChanged?.Invoke(this, new(nameof(HasSelectedShelf)));
        }
    }

    public bool HasSelectedShelf => SelectedShelf is not null;
    public bool CanInsertShelf => IsReady && SelectedShelf is { File: not null } row && (row.Slot is not null || row.File.ObjectType is { } type && type == PlaceType);

    /// <summary>Pola typu, które nie wskazują klocków.</summary>
    public IReadOnlyList<PropertyEditor> Properties { get; private set; } = [];

    // Podgląd

    public ModelContent? Model => _look?.Model;
    public bool HasModel => Model is not null;

    /// <summary>Kamera zostaje na miejscu, dopóki obiekt ma ten sam model.</summary>
    public string? Subject => _work is null ? null : $"{_id}#{Design!.Current.Find(MapObjectSlot.Model.Field)?.Link?.Path}";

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
        get => !_isFilling && _part is { } part && Parts.Contains(part) ? part : null;
        set
        {
            if (value is null || value == _part)
                return; // Lista traci zaznaczenie na chwilę, gdy dostaje nowe pozycje.
            var isSame = value.IsSame(_part);
            _part = value;
            if (isSame)
                return;
            Branch.SelectRoot();
            Branch.Clear();
            (_picked, BranchNote) = (null, "");
            if (_work is not null)
                _work.LastEdit = null; // Zmiana po powrocie do klocka cofa się osobno.
            ShowAssets();
            PropertyChanged?.Invoke(this, new(null));
            ReadBranch();
        }
    }

    // Zaznaczone miejsce gałęzi. Zanim gałąź się wczyta, jest nim sam klocek.

    private string? PlaceType => SelectedPart?.Slot is not { } slot ? null : Branch.Root is null ? slot.Type : Branch.Target?.Link.Type;
    private ResourceFile? PlaceFile => _picked is { } picked && picked.Place == (Branch.Target?.Id ?? SelectedPart?.Slot?.Field) ? picked.File
        : Branch.Root is null ? SelectedPart?.Slot is { } slot ? Design?.Current.Find(slot.Field)?.Link?.File : null : Branch.Target?.Link.File;

    public string PlaceText => PlaceType is null ? "" : Branch.Target is not { Parent: not null } node ? $"Wybierz: {SelectedPart!.Title}"
        : $"Wybierz: {node.Link.Title}, w {(node.Parent.Link.File is { } file ? file.ShortName : node.Parent.Link.Title)}";
    public bool CanPick => PlaceType is not null;

    /// <summary>Co się stało z plikiem z dysku.</summary>
    public string BranchNote { get; private set; } = "";
    public bool CanCopy => IsReady && Branch.Selected is { Link: { IsInline: false, Path.Length: > 0, File: not null } };
    public bool CanRestore => IsReady && Branch.Selected is { } node && _library?.GetFile(node.Link.Path) is { } file
        && (Design!.Files.ContainsKey(file.Path) || _library.FindOriginal(file) is not null);
    public ResourceFile? SelectedFile => Branch.Selected?.Link.File;

    /// <summary>Plik jest w grze, więc da się go pokazać w zasobach.</summary>
    public bool CanShow => SelectedFile is { } file && _library?.GetFile(file.Path) is not null;

    /// <summary>Ruchy, które leżą głębiej niż w zestawie animacji. Widać je przy klocku Animacje.</summary>
    public IReadOnlyList<MotionRow> Motions => SelectedPart?.Slot == MapObjectSlot.Animations ? [.. _motions.Where(motion => motion.IsDeep).Select(motion => new MotionRow(motion))] : [];
    public bool HasMotions => Motions.Count > 0;

    /// <summary>Przechodzi do miejsca, w którym jest ten ruch, żeby można było go podmienić.</summary>
    public void ShowMotion(MotionRow row)
    {
        SelectedPart = Parts.First(part => part.Slot == row.Motion.Node.Slot);
        Branch.Select(row.Motion.Node, DescribeFiles());
    }

    public bool PicksAsset => IsReady && SelectedPart is { Slot: not null };
    public bool PicksTiles => IsReady && SelectedPart is { Kind: PartKind.Tiles };
    public bool PicksProperties => IsReady && SelectedPart is { Kind: PartKind.Properties };
    public bool PicksTexts => IsReady && SelectedPart is { Kind: PartKind.Texts };
    public bool CanRemoveBlock => SelectedPart is { Slot: { } slot } && (Branch.Target is { Parent: not null } node ? node.Link.IsInline || node.Link.Path.Length > 0
        : Branch.Selected is not { Parent: not null } && Design?.Current.Find(slot.Field) is { Link: not null } or { Object: not null });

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
        : AsksTarget && _work!.KeepsPaths is null ? "Wybierz, kogo mają dotyczyć zmienione pliki gry."
        : _isBlocked ? "Najpierw popraw to, co jest zaznaczone na czerwono."
        : Design!.IsOwn && !Design.IsChanged ? "Obiekt nie ma jeszcze zmian do zapisania."
        : "";

    /// <summary>Zmienione pliki gry, których mogą używać też inne obiekty.</summary>
    private IReadOnlyList<string> SharedFiles => IsReady && _library is { } library ? Design!.FindSharedFiles(library) : [];

    /// <summary>Przed zapisem trzeba wybrać, czy zmienione pliki gry dostanie tylko ten obiekt.</summary>
    public bool AsksTarget => SharedFiles.Count > 0;

    public string TargetText
    {
        get
        {
            string[] names = [.. SharedFiles.Select(path => path[(path.LastIndexOf('/') + 1)..])];
            return names.Length == 0 ? "" : $"Zmienione pliki gry: {string.Join(", ", names.Take(FilesShown))}{(names.Length > FilesShown ? $" i jeszcze {names.Length - FilesShown:N0}" : "")}. Kogo ma dotyczyć zmiana?";
        }
    }

    public bool ChangesOnlyThis { get => _work?.KeepsPaths == false; set => SetTarget(value, keepsPaths: false); }
    public bool ChangesEverywhere { get => _work?.KeepsPaths == true; set => SetTarget(value, keepsPaths: true); }

    private void SetTarget(bool isChosen, bool keepsPaths)
    {
        if (!isChosen || _work is not { } work || work.KeepsPaths == keepsPaths)
            return;
        work.KeepsPaths = keepsPaths;
        foreach (var name in (string[])[nameof(ChangesOnlyThis), nameof(ChangesEverywhere), nameof(CanSave), nameof(SaveHint)])
            PropertyChanged?.Invoke(this, new(name));
        ShowSource();
    }

    /// <summary>Wynik ostatniego zapisu.</summary>
    public string SaveResult { get; private set; } = "";
    public bool SaveFailed { get; private set; }

    private MapObjectDesign? Design => _work?.Design;

    /// <summary>Zaczyna projekt od obiektu z gry. Własny obiekt, który ma już projekt, otwiera się w nim.</summary>
    public void Show(string path)
    {
        if (_session.Library is { } library && library.GetFile(path) is { ObjectType: { } type } file && MapObjectType.Find(type) is not null)
            Create(TemplateList.ReadName(library, file), type, file.Path);
    }

    /// <summary>Przechodzi do projektu, a przy null do ekranu startowego.</summary>
    public void Go(string? id)
    {
        if (id != _id)
            Change(_session.Projects.Show(id));
    }

    public void Close(string id) => Change(_session.Projects.Close(id));

    /// <summary>Usuwa projekt razem z niezapisanymi zmianami. Obiekt w modzie zostaje.</summary>
    public void Remove(string id)
    {
        var folder = _session.GetProjectFolder(id)!;
        Change(_session.Projects.Remove(id));
        _works.Remove(id);
        _ = _folders.Run(() =>
        {
            folder.Delete();
            return folder;
        });
    }

    public void Create(string name, string type, string? source) =>
        Change(_session.Projects.FindOwn(source) is { } known ? _session.Projects.Show(known.Id) : _session.Projects.Add(name, type, source));

    /// <summary>Zaczyna projekt od czystego pliku z tym zasobem.</summary>
    public void Create(string name, MapObjectType type, ResourceFile asset) => Change(_session.Projects.AddWith(name, type, asset));

    private void Change(MapObjectProjects projects)
    {
        // Zmiany z zegara trafiłyby już do nowego stanu, więc zapis idzie pierwszy i zmienia tylko opis obiektu.
        SaveProject();
        foreach (var project in _session.Projects.Items)
            projects = projects.Update(project.Id, item => item with { Design = project.Design });
        var moves = projects.CurrentId != _id;
        if (moves)
            Leaving?.Invoke();
        _session.Projects = projects;
        if (_id != projects.CurrentId)
            Open();
        else
            Start.Show();
        ProjectsChanged?.Invoke();
        if (moves)
            Moved?.Invoke();
    }

    private void Rename(MapObjectProject project, string name)
    {
        // Nazwa w grze idzie za nazwą projektu, dopóki są takie same. Zapisany obiekt ma już swoją, którą zmienia się osobno.
        _work?.Convert(design => design with { FileName = name, Name = !design.IsOwn && design.Name == project.Name ? name : design.Name });
        _session.Projects = _session.Projects.Update(project.Id, item => item with { Name = name });
        ProjectsChanged?.Invoke();
        if (_work is null)
            return;
        ShowDesign();
        SaveLater();
    }

    private void SaveLater()
    {
        _saving.Stop();
        _saving.Start();
    }

    /// <summary>Zapisuje w projekcie zmiany, których nie ma jeszcze w modzie.</summary>
    public void SaveProject()
    {
        if (!_saving.IsEnabled)
            return;
        _saving.Stop();
        if (_id is not { } id || Design is not { } design)
            return;
        _session.Projects = _session.Projects.Update(id, project => project with { Design = design.IsChanged ? design.ToSaved() : null });
        ProjectsChanged?.Invoke();
        WriteFolder();
    }

    /// <summary>Zapisuje wszystko i czeka, aż pliki będą na dysku. Woła to zamykane okno.</summary>
    public void Finish()
    {
        SaveProject();
        _folders.Wait();
    }

    // Folder projektu

    public string? FolderPath => _id is { } id ? _session.GetProjectFolder(id)?.Path : null;

    /// <summary>Układa w folderze projektu zmienione pliki i kopie wszystkiego, co podpięto. Bloki z szablonu kopiuje dopiero, gdy ktoś o to poprosi.</summary>
    /// <param name="copied">Pliki, o których kopie poprosił użytkownik.</param>
    private async void WriteFolder(IReadOnlyList<string>? copied = null)
    {
        if (!IsReady || _id is not { } id || Design is not { } design || _library is not { } library || _view is not { } view || _session.GetProjectFolder(id) is not { } folder)
            return;
        if (_scanning > 0)
        {
            SaveLater(); // Najpierw trzeba przyjąć zmiany z innych programów.
            return;
        }
        var slots = MapObjectSlot.For(design.Type);
        MapObjectSlot[] attached = [.. slots.Where(slot => design.ChangedFields.Any(field => field.Name == slot.Field))];
        await _folders.Run(() =>
        {
            folder.Write(library, design.Files, [.. BranchNode.FindFiles(view, design, attached), .. copied ?? []], BranchNode.FindFiles(view, design, slots));
            return folder;
        });
        if (id == _id)
            Branch.Update(DescribeFiles());
    }

    /// <summary>Przyjmuje pliki, które w folderze projektu zmienił inny program. Widok woła to, gdy okno wraca na wierzch.</summary>
    public async void ReadFolder()
    {
        if (!IsReady || _isSaving || _id is not { } id || _library is not { } library || _session.GetProjectFolder(id) is not { } folder)
            return;
        _scanning++;
        var changes = await _folders.Run(() => folder.Scan(library));
        _scanning--;
        if (changes is not { Count: > 0 } || !_works.TryGetValue(id, out var work))
            return;
        if (id == _id && IsReady && library == _library)
            Change(work.Design.SetFiles(library, changes));
        else
            work.Change(work.Design.SetFiles(library, changes), null);
    }

    /// <summary>Kopiuje zaznaczony plik i wszystko, do czego prowadzi, żeby dało się je zmieniać w innych programach.</summary>
    public void CopyBranch()
    {
        if (CanCopy)
            WriteFolder([.. Branch.Selected!.All.Select(node => node.Link.Path).Where(path => path.Length > 0)]);
    }

    /// <summary>Zaznaczony plik znowu będzie taki jak w grze.</summary>
    public void RestoreFile()
    {
        if (CanRestore)
            Change(Design!.RestoreFile(_library!, Branch.Selected!.Link.Path));
    }

    private Func<BranchNode, string> DescribeFiles()
    {
        var copies = _id is { } id ? _session.GetProjectFolder(id)?.Copies : null;
        return node => node.Link is not { Path: { Length: > 0 } path } ? "" : node.Link.File is null ? "brak pliku"
            : Design?.Files.ContainsKey(path) == true ? _library?.GetFile(path) is null ? "nowy" : "zmieniony"
            : _library?.GetFile(path) is { } file && _library.FindOriginal(file) is not null ? "w modzie"
            : copies?.Contains(path) == true ? "kopia" : "";
    }

    private async void ReadBranch()
    {
        var reading = ++_branching;
        if (!IsReady || Design is not { } design || _view is not { } view || SelectedPart?.Slot is not { } slot)
        {
            Branch.Clear();
            return;
        }
        var root = await Task.Run(() => BranchNode.Read(view, design, slot));
        if (reading != _branching)
            return; // W tym czasie obiekt znowu się zmienił.
        _picked = null;
        Branch.Show(root, DescribeFiles());
        ShowAssets();
        ShowBranchState();
    }

    private void ShowBranchState()
    {
        foreach (var name in (string[])[nameof(PlaceText), nameof(CanPick), nameof(BranchNote), nameof(CanCopy), nameof(CanRestore), nameof(CanShow), nameof(CanRemoveBlock), nameof(CanInsertShelf), nameof(PicksModel), nameof(FromLibrary), nameof(ShowsLibrary), nameof(ShowsGame)])
            PropertyChanged?.Invoke(this, new(name));
    }

    /// <summary>Podpina plik z dysku w zaznaczonym miejscu.</summary>
    public async void ImportFile(string path) => await Import(path);

    /// <param name="scale">Wielkość modelu z pliku .glb.</param>
    private async Task Import(string path, float scale = 1)
    {
        if (!IsReady || PlaceType is not { } type || Branch.Target is not { } place || _view is not { } view || _library is not { } library || Design is not { } design)
            return;
        var file = PlaceFile;
        try
        {
            var import = await Task.Run(() => view.ImportFile(path, type, file, PictureReader.Read, scale));
            if (!IsReady || view != _view || design != Design)
                return; // W tym czasie użytkownik zmienił co innego.
            Change(design.Insert(view, library, place, import));
            BranchNote = string.Join(' ', import.Notes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            BranchNote = e.Message;
        }
        ShowBranchState();
    }

    /// <summary>Odczytuje półkę jeszcze raz, bo pliki dokłada się w zasobach.</summary>
    public void ShowShelf()
    {
        var type = MapObjectType.Find(Project?.Type);
        Shelf =
        [
            .. (Project?.Assets ?? []).Select(path => (Path: path, File: (_view ?? _library)?.GetFile(path)))
                .Select(item => new ShelfRow(item.Path, item.File, type is null ? null : MapObjectSlot.Find(type, item.File))),
        ];
        SelectedShelf = Shelf.FirstOrDefault(row => row.Path == SelectedShelf?.Path);
        Assets.Collect(Project?.Assets ?? []);
        PropertyChanged?.Invoke(this, new(nameof(Shelf)));
        PropertyChanged?.Invoke(this, new(nameof(IsShelfEmpty)));
        PropertyChanged?.Invoke(this, new(nameof(SelectedShelf)));
    }

    /// <summary>Wstawia zaznaczony plik z półki w wybrane miejsce, a gdy tam nie pasuje, w pierwsze, do którego pasuje.</summary>
    public void InsertShelf()
    {
        if (!CanInsertShelf || SelectedShelf is not { File: { } file } row)
            return;
        if (file.ObjectType != PlaceType)
            if (SelectedPart?.Slot?.Type == row.Slot!.Type)
            {
                Branch.SelectRoot(); // Pasuje do samego klocka, a zaznaczone jest coś w jego środku.
                Branch.Show(Branch.Root, DescribeFiles());
            }
            else
                SelectedPart = Parts.First(part => part.Slot == row.Slot);
        SetBlock(file);
    }

    public void RemoveShelf()
    {
        if (_id is not { } id || SelectedShelf is not { } row)
            return;
        _session.Projects = _session.Projects.ToggleAsset(id, row.Path);
        ShowShelf();
    }

    private async void Open()
    {
        SaveProject();
        var opening = ++_opening;
        var id = _session.Projects.CurrentId;
        if (_library != _session.Library)
        {
            Lighting.Find(_session.Library);
            Start.Templates.Show(_session.Library);
        }
        if (id != _id)
            (SaveResult, _part) = ("", null); // Każdy projekt otwiera się na modelu.
        Branch.SelectRoot();
        Branch.Clear();
        (_library, _id, _typedName, _work, _look, IsReady, Properties) = (_session.Library, id, null, null, null, false, []);
        (_view, _viewFiles, _picked, BranchNote, _motions) = (null, null, null, "", []);
        Player.Show(_library, null, [], null);
        Start.Show();
        ShowShelf();
        var project = Project;
        var type = MapObjectType.Find(project?.Type);
        var file = project?.Source is { } source ? _library?.GetFile(source) : null;
        EmptyText = project is null ? ""
            : type is null ? $"Program nie zna typu {project.Type}."
            : _library is null ? _session.IsLibraryLoading ? "Wczytywanie spisu plików…" : "Najpierw wskaż folder gry."
            : project.Source is not null && file is null ? $"Gra nie ma już pliku {project.Source}, od którego zaczyna ten projekt."
            : _library is not { HasLinks: true } ? "Trwa odczyt powiązań między plikami. Obiekt otworzy się za chwilę."
            : "Wczytywanie…";
        ShowDesign();
        if (project is null || type is null || project.Source is not null && file is null || _library is not { HasLinks: true } library)
            return;

        MapObjectDesign? design = null;
        try
        {
            design = file is null ? BlankMapObject.Create(type) : await Task.Run(() => MapObjectDesign.Open(library, file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            EmptyText = $"Nie da się użyć tego obiektu. {e.Message}";
        }
        // Pliki z folderu projektu mógł w tym czasie zmienić inny program.
        var folder = _session.GetProjectFolder(project.Id);
        var changes = design is null || folder is null ? null : await _folders.Run(() => folder.Scan(library));
        if (_works.TryGetValue(project.Id, out var opened) && changes is { Count: > 0 })
            opened.Change(opened.Design.SetFiles(library, changes), null);
        if (opening != _opening)
            return; // W tym czasie otwarto co innego.
        if (design is not null)
        {
            design = design with { FileName = project.Name, Name = design.IsOwn ? design.Name : design.OldTexts.Name is { Length: > 0 } old ? old : project.Name };
            if (_works.TryGetValue(project.Id, out var work))
                work.Convert(old => old.Template == design.Template ? old : old.MoveTo(design, library));
            else
                _works[project.Id] = work = new() { Design = (project.Design is { } saved ? design.Restore(saved, library) : design) with { Files = folder?.Files ?? design.Files } };
            (_work, IsReady) = (work, true);
            Attach();
            Properties = [.. MapObjectProperty.For(type).Select(property => new PropertyEditor(property, field => ChangeProperty(field)))];
            ReadExamples(library, type);
        }
        ShowDesign();
        ReadBranch();
        ReadLook(keepsAnimation: false);
    }

    /// <summary>Nakłada pliki projektu na spis gry. Nowy spis powstaje tylko wtedy, gdy te pliki się zmieniły.</summary>
    private void Attach()
    {
        if (_work is not { } work || _library is not { } library)
            return;
        (work.Design, _view) = work.Design.Attach(library, ReferenceEquals(work.Design.Files, _viewFiles) ? _view : null);
        _viewFiles = work.Design.Files;
    }

    private void ChangeProperty(ResourceField field)
    {
        if (Design is { } design)
            Change(design.SetProperty(field), field.Name);
    }

    /// <summary>Podpowiedzi wartości biorą się z obiektów gry tego samego typu.</summary>
    private async void ReadExamples(IResourceLibrary library, MapObjectType type)
    {
        var opening = _opening;
        var properties = Properties;
        if (_examples is not { } known || known.Library != library || known.Type != type.Name)
            _examples = known = (library, type.Name, await Task.Run(() => MapObjectExample.Read(library, type.Name)));
        var found = await Task.Run(() => MapObjectProperty.For(type)
            .Where(property => property.Kind is MapObjectPropertyKind.Choice or MapObjectPropertyKind.Choices or MapObjectPropertyKind.Example)
            .ToDictionary(property => property.Name, property => property.FindExamples(known.Objects)));
        if (opening != _opening)
            return;
        foreach (var editor in properties)
            if (found.TryGetValue(editor.FieldName, out var examples))
                editor.ShowOptions(examples);
    }

    public async void Save()
    {
        if (!CanSave || _library is not { } library || Design is not { } design || _id is not { } id)
            return;
        var mod = _session.GameFolder!.FindModPath(ModName)!;
        SaveProject();
        // Od tej chwili obiekt jest nieczynny, żeby zmiana zrobiona w trakcie zapisu nie przepadła.
        (_isSaving, IsReady, EmptyText) = (true, false, "Zapisywanie moda…");
        ShowDesign();
        try
        {
            // Najpierw zmiany z innych programów, bo zapis ma mieć to, co leży teraz w folderze projektu.
            // Przycisk mógł być kliknięty zaraz po powrocie do okna, gdy ten odczyt już trwa.
            while (_scanning > 0)
                await Task.Delay(20);
            var folder = _session.GetProjectFolder(id)!;
            if (await _folders.Run(() => folder.Scan(library)) is { Count: > 0 } changes)
                _works[id].Change(_works[id].Design.SetFiles(library, changes), null);
            design = _works[id].Design with { KeepsPaths = _works[id].KeepsPaths == true };
            if (_works[id].KeepsPaths is null && design.FindSharedFiles(library).Count > 0)
                throw new InvalidDataException("Inny program zmienił właśnie plik gry w folderze projektu. Wybierz, kogo ma dotyczyć ta zmiana.");
            var result = await Task.Run(() => library.SaveMapObject(mod, design));
            await _folders.Run(() =>
            {
                folder.Settle(result);
                return folder;
            });
            _works.Remove(id); // Obiekt otworzy się już z moda.
            _session.Projects = _session.Projects.Update(id, project => project with { Source = result.Path, Design = null });
            ProjectsChanged?.Invoke();
            (_isSaving, SaveFailed) = (false, false);
            if (_id == id)
            {
                (_work, _look, EmptyText) = (null, null, "Wczytywanie zapisanego obiektu…");
                SaveResult = $"Zapisano w UserMODs/{Path.GetFileName(mod)}. Obiekt to {result.Path}, a w edytorze map szukaj go w folderze Shantiri."
                    + (result.NeededMods.Count == 0 ? "" : $" Używa plików z innych modów, więc zostaw je w grze: {string.Join(", ", result.NeededMods)}.");
            }
            ShowDesign();
            _session.RefreshGameFolder();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (_isSaving, SaveFailed, SaveResult) = (false, true, $"Nie zapisano moda. {e.Message}");
            IsReady = _work is not null;
            Attach();
            ShowDesign();
            ReadBranch();
        }
    }

    public void RemoveBlock() => SetBlock(null);

    private void SetBlock(ResourceFile? file)
    {
        if (Design is not { } design || SelectedPart?.Slot is not { } slot || PlaceType is null)
            return;
        var place = Branch.Target;
        _picked = (place?.Id ?? slot.Field, file); // Lista ma od razu zaznaczyć nowy plik, a gałąź wczytuje się chwilę później.
        BranchNote = "";
        try
        {
            Change(place is not { Parent: not null } ? design.SetBlock(slot, file) : design.SetLink(_view!, _library!, place, file), place?.Id ?? slot.Field);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (_picked, BranchNote) = (null, e.Message);
            ShowBranchState();
        }
    }

    /// <summary>Dopasowuje animacje i grunt do modelu.</summary>
    public void Fit()
    {
        if (Design is not { } design || _view is not { } view || _library is not { } library)
            return;
        var fitted = design.Fit(_look?.Use);
        Change(_look?.Spare is { } spare && _look.Mismatch.Length == 0 ? fitted.UseMotion(view, library, spare.Clip) : fitted);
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
        Attach();
        SaveLater();
        ShowDesign();
        ReadBranch();
        ReadLook();
    }

    /// <param name="edit">Kolejne zmiany tego samego miejsca cofa się razem.</param>
    private void Change(MapObjectDesign design, string? edit = null)
    {
        if (!IsReady || _work is not { } work || design == work.Design)
            return;
        var isSameLook = ReferenceEquals(design.Files, work.Design.Files) && MapObjectSlot.For(design.Type).All(slot => ReferenceEquals(design.Current.Find(slot.Field), work.Design.Current.Find(slot.Field)));
        // Po zmianie zestawu gra to, co będzie widać na mapie, a nie to, co było wybrane z poprzedniego.
        var isSameSet = ReferenceEquals(design.Current.Find(MapObjectSlot.Animations.Field), work.Design.Current.Find(MapObjectSlot.Animations.Field));
        work.Change(design, edit);
        Attach();
        SaveLater();
        SaveResult = "";
        ShowDesign();
        if (isSameLook)
            return;
        ReadBranch();
        ReadLook(keepsAnimation: isSameSet);
    }

    private void ShowDesign()
    {
        ShowParts();
        foreach (var editor in Properties)
            editor.Show(Design?.Current.Find(editor.FieldName));
        ShowAssets();
        ShowTiles();
        ShowSource();
        ShowProblems();
    }

    private void ShowParts()
    {
        IReadOnlyList<PartRow> parts = Design is not { } design ? [] :
        [
            .. MapObjectSlot.For(design.Type).Select(slot => new PartRow(slot, design, _motions)),
            new(PartKind.Tiles, "Pola na mapie", "IconTiles", $"zajęte: {design.Blocked.Except(design.Entries).Count()}, wejścia: {design.Entries.Count}"),
            new(PartKind.Properties, "Właściwości", "IconSettings", DescribeProperties(design)),
            new(PartKind.Texts, "Nazwa i opis", "IconText", design.Name.Trim() is { Length: > 0 } name ? name : "brak nazwy"),
        ];
        if (!parts.SequenceEqual(Parts))
        {
            // Lista gubi na stałe zaznaczenie, które dostała, zanim ma jego pozycję. Dlatego najpierw je oddaje, a dostaje na końcu.
            _isFilling = true;
            PropertyChanged?.Invoke(this, new(nameof(SelectedPart)));
            Parts = parts;
            PropertyChanged?.Invoke(this, new(nameof(Parts)));
            _isFilling = false;
        }
        SelectedPart = Parts.FirstOrDefault(part => part.IsSame(_part)) ?? Parts.FirstOrDefault(); // Zmienia się na przykład opis klocka.
    }

    /// <summary>Na kafelku widać tylko to pole, od którego zależy działanie.</summary>
    private static string DescribeProperties(MapObjectDesign design) => MapObjectProperty.For(design.Type).FirstOrDefault(property => property.IsRequired) is not { } main
        ? "zwykłe" : design.Current.Find(main.Name)?.Text is { Length: > 0 } text ? text : "do wybrania";

    private void ShowProblems()
    {
        Problems = IsReady ? Design!.FindProblems(_look) : [];
        _isBlocked = Problems.Any(problem => problem.IsBlocking);
        // Pusta nazwa to początek pracy, a nie błąd programu, więc na liście komunikatów są tylko ostrzeżenia.
        _session.Messages.Report("mapobject", [.. Problems.Where(problem => !problem.IsBlocking).Select(problem =>
            new Message(MessageSeverity.Warning, $"Projektant obiektów, {Title}: {problem.Text}", ViewIds.MapObject))]);
        PropertyChanged?.Invoke(this, new(null));
    }

    private void ShowAssets()
    {
        if (_view is not { } library || PlaceType is not { } type)
            return;
        // Plik mógł się zmienić razem z całym spisem, a lista ma już nowy.
        var file = PlaceFile is { } known ? library.GetFile(known.Path) : null;
        Assets.Show(library, type, file);
        ShowSound(library, type == "Sound" ? file : null);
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
            var shown = (design.Name.Trim().Length > 0 ? design : design with { Name = "Bez nazwy" }) with { KeepsPaths = ChangesEverywhere };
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
        if (!IsReady || _view is not { } library || Design is not { } design)
            return;
        var isOwned = ShowsOwned && CanBeOwned;
        var look = await Task.Run(() => design.ReadLook(library, isOwned));
        if (reading != _reading || !IsReady)
            return; // W tym czasie obiekt znowu się zmienił.
        var idle = MapObjectDesign.FindIdle(look.Animations, isFree: CanBeOwned && !isOwned)
            ?? look.Animations.FirstOrDefault(animation => look.Spare is { } spare && animation.Field.Link?.File == spare.Clip) ?? look.Animations.FirstOrDefault();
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
        _motions = look.Motions;
        ShowParts(); // Kafelek animacji mówi też o ruchu z innych klocków.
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

        /// <summary>Kogo dotyczą zmienione pliki gry. Null, dopóki użytkownik nie wybrał. Pytanie wraca przy każdym zapisie.</summary>
        public bool? KeepsPaths { get; set; }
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
    Properties,
    Texts,
}

/// <summary>Kafelek z klockiem obiektu.</summary>
internal sealed record PartRow(PartKind Kind, string Title, string Icon, string Value)
{
    public PartRow(MapObjectSlot slot, MapObjectDesign design, IReadOnlyList<MapObjectMotion> motions) : this(PartKind.Block, slot.Title, slot.Type switch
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
        { Object: not null } => "zapisany w pliku",
        _ => slot == MapObjectSlot.Animations && motions.FirstOrDefault(motion => motion.Plays && motion.Node.Slot != slot) is { } motion ? $"w efekcie: {motion.Name}" : "brak",
    }) => (Slot, About, IsMissing) = (slot, slot.About, design.Current.Find(slot.Field)?.Link is { IsMissing: true });

    public MapObjectSlot? Slot { get; }
    public string About { get; } = "";
    public bool IsMissing { get; }

    public bool IsSame(PartRow? other) => other is not null && (Kind, Slot) == (other.Kind, other.Slot);

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Title}: {Value}";
}

/// <summary>Ruch z głębi obiektu.</summary>
internal sealed record MotionRow(MapObjectMotion Motion)
{
    public string Name => Motion.Name;
    public string Info => $"{Motion.Place}. {(Motion.Plays ? "Gra na mapie." : $"Nie gra: {Motion.Obstacle}.")}";

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}. {Info}";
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
