using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows.Threading;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

internal enum KitPage
{
    /// <summary>Składanie wyglądu z gotowych części.</summary>
    Compose,

    /// <summary>Podział oryginalnego modelu.</summary>
    Cut,

    /// <summary>Plik dla Blendera.</summary>
    Export,

    /// <summary>Dodawanie gotowej części do zestawu.</summary>
    Import,
}

/// <summary>Projektant modeli: jeden otwarty zestaw części i wygląd, który się z nich składa.</summary>
internal sealed partial class ModelKitModel : INotifyPropertyChanged
{
    private const int RememberedViews = 6;
    private const float SmallestSize = 0.05f, LargestSize = 10;

    private readonly CoreSession _session;
    private readonly IReadOnlyList<Vector3> _colors;
    private readonly PartPictures _pictures;
    private readonly History<KitWork> _looks = new();
    private readonly History<(IReadOnlyList<KitSlot> Slots, byte[] Cut)> _cuts = new();
    private readonly Queue<KitView> _views = []; // Trójkąt wskazany w poprzednim widoku nadal da się rozpoznać.
    private List<ModelKit> _kits;
    private ModelKit? _kit;
    private IModelWorkshop? _workshop;
    private IResourceLibrary? _library;
    private IReadOnlyList<ModelAnimation> _animations = [];
    private KitView? _view;
    private string? _slot; // Null to dodatki.
    private string? _group; // Grupa dodatków, gdy wybrane są dodatki.
    private string? _tile; // Ostatnio wybrana część miejsca z dodatkami.
    private byte[]? _strokeStart;
    private KitWork? _placeStart; // Stan sprzed ustawiania części, którego nie ma jeszcze w historii ani na dysku.
    private KitPlace? _dragStart;
    private readonly DispatcherTimer _placing = new() { Interval = TimeSpan.FromSeconds(0.7) }; // Ruch suwaka to jedna zmiana.
    private readonly HashSet<string> _new = []; // Dodane części, których nikt jeszcze nie założył.
    private int _opening, _checking, _pictureVersion;
    private bool _hadMoves; // Podgląd pokazuje zmieniony ruch, więc po cofnięciu zmiany trzeba go przeczytać jeszcze raz.
    private bool _isShowing, _isOutdated, _isFilling, _isSaving, _isAdding;
    private IReadOnlyList<string> _mods = [];
    private string? _importPath;
    private DateTime _importTime;
    private SlotChoice? _importSlot;
    private PartCheck? _check;

    /// <param name="colors">Kolory miejsc z motywu.</param>
    /// <param name="background">Tło miniatur.</param>
    /// <param name="mark">Kolor zaznaczonych kawałków.</param>
    public ModelKitModel(CoreSession session, IReadOnlyList<Vector3> colors, Vector3 background, Vector3 mark)
    {
        (_session, _colors, _markColor) = (session, colors, mark);
        _pictures = new(session.Renderer) { Background = background };
        Player = new(session) { FindReader = animation => _workshop is { } workshop && _kit is { } kit ? () => workshop.ShowMove(kit, kit.Look, animation) : null };
        _placing.Tick += (_, _) => EndPlacing();
        PlaceRows = CreatePlaceRows();
        (FinishRows, _proportions) = (CreateFinishRows(), CreateProportions());
        (EffectRows, SpotRows, MoveEffectRows, TurnEffectRows) = CreateEffectRows();
        SpeedRow = CreateSpeedRow();
        VolumeRow = CreateVolumeRow();
        MapRow = CreateMapRow();
        BrushRows = CreateBrushRows();
        DecalRows = CreateDecalRows();
        PullRow = new("Dociśnij kształt", null, "%", 0, 100, 1, (0, 100), () => Placed.Pull * 100, value => Place(place => place with { Pull = (float)value / 100 }));
        Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or nameof(AnimationPlayer.Pose))
            {
                PropertyChanged?.Invoke(this, new(nameof(Pose)));
                PropertyChanged?.Invoke(this, new(nameof(OriginalPose)));
            }
            if (e.PropertyName is null or nameof(AnimationPlayer.Selected))
            {
                ShowMove();
                ShowComparison();
            }
            FollowPlayer();
        };
        Lighting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SceneLighting.Light))
                return;
            _pictures.Light = Lighting.Light;
            _pictures.Clear();
            ShowRows();
        };
        Preview.PropertyChanged += (_, _) => ShowBones();
        Start = new(session);
        Start.Created += Create;
        Borrow = new(session, _pictures);
        Library = new(session, _pictures, Lighting);
        Library.Shelf.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null)
                FindUpdates();
        };
        _kits = [.. session.Kits.Load(out var problems)];
        foreach (var kit in _kits)
            session.Kits.RemoveOldTextures(kit);
        session.Messages.Report("kits", [.. problems.Select(text => new Message(MessageSeverity.Warning, text, ViewIds.ModelKit))]);
        session.PropertyChanged += (_, _) =>
        {
            PropertyChanged?.Invoke(this, new(nameof(SharpTextures)));
            if (_library != _session.Library)
                ReadLibrary();
        };
        ReadLibrary();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ModelKitStart Start { get; }
    public ModelKitBorrow Borrow { get; }
    public AnimationPlayer Player { get; }
    public SceneLighting Lighting { get; } = new();
    public IModelRenderer? Renderer => _session.Renderer;
    public PreviewOptions Preview => _session.Preview;
    public bool SharpTextures => _session.SharpTextures;

    // Zestaw

    public IReadOnlyList<KitRow> Kits { get; private set; } = [];

    public KitRow? SelectedKit
    {
        get => _isFilling || IsStart ? null : Kits.FirstOrDefault(row => row.Folder == _kit?.Folder);
        set
        {
            if (value is not null && (value.Folder != _kit?.Folder || IsStart))
                _ = Open(_kits.First(kit => kit.Folder == value.Folder));
        }
    }

    public bool HasKits => _kits.Count > 0;

    /// <summary>Widać wybór jednostki dla nowego zestawu.</summary>
    public bool IsStart { get; private set; } = true;
    public bool IsKit => !IsStart && !IsBorrow && !IsLibrary;
    public bool CanCloseStart => IsStart && _kit is not null;

    /// <summary>Model jest wczytany.</summary>
    public bool IsReady => IsKit && _workshop is not null;
    public string Problem { get; private set; } = "";
    public string About => _kit is null ? "" : _kit.Copy is null ? $"Model: {_kit.Model}. Szkielet i animacje z gry, bez zmian."
        : $"Model: {_kit.Model}, wersja z moda. Zestaw ma u siebie jej kopię, więc następne zapisy w modzie go nie zmienią. Animacje z gry, bez zmian.";

    /// <summary>Skąd są części, od których zestaw zaczyna.</summary>
    private static string DescribeBase(ModelKit? kit) => kit?.Copy is null ? "z gry" : "z moda";

    public KitPage Page
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            _isIconing = false;
            EndStroke();
            if (value is KitPage.Cut && _slot is null)
                _slot = _kit?.Slots.FirstOrDefault()?.Id;
            Result = "";
            ShowRows();
            ShowView();
            Refresh();
        }
    }

    /// <summary>Zakładka z lewej: 0 to składanie, a 1 zestaw.</summary>
    public int Tab
    {
        get => IsCompose ? 0 : 1;
        set => Page = value == 0 ? KitPage.Compose : IsCompose ? KitPage.Cut : Page;
    }

    /// <summary>Krok na zakładce zestawu.</summary>
    public int Step
    {
        get => IsCompose ? -1 : (int)Page - 1;
        set
        {
            if (value >= 0 && !IsCompose)
                Page = (KitPage)(value + 1);
        }
    }

    public bool IsCompose => Page == KitPage.Compose;
    public bool IsCut => Page == KitPage.Cut;
    public bool IsExport => Page == KitPage.Export;
    public bool IsImport => Page == KitPage.Import;

    // Podgląd

    /// <summary>Kamera zostaje, dopóki to ten sam zestaw.</summary>
    public string? Subject => _kit?.Folder;
    public ModelContent? Model => ShownMap ?? _view?.Model;
    /// <summary>Rozsunięte części stoją, bo kości ruszałyby nimi tak, jakby leżały na swoim miejscu, i rozciągały je.</summary>
    // Ramka pokazuje pozę z ikony, dopóki ktoś nie włączy animacji, żeby wybrać inną chwilę.
    public ModelPose? Pose => Spread > 0 ? null : IsIconing && !Player.IsPlaying ? _iconPose : Player.Pose;
    public string Title => !IsReady ? "" : Page switch
    {
        KitPage.Compose => _kit!.Variants.FirstOrDefault(variant => variant.Look.IsSame(_kit.Look))?.Name is { } name ? $"{_kit.Name}: {name}"
            : _kit.Look is { IsOriginal: true, Moves.Count: 0 } ? $"{_kit.Name}, {(_kit.Copy is null ? "jak w grze" : "wersja z moda")}" : $"{_kit.Name}, nowy wygląd",
        KitPage.Import when _check is not null => $"{_kit!.Name} z nową częścią",
        _ => $"{_kit!.Name}, podział na części",
    };

    /// <summary>Od 0 do 1.</summary>
    public float Spread
    {
        get;
        set
        {
            field = value;
            ShowView();
            PropertyChanged?.Invoke(this, new(nameof(Spread)));
            PropertyChanged?.Invoke(this, new(nameof(IsIconing)));
            PropertyChanged?.Invoke(this, new(nameof(IconCamera)));
            PropertyChanged?.Invoke(this, new(nameof(Pose)));
            PropertyChanged?.Invoke(this, new(nameof(PlaceTarget)));
            PropertyChanged?.Invoke(this, new(nameof(MouseHint)));
        }
    }

    public bool IsPainting => IsReady && IsCut && Slot is { IsWhole: false } && !_kit!.IsCutLocked;
    /// <summary>Przeciąganie lewym przyciskiem maluje, zamiast obracać widok.</summary>
    public bool IsBrushing => !IsMapShown && (IsPainting || (IsMarking && Reach == PieceReach.Brush || IsDrawing) && !IsIconing);
    public string MouseHint => this switch
    {
        { IsIconing: true } => "Na ikonę trafi to, co jest w ramce. Lewy przycisk obraca, prawy przesuwa, kółko zbliża.",
        { IsMapShown: true } => "To jest model dla mapy przygody. Żeby dalej zmieniać części, wyłącz jego podgląd.",
        { IsMarking: true } => MarkHint,
        { PaintHint: { Length: > 0 } hint } => hint,
        { IsPickingEffect: true } => "Kliknij na tej części miejsce, w którym ma być efekt. Przeciąganie nadal obraca widok.",
        { IsPickingEffectBone: true } => "Kliknij kość albo miejsce na modelu, do którego przypiąć efekt. Przeciąganie nadal obraca widok.",
        { IsPickingBone: true } => "Kliknij kość albo miejsce na ciele, z którym ma się ruszać część. Przeciąganie nadal obraca widok.",
        { PlaceTarget.Tool: PlaceTool.Move } => "Strzałka przesuwa w jedną stronę, pole obok strzałek w płaszczyźnie, a kropka dowolnie.",
        { PlaceTarget: not null } => "Ciągnij kolorowe uchwyty. Poza nimi mysz działa jak zawsze: lewy przycisk obraca widok, prawy przesuwa, kółko zbliża.",
        { IsPainting: true } => "Lewy przycisk maluje, prawy obraca, środkowy przesuwa, kółko zbliża.",
        { BonePoints: not null } => "Kliknij kość, żeby coś do niej podpiąć. Romb to wolny zaczep, a zielone kości ruszają zaznaczoną częścią.",
        { Spread: > 0 } => "Kliknij część na modelu, żeby ją wybrać. Rozsunięte części stoją bez ruchu.",
        _ => "Kliknij część na modelu, żeby ją wybrać.",
    };

    // Miejsca i części

    public IReadOnlyList<SlotRow> Slots { get; private set; } = [];

    public SlotRow? SelectedSlot
    {
        get => _isFilling ? null : Slots.FirstOrDefault(row => row.Id == _slot && (_slot is not null || row.Group == _group));
        set
        {
            if (value is null || value == SelectedSlot)
                return;
            (_slot, _group, _tile) = (value.Id, value.Group, null);
            EndStroke();
            ShowRows();
            Refresh();
        }
    }

    private KitSlot? Slot => _kit?.Slots.FirstOrDefault(slot => slot.Id == _slot);
    private string SlotTitle => Slot?.Name ?? "Dodatki";

    public string TilesTitle => _slot is null ? $"Dodatki{(_group is null ? "" : $" {char.ToLower(KitGroup.Find(_group).Name[0], CultureInfo.CurrentCulture)}{KitGroup.Find(_group).Name[1..]}")}: kliknij, żeby założyć albo zdjąć" : $"{SlotTitle}: wybierz część";
    public IReadOnlyList<PartTile> Tiles { get; private set; } = [];

    public PartTile? SelectedTile
    {
        get => _isFilling ? null : Tiles.FirstOrDefault(tile => _slot is null ? tile.Id == _tile : tile.IsChosen);
        set
        {
            if (value is null || _kit is null)
                return;
            if (_slot is null)
                return; // Dodatki zakłada kliknięcie, bo może ich być kilka naraz.
            if (!value.IsChosen)
                SetLook(_kit.Look.Choose(_slot, value.Id));
        }
    }

    public string CombinationsText => _kit is null ? "" : _kit.Parts.Count == 0 ? $"Zestaw ma na razie tylko części {DescribeBase(_kit)}. Gotowe pliki dodasz przyciskiem „Dodaj części”, a nowe zaczniesz robić na zakładce Zestaw."
        : $"Możliwe kombinacje z tego zestawu: {_kit.Combinations:N0}";

    // Zaznaczona część

    private PartTile? Shown => Tiles.FirstOrDefault(tile => _slot is null ? tile.Id == _tile : tile.IsChosen);
    private KitPart? ShownPart => _kit?.FindPart(Shown?.Id);
    public bool HasOwnPart => ShownPart is not null;
    public string PartName => ShownPart?.Name ?? (_slot is null ? "Dodatki" : Shown?.Id == KitLook.None ? $"{SlotTitle}: puste" : SlotTitle);

    public string PartNewName
    {
        get => ShownPart?.Name ?? "";
        set
        {
            if (ShownPart is not { } part || value.Trim().Length == 0 || value.Trim() == part.Name)
                return;
            Change(_kit! with { Parts = [.. _kit.Parts.Select(known => known.Id == part.Id ? known with { Name = value.Trim() } : known)] });
            ShowRows();
            Refresh();
        }
    }

    public IReadOnlyList<PropertyText> PartFacts
    {
        get
        {
            if (Shown is not { Picture: { } picture } tile)
                return _slot is null ? [new("", _kit?.Parts.Any(part => part.IsAddition) == true ? "Dodatek leży na modelu i niczego nie zastępuje. Można założyć kilka naraz."
                    : "Dodatek, na przykład kapelusz albo naramiennik, leży na modelu i niczego nie zastępuje. Zestaw nie ma jeszcze żadnego.")] : [new("", "W tym miejscu model nie ma nic.")];
            return
            [
                new("Źródło", ShownPart is { Origin: { } own } && own.Model == _kit!.Model && own.Copy == _kit.Copy ? $"kawałek modelu tej jednostki {DescribeBase(_kit)}" : ShownPart is { Origin: { } origin } ? $"model {origin.Model} {(origin.Copy is null ? "z gry" : "z moda")}, przeliczony na szkielet tej jednostki" : ShownPart is { IsPainted: true } ? $"model tej jednostki {DescribeBase(_kit)}, w zmienionej kopii" : ShownPart is { Source: { } source } ? DescribeSource(source) : ShownPart is { } part ? $"plik {part.File} w folderze zestawu" : $"model tej jednostki {DescribeBase(_kit)}"),
                .. picture.IsReady && picture.Problem.Length == 0 ? (PropertyText[])[new("Trójkąty", $"{picture.Triangles:N0}"), new("Kości", CheckRow.JoinShort(picture.Bones))] : [],
                .. picture.Problem.Length > 0 ? (PropertyText[])[new("Problem", picture.Problem)] : [],
                .. ShownPart is null ? [] : (PropertyText[])[new("Zastępuje", ShownPart.IsAddition ? "nic, leży na modelu" : $"oryginalną część: {SlotTitle}")],
            ];
        }
    }

    // Położenie części

    /// <summary>Dopasować można własną część, którą widać na modelu.</summary>
    public bool CanPlace => IsReady && IsCompose && ShownPart is { } part && (!part.IsAddition || _kit!.Look.Additions.Contains(part.Id));
    public string PlaceHint => HasPartTabs && PartTab == 2 && !ShowsPlace ? "Załóż tę część, żeby dopasować jej położenie." : "";
    public string PlaceNote => ShowsPlace && IsOriginalShown ? CopyNote : "";

    /// <summary>
    /// Zakładka z ustawieniami części: 0 to kolory, 1 ruch, 2 położenie, 3 materiał, 4 kawałki, a 5 efekty. Część połączona z ciałem nie ma ruchu do wyboru.
    /// </summary>
    public int PartTab
    {
        get => field == 1 && !CanChooseMotion ? 0 : field;
        set
        {
            if (value < 0 || value == field)
                return;
            EndStroke();
            var wasMarking = IsMarking;
            field = value;
            if (value != 2)
                IsPlacing = false;
            if (IsMarking)
                Player.Pause(); // Po ruszającym się modelu trudno trafić.
            if (_marked.Count > 0 && wasMarking != IsMarking)
                ShowView();
            Refresh();
        }
    }

    public bool HasPartTabs => IsReady && IsCompose && (HasOwnPart || IsOriginalShown);
    public bool ShowsMotion => CanChooseMotion && PartTab == 1;
    public bool ShowsPlace => PartTab == 2 && (CanPlace || IsOriginalShown);

    /// <summary>Widać uchwyty i suwaki położenia.</summary>
    public bool IsPlacing
    {
        get => field && CanPlace;
        set
        {
            if (value == IsPlacing)
                return;
            EndPlacing();
            if (value && IsOriginalShown)
                Edit(part => part); // Uchwyty ustawiają kopię, a część z gry zostaje na liście.
            field = value;
            if (value)
            {
                PartTab = 2;
                Player.Pause(); // Ruszającą się część trudno złapać.
                Spread = 0;
            }
            Refresh();
        }
    }

    public PlaceTool Tool
    {
        get;
        set
        {
            field = value;
            Refresh();
        }
    }

    /// <summary>Uchwyty stoją pionowo i poziomo także wtedy, gdy kości w tej chwili animacji są obrócone. Bez tego idą za osiami części, tak jak suwaki.</summary>
    public bool HasStraightHandles
    {
        get;
        set
        {
            field = value;
            Refresh();
        }
    } = true;

    public bool HasFreeHandles => Tool is PlaceTool.Move or PlaceTool.Turn;
    public bool IsMoving { get => Tool == PlaceTool.Move; set => Choose(value, PlaceTool.Move); }
    public bool IsTurning { get => Tool == PlaceTool.Turn; set => Choose(value, PlaceTool.Turn); }
    public bool IsSizing { get => Tool == PlaceTool.Size; set => Choose(value, PlaceTool.Size); }

    private void Choose(bool isChosen, PlaceTool tool)
    {
        if (isChosen && tool != Tool)
            Tool = tool;
    }

    /// <summary>Wiersze każdego narzędzia. To zawsze te same obiekty, żeby odświeżenie nie zabierało miejsca klawiatury.</summary>
    private IReadOnlyDictionary<PlaceTool, PlaceRow[]> PlaceRows { get; }
    public IReadOnlyList<PlaceRow> ToolRows => PlaceRows[Tool];
    public PlaceRow PullRow { get; }

    /// <summary>Osobna siatka, na przykład broń, nie leży na ciele.</summary>
    public bool CanPull => CanPlace && !IsBending && !IsWholePart;
    private bool IsWholePart => ShownPart is { Slot: not null } && Slot is { IsWhole: true };

    /// <summary>Część na linii cięcia trzyma się reszty ciała, więc nie ma jej dokąd dosuwać.</summary>
    public bool CanSnug => CanPlace && ShownPart!.IsAddition;
    public bool CanResetPlace => CanPlace && !ShownPart!.Place.IsOriginal;
    public bool ShowsPlaceTools => !IsBending;
    public string EdgeHint => CanPlace && !ShownPart!.IsAddition && !IsWholePart ? "Brzeg przy linii cięcia zostaje na miejscu, żeby nie zrobiła się szpara." : "";

    public PlaceTarget? PlaceTarget
    {
        get
        {
            if ((!IsPlacing || IsBending) && !IsTuning || IsIconing || IsMapShown || Spread > 0 || _view is not { } view)
                return null;
            int[] parts = [.. view.Pieces.Index().Where(piece => piece.Item.Part == ShownPart!.Id).Select(piece => piece.Index)];
            if (IsTuning)
                return FindEffectTarget(parts);
            return parts.Length == 0 ? null : new(Tool, view.Pieces[parts[0]].Center, Tool == PlaceTool.Size ? ShownPart!.Place.Rotation : Matrix4x4.Identity, parts) 
            {
                IsStraight = HasStraightHandles && Tool != PlaceTool.Size,
                Stretch = view.Pieces[parts[0]].Stretch,
            };
        }
    }

    private Dictionary<PlaceTool, PlaceRow[]> CreatePlaceRows()
    {
        return new()
        {
            [PlaceTool.Move] =
            [
                CreateMove("W bok", "AxisX", () => Placed.X, (place, value) => place with { X = value }),
                CreateMove("W przód", "AxisY", () => -Placed.Y, (place, value) => place with { Y = -value }), // Przód modelu patrzy w grze w stronę ujemnych Y.
                CreateMove("W górę", "AxisZ", () => Placed.Z, (place, value) => place with { Z = value }),
            ],
            [PlaceTool.Turn] =
            [
                CreateTurn("Pochylenie do przodu", "AxisX", () => Placed.TurnX, (place, value) => place with { TurnX = value }),
                CreateTurn("Przechylenie na bok", "AxisY", () => Placed.TurnY, (place, value) => place with { TurnY = value }),
                CreateTurn("Obrót w poziomie", "AxisZ", () => Placed.TurnZ, (place, value) => place with { TurnZ = value }),
            ],
            [PlaceTool.Size] =
            [
                CreateSize("Cała część", "Accent", () => Placed.Size, (place, value) => place with { Size = value }),
                CreateSize("Szerokość", "AxisX", () => Placed.SizeX, (place, value) => place with { SizeX = value }),
                CreateSize("Głębokość", "AxisY", () => Placed.SizeY, (place, value) => place with { SizeY = value }),
                CreateSize("Wysokość", "AxisZ", () => Placed.SizeZ, (place, value) => place with { SizeZ = value }),
            ],
            [PlaceTool.Shape] = CreateShapeRows(),
        };

        PlaceRow CreateMove(string name, string color, Func<float> read, Func<KitPlace, float, KitPlace> write) => new(name, color, "%", -25, 25, 0.2, (-200, 200),
            () => read() / Height * 100, value => Place(place => write(place, (float)(value / 100 * Height)))) { HasOtherAxes = () => HasStraightHandles };

        PlaceRow CreateTurn(string name, string color, Func<float> read, Func<KitPlace, float, KitPlace> write) => new(name, color, "°", -180, 180, 1, (-180, 180),
            () => read(), value => Place(place => write(place, (float)value))) { HasOtherAxes = () => HasStraightHandles };

        PlaceRow CreateSize(string name, string color, Func<float> read, Func<KitPlace, float, KitPlace> write) => new(name, color, "%", 25, 200, 1, (SmallestSize * 100, LargestSize * 100),
            () => read() * 100, value => Place(place => write(place, (float)value / 100)));
    }

    private float Height => _workshop?.Height ?? 1;

    private KitPlace Placed => ShownPart?.Place ?? KitPlace.Original;

    /// <summary>Zmiana z suwaka albo z pola.</summary>
    private void Place(Func<KitPlace, KitPlace> change)
    {
        SetPlace(change(Placed));
        _placing.Stop();
        _placing.Start();
    }

    /// <summary>Zmiana z uchwytu na podglądzie.</summary>
    public void Drag(PlaceDrag drag)
    {
        if (IsTuning)
        {
            DragEffect(drag);
            return;
        }
        if (!IsPlacing)
            return;
        _placing.Stop();
        if (_dragStart is null)
        {
            EndPlacing(); // Wcześniejszy ruch suwaka to osobna zmiana.
            _dragStart = Placed;
        }
        SetPlace((drag.Tool, drag.Axis) switch
        {
            (PlaceTool.Move, _) => _dragStart.WithMove(_dragStart.Move + drag.Move),
            (PlaceTool.Turn, _) => _dragStart.WithRotation(_dragStart.Rotation * Matrix4x4.CreateFromAxisAngle(drag.Around, drag.Amount)),
            (_, 0) => _dragStart with { SizeX = Limit(_dragStart.SizeX) },
            (_, 1) => _dragStart with { SizeY = Limit(_dragStart.SizeY) },
            (_, 2) => _dragStart with { SizeZ = Limit(_dragStart.SizeZ) },
            _ => _dragStart with { Size = Limit(_dragStart.Size) },
        });

        float Limit(float size) => Math.Clamp(size * drag.Amount, SmallestSize, LargestSize);
    }

    private void SetPlace(KitPlace place)
    {
        if (CanPlace && ShownPart is { } part && part.Place != place)
            Adjust(part with { Place = place });
    }

    /// <summary>Krok zmiany, która jeszcze trwa. Do historii i na dysk trafia dopiero całość.</summary>
    private void Adjust(KitPart part)
    {
        _placeStart ??= KitWork.Read(_kit!);
        Change(_kit!.WithPart(part));
        ShowView();
        ShowPlace();
    }

    private void ShowPlace()
    {
        foreach (var row in ToolRows)
            row.Refresh();
        PullRow.Refresh();
        PropertyChanged?.Invoke(this, new(nameof(CanResetPlace)));
        PropertyChanged?.Invoke(this, new(nameof(CanResetShape)));
        foreach (var row in DecalRows)
            row.Refresh();
        ShowDye();
        ShowFinish();
        ShowEffect();
    }

    /// <summary>Zapisuje ustawienie części jako jedną zmianę.</summary>
    private void EndPlacing()
    {
        _placing.Stop();
        (_dragStart, _effectStart) = (null, null);
        PutMapLimit();
        if (_placeStart is not { } start || _kit is null)
            return;
        _placeStart = null;
        _looks.Add(start);
        Change(_kit);
        ForgetPlaced(start);
        ShowRows();
        Refresh();
    }

    private void ForgetPlaced(KitWork before)
    {
        foreach (var part in before.FindChanged(_kit!))
            _pictures.Forget($"część:{part}");
        _pictures.Forget("wariant:");
    }

    public void ResetPlace()
    {
        EndPlacing();
        SetPlace(KitPlace.Original);
        EndPlacing();
    }

    /// <summary>Przysuwa część do ciała, aż się go dotknie.</summary>
    public void Snug()
    {
        if (CanSnug)
            Move((workshop, kit, part) => workshop.Snug(kit, part));
    }

    /// <summary>Przenosi część tam, gdzie jest jej kość.</summary>
    public void MoveToBone()
    {
        if (CanMoveToBone)
            Move((workshop, kit, part) => workshop.MoveToBone(kit, part));
    }

    public bool CanMoveToBone => CanPlace && CanChooseMotion && IsFromBone;

    private async void Move(Func<IModelWorkshop, ModelKit, string, KitPlace> find)
    {
        if (_workshop is not { } workshop)
            return;
        EndPlacing();
        var (kit, part) = (_kit!, ShownPart!);
        try
        {
            var place = await Task.Run(() => find(workshop, kit, part.Id));
            if (_workshop != workshop || ShownPart != part)
                return;
            SetPlace(place);
            EndPlacing();
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }
    }

    // Ruch części i kopie dodatku

    public bool HasAddition => IsReady && IsCompose && ShownPart is { IsAddition: true };
    public IReadOnlyList<KitGroup> Groups => KitGroup.All;

    public KitGroup? PartGroup
    {
        get => HasAddition ? KitGroup.Find(ShownPart!.Group) : null;
        set
        {
            if (value is null || !HasAddition || value == PartGroup)
                return;
            Change(_kit!.WithPart(ShownPart! with { Group = value.Id }));
            _group = value.Id;
            ShowRows();
            Refresh();
        }
    }

    /// <summary>Ruch można wybrać dodatkowi i rzeczy, która nie łączy się z ciałem, na przykład broni, także tej z gry.</summary>
    public bool CanChooseMotion => IsReady && IsCompose && Bones.Count > 0 && (ShownPart is { } part ? _kit!.CanChooseMotion(part) : IsOriginalShown && Slot is { IsWhole: true });

    /// <summary>Tylko część z pliku ma wagi z edytora grafiki.</summary>
    public string FileMotionName => ShownPart is { File.Length: > 0 } ? "Jak w pliku" : "Jak w grze";

    private KitMotion Motion => ShownPart?.Motion ?? KitMotion.FromFile;
    public bool IsFromFile { get => Motion.Kind == KitMotionKind.File; set => ChooseMotion(value, KitMotionKind.File); }
    public bool IsFromBody { get => Motion.Kind == KitMotionKind.Body; set => ChooseMotion(value, KitMotionKind.Body); }
    public bool IsFromBone { get => Motion.Kind == KitMotionKind.Bone; set => ChooseMotion(value, KitMotionKind.Bone); }

    public string MotionHint => Motion.Kind switch
    {
        KitMotionKind.File => ShownPart is { File.Length: > 0 } ? "Część rusza się z kośćmi, które dostała w Blenderze." : "Część rusza się tak, jak w modelu z gry.",
        KitMotionKind.Body => "Część zgina się jak ciało, na którym leży. Dobre dla ubrań i pancerza, bo ciało rzadziej je wtedy przebija.",
        _ => "Część jest sztywna i trzyma się jednej kości. Dobre dla tarczy, hełmu albo sakiewki. Gdy po zmianie kości leży daleko od niej, przenieś ją.",
    };

    public string MotionNote => ShowsMotion && IsOriginalShown ? CopyNote : "";

    public IReadOnlyList<MotionBone> Bones { get; private set; } = [];

    public MotionBone? SelectedBone
    {
        get => Bones.FirstOrDefault(bone => bone.Id == Motion.Bone);
        set
        {
            if (value is not null && IsFromBone)
                SetMotion(new(KitMotionKind.Bone, value.Id));
        }
    }

    /// <summary>Następne kliknięcie na modelu wskaże kość.</summary>
    public bool IsPickingBone
    {
        get => field && CanChooseMotion && IsFromBone;
        set
        {
            if (value == IsPickingBone)
                return;
            field = value;
            if (value)
                Player.Pause(); // W ruszający się model trudno trafić.
            Refresh();
        }
    }

    private void ChooseMotion(bool isChosen, KitMotionKind kind)
    {
        if (!isChosen || kind == Motion.Kind || !CanChooseMotion)
            return;
        var kit = OpenShown(out var part);
        try
        {
            // Zaczyna od kości, która i tak rusza częścią najmocniej.
            SetMotion(kind != KitMotionKind.Bone ? new(kind) : _workshop!.FindBone(kit, part.Id) is { } bone ? new(kind, bone) : Motion);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }
    }

    private void SetMotion(KitMotion motion)
    {
        if (!CanChooseMotion || motion == Motion)
            return;
        if (ShownPart is { } part)
            SetPart(part with { Motion = motion });
        else
            Edit(copy => copy with { Motion = motion });
    }

    /// <summary>Zmiana ustawień części za jednym razem.</summary>
    private void SetPart(KitPart part)
    {
        EndPlacing();
        _looks.Add(KitWork.Read(_kit!));
        PutWork(KitWork.Read(_kit!.WithPart(part)));
    }

    /// <summary>Ciało pod dodatkiem znika z modelu.</summary>
    public bool HidesBody
    {
        get => ShownPart is { HidesBody: true };
        set
        {
            if (HasAddition && value != HidesBody)
                SetPart(ShownPart! with { HidesBody = value });
        }
    }

    /// <summary>Dokłada drugi egzemplarz dodatku i od razu go zakłada.</summary>
    public void Copy(bool isMirrored)
    {
        if (!HasAddition || _workshop is not { } workshop)
            return;
        EndPlacing();
        var kit = _kit!.WithCopy(ShownPart!.Id, isMirrored, workshop.Bones, out var copy);
        Wear(kit, copy, isMirrored ? $"Po drugiej stronie jest „{copy.Name}”. Ma własne położenie i ruch." : $"Kopia „{copy.Name}” leży na razie dokładnie na pierwszej części. Przesuń ją.");
        if (!isMirrored)
            IsPlacing = true;
    }

    // Cały model

    /// <summary>Puste miejsce ma być decyzją, a nie przeoczeniem.</summary>
    public string EmptyText => _kit?.EmptySlots.Select(slot => slot.Name).ToArray() is { Length: > 0 } names
        ? $"{(names.Length == 1 ? "Puste miejsce" : "Puste miejsca")}: {string.Join(", ", names)}. Tak samo będzie w grze." : "";
    public bool HasEmpty => EmptyText.Length > 0;

    /// <summary>W puste miejsca wracają części z gry.</summary>
    public void FillEmpty()
    {
        if (_kit is not null)
            SetLook(_kit.EmptySlots.ToArray().Aggregate(_kit.Look, (look, slot) => look.Choose(slot.Id, null)));
    }

    public string TotalText => _view is null ? "" : $"{ResourceText.Count(_view.Triangles, "trójkąt", "trójkąty", "trójkątów")}, {(_kit!.Copy is null ? "w grze" : "w wersji z moda")} {_kit.Cut.Length:N0}";

    public string VariantName
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(CanSaveVariant)));
        }
    } = "";

    public bool CanSaveVariant => IsReady && VariantName.Trim().Length > 0;
    public IReadOnlyList<VariantRow> Variants { get; private set; } = [];
    public bool HasVariants => Variants.Count > 0;

    public string ModName
    {
        get => _session.ModName;
        set
        {
            _session.ModName = value;
            Refresh();
        }
    }

    public string SaveHint => !IsReady ? "" : _isSaving ? "Trwa zapis." : _isAdding ? "Trwa dodawanie części." : _session.GameFolder is not { IsReady: true } game ? "Najpierw wskaż folder gry."
        : game.FindModPath(ModName) is null ? "Wpisz nazwę moda, która może być nazwą pliku."
        : _library is not { HasLinks: true } ? "Trwa odczyt powiązań między plikami. Zapis będzie możliwy za chwilę."
        : _kit is { Copy: null, Look: { IsOriginal: true, Icon: null, Moves.Count: 0 } } ? "To jest wygląd z gry, więc nie ma czego zapisywać. Wybierz inną część, zmień ruch albo zrób ikonę."
        : AsksForReach ? "Wybierz wyżej, kto ma dostać nowy ruch i efekty." : "";
    public bool CanSave => IsReady && SaveHint.Length == 0;
    public bool CanRestore => IsReady && _mods.Count > 0 && !_isSaving && !_isAdding;
    public string RestoreHint => _mods.Count == 0 ? "Żaden mod zapisany w SHANTIRI nie zmienia tego modelu."
        : $"Usuwa zmiany tego modelu z: {string.Join(", ", _mods.Select(Path.GetFileName))}. Gra znów czyta oryginalne pliki. Zestaw i warianty zostają.";

    /// <summary>Wynik ostatniego zapisu albo innej pracy.</summary>
    public string Result { get; private set; } = "";
    public bool HasFailed { get; private set; }

    // Cięcie

    public bool IsCutLocked => _kit?.IsCutLocked == true;
    public bool CanEditCut => IsReady && !IsCutLocked;

    public string CutHint => _kit is null ? "" : IsCutLocked ? "Linie są zablokowane, bo zestaw ma już nowe części, które się na nich kończą. Po przesunięciu linii przestałyby pasować."
        : Slot is null ? "Dodatki nie należą do oryginalnego ciała. Wybierz inne miejsce z lewej."
        : Slot.IsWhole ? $"„{Slot.Name}” to w modelu osobna rzecz, która nie łączy się z ciałem, więc nie trzeba jej wycinać."
        : $"Maluj po modelu. Trójkąty pod pędzlem przejdą do miejsca „{Slot.Name}”. Inne miejsce wybierzesz z lewej.";

    /// <summary>Wielkość pędzla od 0 do 1.</summary>
    public float Brush { get; set; } = 0.25f;

    public string SlotName
    {
        get => Slot?.Name ?? "";
        set
        {
            if (Slot is not { } slot || value.Trim().Length == 0 || value.Trim() == slot.Name)
                return;
            Change(_kit! with { Slots = [.. _kit.Slots.Select(known => known.Id == slot.Id ? known with { Name = value.Trim() } : known)] });
            ShowRows();
            Refresh();
        }
    }

    public bool HasSlot => Slot is not null;
    public bool CanRemoveSlot => CanEditCut && Slot is { } slot && _kit!.CountTriangles(slot.Id) == 0;

    // Eksport

    public string ExportText => _slot is null ? "W pliku będzie całe ciało jako wzór. Zrób na nim dodatek, na przykład kapelusz albo naramiennik."
        : $"W pliku będzie „{SlotTitle}” do przerobienia, szkielet z animacjami i reszta ciała jako wzór.";
    public string? ExportPath { get; private set; }
    public bool HasExport => ExportPath is not null;

    // Import

    public string ImportFile => _importPath is null ? "" : Path.GetFileName(_importPath);
    public bool HasImport => _importPath is not null;
    public string ImportProblem { get; private set; } = "";
    public IReadOnlyList<SlotChoice> ImportSlots { get; private set; } = [];

    public SlotChoice? ImportSlot
    {
        get => _isFilling ? null : _importSlot;
        set
        {
            if (value is null || value == _importSlot)
                return;
            _importSlot = value;
            ReadImport();
        }
    }

    public bool IsPulled
    {
        get;
        set
        {
            field = value;
            ReadImport();
        }
    } = true;

    public string ImportName
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(CanAdd)));
        }
    } = "";

    public IReadOnlyList<CheckRow> Checks { get; private set; } = [];
    public bool HasEdge => _check is { EdgePoints: > 0 };
    public bool CanAdd => _check is { CanAdd: true } && ImportName.Trim().Length > 0;

    // Cofanie

    public bool ShowsHistory => IsCompose || IsCut;
    public bool CanUndo => IsReady && (IsCompose ? _looks.CanUndo : IsCut && _cuts.CanUndo && !IsCutLocked);
    public bool CanRedo => IsReady && (IsCompose ? _looks.CanRedo : IsCut && _cuts.CanRedo && !IsCutLocked);

    public void Undo()
    {
        EndPlacing();
        if (!CanUndo)
            return;
        if (IsCompose)
            PutWork(_looks.Undo(KitWork.Read(_kit!)));
        else
            PutCut(_cuts.Undo((_kit!.Slots, _kit.Cut)));
    }

    public void Redo()
    {
        EndPlacing();
        if (!CanRedo)
            return;
        if (IsCompose)
            PutWork(_looks.Redo(KitWork.Read(_kit!)));
        else
            PutCut(_cuts.Redo((_kit!.Slots, _kit.Cut)));
    }

    public void Shuffle()
    {
        // Przy małym zestawie los łatwo trafia w to samo, a przycisk ma coś zmienić.
        for (var i = 0; i < 20 && IsReady; i++)
            if (_kit!.Shuffle(Random.Shared) is var look && !look.IsSame(_kit.Look))
            {
                SetLook(look);
                return;
            }
    }

    /// <summary>Blokuje albo odblokowuje miejsce dla losowania.</summary>
    public void ToggleLock(SlotRow row)
    {
        Change(_kit!.ToggleLock(row.Id, row.Group));
        ShowRows();
    }

    public void ShowOriginal() => SetLook(new());

    /// <summary>Zakłada albo zdejmuje dodatek.</summary>
    public void Toggle(PartTile tile)
    {
        if (_kit is null || _slot is not null || tile.Id is not { } id)
            return;
        _tile = id;
        SetLook(_kit.Look.Toggle(id));
    }

    private void SetLook(KitLook look)
    {
        if (_kit is null || !IsReady || look.IsSame(_kit.Look))
            return;
        EndPlacing();
        var work = KitWork.Read(_kit);
        _looks.Add(work);
        PutWork(work with { Look = look });
    }

    private void PutWork(KitWork work)
    {
        var before = KitWork.Read(_kit!);
        Change(work.Put(_kit!));
        if (before.FindChanged(_kit!).Any())
            ForgetPlaced(before);
        (Result, _shared) = ("", default);
        ShowRows();
        ShowView();
        Refresh();
    }

    private void PutCut((IReadOnlyList<KitSlot> Slots, byte[] Cut) cut)
    {
        Change(_kit! with { Slots = cut.Slots, Cut = cut.Cut });
        if (Slot is null)
            _slot = _kit!.Slots.FirstOrDefault()?.Id;
        ForgetOriginals();
        ShowRows();
        ShowView();
        Refresh();
    }

    // Zestawy

    /// <summary>Otwiera zestaw tej jednostki albo proponuje utworzenie nowego.</summary>
    public async void Show(string path)
    {
        if (_session.Library is not { } library || library.GetFile(path) is not { } file || _session.ModelDesigner is not { } designer)
            return;
        var model = await Task.Run(() => designer.FindModel(library, file));
        if (model is not null && _kits.FirstOrDefault(kit => kit.Model.Equals(model.Path, StringComparison.OrdinalIgnoreCase)) is { } known)
        {
            await Open(known);
            return;
        }
        ShowStart();
        Start.Select(file);
    }

    public void ShowStart()
    {
        if (IsLibrary)
            CloseLibrary();
        (IsStart, IsBorrow) = (true, false);
        Player.Pause();
        Refresh();
    }

    public void CloseStart()
    {
        IsStart = _kit is null;
        Refresh();
    }

    /// <summary>Zaczyna nowy zestaw od modelu z zasobów. Gdy się nie uda, przyczyna jest na ekranie nowego zestawu.</summary>
    public void Create(ResourceFile model, string name, ModelCopy? copy)
    {
        ShowStart();
        Start.Name = name;
        Create(model, name, Task.FromResult(copy));
    }

    /// <summary>Otwiera zestaw i robi z modelem z zasobów to, na co pozwala jego szkielet: bierze z niego części albo dodaje go w całości.</summary>
    public async void Use(KitFit fit, ResourceFile model)
    {
        if (_kits.FirstOrDefault(kit => kit.Folder == fit.Kit.Folder) is not { } kit)
            return;
        Page = KitPage.Compose;
        if (_kit?.Folder != kit.Folder || _workshop is null)
            await Open(kit);
        else
        {
            if (IsLibrary)
                CloseLibrary();
            (IsStart, IsBorrow) = (false, false);
        }
        Refresh();
        if (_kit?.Folder != kit.Folder || fit.IsSame)
            return;
        if (fit.Relative is not null)
            ShowBorrow(model.Path);
        else
            AddWhole(model);
    }

    /// <summary>Dodaje cały model do listy dodatków.</summary>
    private async void AddWhole(ResourceFile model)
    {
        if (!CanAddFiles || _workshop is not { } workshop || _kit is not { } start)
            return;
        (_isAdding, Result, HasFailed) = (true, $"Czytam model {model.ShortName}.", false);
        Refresh();
        try
        {
            var check = await Task.Run(() => workshop.Take(start, model));
            if (_workshop != workshop || _kit is not { } kit)
                return;
            if (!check.CanAdd)
                throw new InvalidDataException(string.Join(' ', check.Notes.Where(note => note.IsProblem).Select(note => note.Text)));
            if (_session.Kits.FindSame(kit, null, check.Content) is { } same)
                throw new InvalidDataException($"Ta część już jest w zestawie jako „{same.Name}”.");
            kit = _session.Kits.AddPart(kit, model.ShortName, null, check.Triangles, check.Content, out var part, check.Group);
            Put(kit, part, $"{DescribeAdded(part)} Miejsce i wielkość ustawisz potem w zakładce „Położenie”, a kość w „Ruch”.");
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            if (_workshop == workshop)
                Fail($"Nie dodano modelu {model.ShortName}. {e.Message}");
        }
        finally
        {
            _isAdding = false;
            Refresh();
        }
    }

    private async void Create(ResourceFile file, string name, Task<ModelCopy?> starting)
    {
        if (_session.ModelDesigner is not { } designer || _session.Library is not { } library)
            return;
        Start.Problem = "";
        try
        {
            var copy = await starting;
            var kit = await Task.Run(() => _session.Kits.Add(designer.CreateKit(library,
                designer.FindModel(library, file) ?? throw new InvalidDataException("Ta jednostka nie ma modelu, który da się pociąć."), name, copy), copy));
            _kits.Add(kit);
            Page = KitPage.Compose;
            await Open(kit);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Start.Problem = $"Nie utworzono zestawu. {e.Message}";
        }
    }

    public void Remove()
    {
        if (_kit is not { } kit)
            return;
        try
        {
            _session.Kits.Remove(kit);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie usunięto zestawu. {e.Message}");
            return;
        }
        _kits.RemoveAll(known => known.Folder == kit.Folder);
        _ = Open(_kits.FirstOrDefault());
    }

    private void ReadLibrary()
    {
        _library = _session.Library;
        Lighting.Find(_library);
        Start.Show(_library);
        _ = Open(_kits.FirstOrDefault(kit => kit.Folder == _kit?.Folder) ?? _kits.FirstOrDefault(), keeps: true);
    }

    /// <param name="keeps">To ten sam zestaw z nowym spisem plików, więc historia i widok zostają.</param>
    private async Task Open(ModelKit? kit, bool keeps = false)
    {
        var opening = ++_opening;
        EndStroke();
        if (IsLibrary)
            CloseLibrary();
        IsBorrow = false;
        Borrow.Close();
        var isSame = keeps && kit is not null && kit.Folder == _kit?.Folder;
        var wasStart = IsStart && isSame;
        if (!isSame)
        {
            _workshop = null; // Miejsca nowego zestawu nie pasują do poprzedniego, więc okno nie może ich teraz razem pokazać.
            (_isIconing, _units, GameIcon, NewIcon, _drawnIcon) = (false, KitUnits.None, null, null, null);
            _looks.Clear();
            _new.Clear();
            _cuts.Clear();
            (_bone, _palette) = (null, null);
            (_slot, _tile, _view, Result, ExportPath) = (kit?.Slots.FirstOrDefault()?.Id, null, null, "", null);
            _views.Clear();
            ClearImport();
            VariantName = "";
            PaintMode = PaintMode.Dyes; // Pierwsze kliknięcie nowego modelu nie może po nim malować.
        }
        (_kit, _workshop, _mods, Problem, IsStart) = (kit, null, [], "", kit is null || wasStart);
        _pictures.Clear();
        ShowKits();
        ShowRows();
        Refresh();
        if (!isSame)
            Player.Show(_library, null, [], null);
        if (kit is null || _library is not { } library || _session.ModelDesigner is not { } designer)
        {
            Problem = kit is null ? "" : "Model pojawi się po odczytaniu plików gry.";
            Refresh();
            return;
        }
        try
        {
            var (workshop, animations, regions) = await Task.Run(() =>
            {
                var opened = designer.Open(library, kit, _session.Kits.GetFolder(kit));
                opened.ShowCut(kit, _colors); // Zestaw z innego modelu zgłosi się tutaj.
                _ = opened.CanMove; // Od razu czyta animacje, żeby okno potem na nie nie czekało.
                return (opened, opened.Animations, opened.Regions);
            });
            if (opening != _opening)
                return;
            (_workshop, _animations, ProportionRows) = (workshop, animations, ChooseProportions(regions));
            Bones = [.. workshop.Bones.Select((bone, number) => new MotionBone(bone, ModelBones.Describe(workshop.Skeleton, number)))];
            EffectBones = [new("", "Do tej części"), .. Bones];
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            if (opening != _opening)
                return;
            Problem = e.Message;
            Refresh();
            return;
        }
        _view = null;
        FindGroups();
        ShowRows();
        ShowView();
        Refresh();
        FindSaved();
        FindUnits();
        FindUpdates();
    }

    /// <summary>Zestaw sprzed podziału dodatków na grupy dostaje je według kości.</summary>
    private async void FindGroups()
    {
        if (_workshop is not { } workshop || _kit is not { } kit)
            return;
        var groups = new Dictionary<string, string>();
        await Task.Run(() =>
        {
            foreach (var part in kit.Parts.Where(part => part is { IsAddition: true, Group: null }))
                try
                {
                    groups.Add(part.Id, workshop.GuessGroup(kit, part.Id));
                }
                catch (Exception e) when (IsDiskProblem(e))
                {
                    // Brak pliku zgłosi miniatura tej części. Do tego czasu część jest w grupie „Inne”.
                }
        });
        if (_workshop != workshop || groups.Count == 0)
            return;
        Change(_kit with { Parts = [.. _kit.Parts.Select(part => part.Group is null && groups.TryGetValue(part.Id, out var group) ? part with { Group = group } : part)] });
        if (_slot is null && _kit.FindPart(_tile) is { } shown)
            _group = KitGroup.Find(shown.Group).Id;
        ShowRows();
        Refresh();
    }

    private void ShowKits()
    {
        KitRow[] rows = [.. _kits.OrderBy(kit => kit.Name, StringComparer.CurrentCultureIgnoreCase).Select(kit => new KitRow(kit.Folder, kit.Name))];
        if (Kits.SequenceEqual(rows))
            return;
        Fill(nameof(SelectedKit), nameof(Kits), () => Kits = rows);
    }

    private void Change(ModelKit kit)
    {
        _kits[_kits.FindIndex(known => known.Folder == kit.Folder)] = _kit = kit;
        if (_strokeStart is not null || _placeStart is not null)
            return; // Zapisze to koniec pociągnięcia pędzla albo ustawiania części.
        try
        {
            _session.Kits.Save(kit);
            _session.Messages.Report("kitsave");
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            _session.Messages.Report("kitsave", new Message(MessageSeverity.Warning, $"Nie zapisano zestawu {kit.Name}. {e.Message}", ViewIds.ModelKit));
        }
    }

    // Podgląd

    /// <summary>Składa model w tle. Gdy w tym czasie coś się zmieni, robi to jeszcze raz, więc na końcu widać najnowszy.</summary>
    private async void ShowView()
    {
        ShowIcon();
        _isOutdated = true;
        if (_isShowing)
            return;
        _isShowing = true;
        try
        {
            while (_isOutdated && _workshop is { } workshop && _kit is { } kit)
            {
                _isOutdated = false;
                var (page, spread, check, mark) = (Page, Spread, _check, CreateMark());
                KitView view;
                // Nowy ruch pojawia się razem z modelem, żeby efekt nie zostawał w tyle za częścią.
                var hasMoves = ChangesMoves(kit);
                var animation = _view is not null && (hasMoves || _hadMoves) ? Player.Selected?.Animation : null;
                var (tuned, part) = (IsTuning ? ShownEffect : null, ShownPart?.Id);
                AnimationContent? content;
                KitEffectSpot? spot;
                try
                {
                    (view, content, spot) = await Task.Run(() => (page == KitPage.Compose ? workshop.Show(kit, kit.Look, spread, mark) : page == KitPage.Import && check is not null ? check.View
                        : workshop.ShowCut(kit, _colors, spread), animation is null ? null : workshop.ShowMove(kit, kit.Look, animation),
                        tuned is null ? null : workshop.FindEffectSpot(kit, kit.Look, part!, tuned)));
                }
                catch (Exception e) when (IsDiskProblem(e))
                {
                    if (workshop == _workshop)
                        Fail(e.Message);
                    continue;
                }
                if (workshop != _workshop || _drawing is not null)
                    continue; // Pociągnięcie pędzla pokazuje model samo, a po nim i tak złoży się nowy.
                (_hadMoves, _effectSpot) = (hasMoves, (tuned?.Id, spot));
                Put(view, Player.Selected?.Animation == animation ? content : null);
            }
        }
        finally
        {
            _isShowing = false;
        }
    }

    private void Put(KitView view, AnimationContent? content)
    {
        var isFirst = _view is null;
        _view = view;
        _views.Enqueue(view);
        if (_views.Count > RememberedViews)
            _views.Dequeue();
        PropertyChanged?.Invoke(this, new(nameof(Subject)));
        PropertyChanged?.Invoke(this, new(nameof(Model)));
        PropertyChanged?.Invoke(this, new(nameof(TotalText)));
        PropertyChanged?.Invoke(this, new(nameof(PlaceTarget)));
        PropertyChanged?.Invoke(this, new(nameof(MouseHint)));
        PropertyChanged?.Invoke(this, new(nameof(BonePoints)));
        PropertyChanged?.Invoke(this, new(nameof(BoneText)));
        if (isFirst)
            Player.Show(_library, view.Model, _animations, Player.Selected is { Animation: not null } played ? played : FindIdle(), isSame: true);
        else
            Player.Swap(Model!, content);
        ShowMap();
        ShowComparison();
    }

    private AnimationChoice? FindIdle() => _animations.FirstOrDefault(animation => animation.Name.StartsWith("idle", StringComparison.OrdinalIgnoreCase)) is { } idle ? new(idle) : null;

    /// <summary>Kliknięto model albo przeszedł po nim pędzel.</summary>
    public void Pick(ModelContent model, ModelHit hit)
    {
        var (part, triangle) = (hit.Part, hit.Triangle);
        if (_views.LastOrDefault(view => view.Model == model) is not { } view || _kit is null || _workshop is null)
            return;
        var piece = view.Pieces[part];
        if (IsPickingBone)
        {
            if (piece.Part == ShownPart!.Id || _workshop.FindBone(view, part, triangle) is not { } bone)
                return; // Część zasłania ciało, które trzeba wskazać obok niej.
            IsPickingBone = false;
            SetMotion(new(KitMotionKind.Bone, bone));
            return;
        }
        if (IsPickingEffect)
        {
            PickEffect(piece, triangle);
            return;
        }
        if (IsPickingEffectBone)
        {
            if (_workshop.FindBone(view, part, triangle) is { } bone)
                PinEffect(bone);
            return;
        }
        if (IsPainting)
        {
            if (piece.Part is null)
                Paint(piece.Triangles[triangle]);
            return;
        }
        if (IsImport)
            return;
        if (piece.Slot == _slot && (piece.Slot is not null || piece.Part == _tile))
        {
            if (IsMarking)
                Mark(view, part, triangle);
            else if (!PaintAt(view, hit))
                PointFragment(view, part, triangle);
            return;
        }
        if (_isAdding || _strokeAdds is not null || _drawing is not null)
            return; // Pociągnięcie pędzla nie przechodzi na sąsiednią część.
        EndPlacing();
        if (piece.Slot is null && _kit.FindPart(piece.Part) is { } addition)
            Select(addition);
        else
            (_slot, _tile) = (piece.Slot, null);
        ShowRows();
        if (!IsMarking && PaintMode == PaintMode.Dyes)
            PointFragment(view, part, triangle);
        Refresh();
        if (IsMarking)
            Mark(view, part, triangle);
        _isChoosingPart = IsDrawing; // To kliknięcie tylko wybiera część, więc nic na niej nie maluje.
    }

    private void Paint(int triangle)
    {
        var slot = _kit!.Slots.ToList().FindIndex(known => known.Id == _slot);
        var cut = _workshop!.Paint(_kit, triangle, Brush, slot);
        if (cut.AsSpan().SequenceEqual(_kit.Cut))
            return;
        Player.Pause(); // Po ruszającym się modelu trudno malować.
        _strokeStart ??= _kit.Cut;
        Change(_kit with { Cut = cut });
        ShowView();
    }

    public void EndStroke()
    {
        EndPlacing();
        EndMarking();
        EndDrawing();
        if (_strokeStart is not { } start || _kit is null)
            return;
        _strokeStart = null;
        _cuts.Add((_kit.Slots, start));
        Change(_kit);
        ForgetOriginals();
        ShowRows();
        Refresh();
    }

    private void ForgetOriginals()
    {
        _pictureVersion++;
        _pictures.Forget("gra:");
        _pictures.Forget("wariant:");
    }

    // Listy

    private void ShowRows()
    {
        var (kit, workshop) = (_kit, _workshop);
        if (kit is null)
        {
            Fill(nameof(SelectedSlot), nameof(Slots), () => Slots = []);
            Fill(nameof(SelectedTile), nameof(Tiles), () => Tiles = []);
            Variants = [];
            return;
        }
        _new.ExceptWith(kit.Look.Choices.Values.Concat(kit.Look.Additions));
        var additions = kit.Parts.Where(part => part.IsAddition).ToArray();
        var groups = additions.GroupBy(part => KitGroup.Find(part.Group)).OrderBy(group => KitGroup.All.Index().First(known => known.Item == group.Key).Index).ToArray();
        if (_slot is null && groups.All(group => group.Key.Id != _group))
            _group = groups.FirstOrDefault()?.Key.Id;
        const string section = "Dodatki";
        SlotRow[] slots =
        [
            .. kit.Slots.Select((slot, number) =>
            {
                var chosen = kit.Look.Choices.GetValueOrDefault(slot.Id);
                var count = IsCut ? $"{kit.CountTriangles(slot.Id):N0}" : $"{1 + kit.Parts.Count(part => part.Slot == slot.Id)}";
                return new SlotRow("Części główne", slot.Id, null, slot.Name, chosen is null ? DescribeBase(kit) : chosen == KitLook.None ? "puste" : kit.FindPart(chosen)?.Name ?? DescribeBase(kit),
                    $"PartColor{number % _colors.Count + 1}", count, FindPicture(slot.Id, IsCompose ? chosen : null))
                {
                    IsEmpty = chosen == KitLook.None,
                    HasNew = IsCompose && kit.Parts.Any(part => part.Slot == slot.Id && _new.Contains(part.Id)),
                    IsLocked = kit.IsLocked(slot.Id, null),
                    CanLock = IsCompose,
                };
            }),
            .. groups.Select(group =>
            {
                var worn = group.Where(part => kit.Look.Additions.Contains(part.Id)).ToArray();
                return new SlotRow(section, null, group.Key.Id, group.Key.Name, worn.Length == 0 ? "nic nie założono" : string.Join(", ", worn.Select(part => part.Name)), null, IsCut ? "" : $"{group.Count()}",
                    worn.Length == 0 ? null : FindPicture(null, worn[0].Id)) { IsLocked = kit.IsLocked(null, group.Key.Id), CanLock = IsCompose, HasNew = IsCompose && group.Any(part => _new.Contains(part.Id)) };
            }),
            .. groups.Length > 0 ? [] : (SlotRow[])[new(section, null, null, "Dodatki", "zestaw nie ma jeszcze żadnego", null, "", null)],
        ];
        if (!Slots.SequenceEqual(slots))
            Fill(nameof(SelectedSlot), nameof(Slots), () => Slots = slots);

        PartTile[] tiles = _slot is null
            ? [.. additions.Where(part => KitGroup.Find(part.Group).Id == _group).Select(part => new PartTile(part.Id, part.Name, kit.Look.Additions.Contains(part.Id), FindPicture(null, part.Id)) { IsNew = _new.Contains(part.Id) })]
            :
            [
                Create(null, kit.Copy is null ? "Z gry" : "Z moda"),
                .. kit.Parts.Where(part => part.Slot == _slot).Select(part => Create(part.Id, part.Name)),
                Create(KitLook.None, "Puste"),
            ];
        if (_slot is null && _tile is null)
            _tile = tiles.FirstOrDefault(tile => tile.IsChosen)?.Id;
        if (!Tiles.SequenceEqual(tiles))
            Fill(nameof(SelectedTile), nameof(Tiles), () => Tiles = tiles);

        Variants =
        [
            .. workshop is null ? [] : kit.Variants.Select(variant => new VariantRow(variant.Name, Describe(kit, variant.Look), variant.Look.IsSame(kit.Look),
                _pictures.Get($"wariant:{variant.Name}:{string.Join('|', variant.Look.Choices.Select(choice => $"{choice.Key}={choice.Value}").Order(StringComparer.Ordinal))}:{string.Join('|', variant.Look.Additions)}:{variant.Look.Proportions}",
                    () => workshop.Show(kit, variant.Look)))),
        ];

        PartTile Create(string? id, string name) => new(id, name, kit.Look.Choices.GetValueOrDefault(_slot!) == id, FindPicture(_slot, id)) { IsNew = id is not null && _new.Contains(id) };
    }

    private static string Describe(ModelKit kit, KitLook look)
    {
        string[] names = [.. look.Choices.Values.Concat(look.Additions).Select(id => kit.FindPart(id)?.Name).OfType<string>()];
        var empty = look.Choices.Count(choice => choice.Value == KitLook.None);
        names = [.. names, .. empty == 0 ? [] : (string[])[ResourceText.Count(empty, "miejsce puste", "miejsca puste", "miejsc pustych")], .. look.Proportions.IsOriginal ? [] : (string[])["inne proporcje"], .. look.Icon is null ? [] : (string[])["nowa ikona"], .. look.Moves.Any(IsRetimed) ? (string[])["zmieniony ruch"] : [], .. look.Moves.Any(move => move.Sound is not null) ? (string[])["inne dźwięki"] : []];
        return names.Length == 0 ? $"wygląd {DescribeBase(kit)}" : string.Join(", ", names);
    }

    private PartPicture? FindPicture(string? slot, string? part)
    {
        if (_workshop is not { } workshop || _kit is not { } kit || part == KitLook.None)
            return null;
        var picture = _pictures.Get(part is null ? $"gra:{_pictureVersion}:{slot}" : $"część:{part}{(kit.FindPart(part) is { IsPainted: true } ? $":{_pictureVersion}" : "")}", () => workshop.ShowPart(kit, slot, part));
        if (!picture.IsReady)
        {
            picture.PropertyChanged -= ShowFacts;
            picture.PropertyChanged += ShowFacts;
        }
        return picture;
    }

    private void ShowFacts(object? sender, PropertyChangedEventArgs e) => PropertyChanged?.Invoke(this, new(nameof(PartFacts)));

    /// <summary>Lista gubi na stałe zaznaczenie, które dostała, zanim ma jego pozycję. Dlatego najpierw je oddaje, a dostaje na końcu.</summary>
    private void Fill(string selection, string list, Action change)
    {
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(selection));
        change();
        PropertyChanged?.Invoke(this, new(list));
        _isFilling = false;
        PropertyChanged?.Invoke(this, new(selection));
    }

    // Własne części i warianty

    public void RemovePart()
    {
        EndPlacing();
        if (ShownPart is not { } part)
            return;
        var files = _kit!.Files;
        Change(_kit.WithoutPart(part.Id));
        // Historia mogłaby przywrócić wygląd z częścią, której już nie ma.
        _looks.Clear();
        _tile = null;
        try
        {
            // Inne części mogą nadal korzystać z tego samego pliku.
            foreach (var file in files.Except(_kit.Files, StringComparer.OrdinalIgnoreCase))
                _session.Kits.DeleteFile(_kit, file);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Część zniknęła z zestawu, ale jej plik został na dysku. {e.Message}");
        }
        ShowRows();
        ShowView();
        Refresh();
    }

    public void SaveVariant()
    {
        if (!CanSaveVariant)
            return;
        Change(_kit!.WithVariant(VariantName));
        VariantName = "";
        ShowRows();
        Refresh();
    }

    public void ShowVariant(VariantRow row)
    {
        if (_kit?.Variants.FirstOrDefault(variant => variant.Name == row.Name) is { } variant)
            SetLook(variant.Look);
    }

    public void RemoveVariant(VariantRow row)
    {
        Change(_kit! with { Variants = [.. _kit.Variants.Where(variant => variant.Name != row.Name)] });
        ShowRows();
        Refresh();
    }

    public async void Save()
    {
        if (!CanSave || _session.Exchange is not { } exchange || _workshop is not { } workshop || _kit is not { } kit)
            return;
        var mod = _session.GameFolder!.FindModPath(ModName)!;
        (_isSaving, Result, HasFailed) = (true, "", false);
        Refresh();
        try
        {
            var (import, summary) = await Task.Run(() =>
            {
                var composed = workshop.Compose(kit, kit.Look, CreateIconPainter(workshop, kit));
                if (composed.Open > 0)
                    throw new InvalidDataException(string.Join(' ', composed.Notes.Where(note => note.IsProblem).Select(note => note.Text)));
                return (composed, exchange.Save(composed, mod, ImportTarget.Everywhere));
            });
            Result = $"Zapisano w UserMODs/{Path.GetFileName(mod)}: {ResourceText.Files(summary.Files.Count)}. Program odczytał je z powrotem i są takie, jak w podglądzie."
                + DescribeSaved(import)
                + DescribeReach(kit)
                + (import.Users.Count == 0 ? "" : $"\nTen wygląd dostaną też inne obiekty, które używają tych plików: {string.Join(", ", import.Users.Take(5).Select(Path.GetFileNameWithoutExtension))}{(import.Users.Count > 5 ? " i inne" : "")}.");
            _session.RefreshGameFolder();
        }
        catch (Exception e) when (IsDiskProblem(e) || e is RenderException)
        {
            Fail($"Nie zapisano moda. {e.Message}");
        }
        _isSaving = false;
        Refresh();
    }

    public async void Restore()
    {
        if (!CanRestore || _session.Exchange is not { } exchange || _session.Library is not { } library || _workshop is not { } workshop)
            return;
        (_isSaving, Result, HasFailed) = (true, "", false);
        Refresh();
        try
        {
            var summary = await Task.Run(() => exchange.Restore(library, workshop.Model));
            Result = $"Cofnięto {ResourceText.Files(summary.Files.Count)} w: {string.Join(", ", summary.Mods.Select(Path.GetFileName))}. "
                + (summary.Others.Count == 0 ? "Jednostka ma w grze znów swój oryginalny wygląd." : $"Ten model zmieniają jeszcze: {string.Join(", ", summary.Others)}.");
            _mods = [];
            _session.RefreshGameFolder();
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie przywrócono oryginału. {e.Message}");
        }
        _isSaving = false;
        Refresh();
    }

    private async void FindSaved()
    {
        if (_session.Exchange is not { } exchange || _library is not { } library || _workshop is not { } workshop)
            return;
        var mods = await Task.Run(() => exchange.FindSaved(library, workshop.Model));
        if (_workshop != workshop)
            return;
        _mods = mods;
        Refresh();
    }

    // Miejsca

    public void AddSlot()
    {
        if (!CanEditCut || _kit!.Slots.Count >= byte.MaxValue)
            return;
        var name = "Nowe miejsce";
        for (var number = 2; _kit.Slots.Any(slot => slot.Name == name); number++)
            name = $"Nowe miejsce {number}";
        var before = (_kit.Slots, _kit.Cut);
        var kit = _kit.WithSlot(name, out var id);
        _cuts.Add(before);
        _slot = id;
        PutCut((kit.Slots, kit.Cut));
    }

    public void RemoveSlot()
    {
        if (!CanRemoveSlot)
            return;
        _cuts.Add((_kit!.Slots, _kit.Cut));
        var kit = _kit.WithoutSlot(_slot!);
        PutCut((kit.Slots, kit.Cut));
    }

    /// <summary>Wraca do podziału, który program proponuje według kości.</summary>
    public async void ProposeCut()
    {
        if (!CanEditCut || _workshop is not { } workshop)
            return;
        try
        {
            var fresh = await Task.Run(workshop.Propose);
            if (_workshop != workshop || !CanEditCut)
                return;
            _cuts.Add((_kit!.Slots, _kit.Cut));
            PutCut(fresh);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }
    }

    // Blender

    private string ExportFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SHANTIRI", "Części", ModelKitStore.Clean(_kit!.Name, "Zestaw"));

    /// <summary>Zapisuje plik dla Blendera. Istniejącego nie rusza, bo może w nim być praca użytkownika.</summary>
    public async Task Export()
    {
        if (!IsReady || _isSaving || _workshop is not { } workshop || _kit is not { } kit)
            return;
        (_isSaving, Result, HasFailed) = (true, "", false);
        var (slot, name, folder) = (_slot, ModelKitStore.Clean(_slot is null ? "Dodatek" : SlotTitle, "Część"), ExportFolder);
        Refresh();
        try
        {
            ExportPath = await Task.Run(() =>
            {
                var path = Path.Combine(folder, $"{name}.glb");
                for (var number = 2; File.Exists(path); number++)
                    path = Path.Combine(folder, $"{name} {number}.glb");
                workshop.Export(kit, slot, path);
                return path;
            });
            Result = $"Zapisano plik {Path.GetFileName(ExportPath)}.";
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie zapisano pliku. {e.Message}");
        }
        _isSaving = false;
        Refresh();
    }

    // Nowa część

    /// <summary>Czyta plik z nową częścią i sam rozpoznaje jej miejsce.</summary>
    public async void Use(string path)
    {
        if (!IsReady || _workshop is not { } workshop || _kit is not { } kit)
            return;
        ClearImport();
        if (Page != KitPage.Import)
            Page = KitPage.Import;
        if (!path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
        {
            ImportProblem = "Program czyta pliki .glb. W Blenderze zapisz część przez File, Export, glTF 2.0 (.glb).";
            Refresh();
            return;
        }
        var checking = ++_checking;
        _importPath = path;
        ImportName = kit.FindFreeName(Path.GetFileNameWithoutExtension(path).Replace('_', ' '));
        SlotChoice[] slots = [.. kit.Slots.Select(slot => new SlotChoice(slot.Id, slot.Name)), new(null, "Dodatek na model")];
        Fill(nameof(ImportSlot), nameof(ImportSlots), () => ImportSlots = slots);
        try
        {
            var guess = await Task.Run(() => workshop.GuessSlot(kit, path));
            if (checking == _checking)
                ImportSlot = slots.First(slot => slot.Id == guess); // Wybór miejsca od razu sprawdza część.
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            if (checking == _checking)
                (_importTime, ImportProblem) = (File.GetLastWriteTimeUtc(path), $"Nie da się użyć tego pliku. {e.Message}");
        }
        Refresh();
    }

    private async void ReadImport()
    {
        if (_importPath is not { } path || ImportSlot is not { } slot || _workshop is not { } workshop || _kit is not { } kit)
            return;
        var checking = ++_checking;
        var isPulled = IsPulled;
        PartCheck? check = null;
        var problem = "";
        _importTime = File.GetLastWriteTimeUtc(path);
        try
        {
            check = await Task.Run(() => workshop.Check(kit, path, slot.Id, isPulled));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problem = $"Nie da się użyć tego pliku. {e.Message}";
        }
        if (checking != _checking)
            return;
        (_check, ImportProblem) = (check, problem);
        Checks = check is null ? [] : [.. CheckRow.Create(check, slot.Id is null ? 0 : kit.CountTriangles(slot.Id))];
        ShowView();
        Refresh();
    }

    /// <summary>Po powrocie z Blendera czyta plik jeszcze raz, jeśli się zmienił.</summary>
    public void FollowFile()
    {
        FollowTexture();
        if (_stamps.Count > 0)
            Library.Shelf.Load(); // Plik w folderze biblioteki mógł zapisać Blender.
        if (!IsImport || _importPath is not { } path || !File.Exists(path) || File.GetLastWriteTimeUtc(path) == _importTime)
            return;
        if (ImportSlot is null)
            Use(path);
        else
            ReadImport();
    }

    private void ClearImport()
    {
        _checking++;
        (_importPath, _check, ImportProblem, ImportName, Checks) = (null, null, "", "", []);
        _importSlot = null;
        Fill(nameof(ImportSlot), nameof(ImportSlots), () => ImportSlots = []);
    }

    public void Add()
    {
        if (!CanAdd || _check is not { } check || _kit is not { } kit)
            return;
        KitPart part;
        try
        {
            kit = _session.Kits.AddPart(kit, ImportName, check.Slot, check.Triangles, check.Content, out part, check.Group);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            ImportProblem = $"Nie zapisano części w folderze zestawu. {e.Message}";
            Refresh();
            return;
        }
        ClearImport();
        Put(kit, part, DescribeAdded(part));
    }

    /// <summary>Kopia dodatku od razu leży na modelu, bo powstaje po to, żeby ją zaraz ustawić.</summary>
    private void Wear(ModelKit kit, KitPart part, string result)
    {
        _looks.Add(KitWork.Read(kit));
        Change(kit with { Look = kit.Look.Toggle(part.Id) });
        Show(part, result);
    }

    /// <summary>Nowa część trafia tylko na swoją listę. Wygląd jednostki zmienia dopiero użytkownik.</summary>
    private void Put(ModelKit kit, KitPart part, string result)
    {
        Change(kit);
        _new.Add(part.Id);
        Show(part, result);
    }

    private void Show(KitPart part, string result)
    {
        Select(part);
        Page = KitPage.Compose;
        ShowRows();
        ShowView();
        (Result, HasFailed) = (result, false);
        Refresh();
    }

    private string DescribeAdded(KitPart part) => $"Część „{part.Name}” jest na liście „{(part.IsAddition ? KitGroup.Find(part.Group).Name : _kit?.Slots.FirstOrDefault(slot => slot.Id == part.Slot)?.Name)}”. Kliknij ją, żeby założyć.";

    private void Select(KitPart part) => (_slot, _group, _tile) = (part.Slot, part.IsAddition ? KitGroup.Find(part.Group).Id : null, part.IsAddition ? part.Id : null);

    /// <summary>Folder w katalogu programu, w którym leżą części otwartego zestawu.</summary>
    public string? PartsFolder => _kit is null ? null : _session.Kits.GetFolder(_kit);

    /// <summary>Co się teraz dopasowuje. Leży na podglądzie, bo przy gęstym pliku trwa to dłużej.</summary>
    public string WorkText => _isAdding ? Result : "";

    public bool CanAddFiles => IsReady && !_isAdding && !_isSaving;

    /// <summary>
    /// Dodaje do zestawu wskazane pliki i wszystkie pliki .glb ze wskazanych folderów. Części trafiają na listy, a wygląd zostaje. Pojedynczy plik, przy którym jest coś do wyboru albo do poprawienia, otwiera krok „Dodaj część do zestawu”.
    /// </summary>
    public async void AddFiles(IReadOnlyList<string> paths)
    {
        if (!CanAddFiles || _workshop is not { } workshop || _kit is not { } start)
            return;
        (_isAdding, Result, HasFailed) = (true, "Czytam pliki.", false);
        Refresh();
        var (selected, isPulled, added, problems) = (_slot, IsPulled, new List<KitPart>(), new List<string>());
        string? open = null;
        try
        {
            string[] files = await Task.Run(() => paths.SelectMany(path => Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*.glb").Order(StringComparer.CurrentCultureIgnoreCase) : Enumerable.Repeat(path, 1)).ToArray());
            if (files.Length == 0)
                problems.Add("We wskazanym folderze nie ma plików .glb.");
            foreach (var (number, path) in files.Index())
            {
                var file = Path.GetFileName(path);
                if (files.Length > 1)
                    Result = $"Czytam pliki: {number + 1} z {files.Length}.";
                PropertyChanged?.Invoke(this, new(nameof(Result)));
                try
                {
                    if (!path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Program czyta pliki .glb.");
                    var check = await Task.Run(() => workshop.Check(start, path, workshop.GuessSlot(start, path), isPulled));
                    if (_workshop != workshop || _kit is not { } kit)
                        return; // W tym czasie otwarto inny zestaw. Dodane części są już zapisane.
                    if (files.Length == 1 && (!check.CanAdd || check.OpenPoints > 0 || check.Slot is null && selected is not null))
                    {
                        open = path;
                        break;
                    }
                    if (!check.CanAdd)
                        throw new InvalidDataException(string.Join(' ', check.Notes.Where(note => note.IsProblem).Select(note => note.Text)));
                    if (_session.Kits.FindSame(kit, check.Slot, check.Content) is { } same)
                    {
                        problems.Add($"{file}: ta część już jest w zestawie jako „{same.Name}”.");
                        continue;
                    }
                    kit = _session.Kits.AddPart(kit, Path.GetFileNameWithoutExtension(path).Replace('_', ' '), check.Slot, check.Triangles, check.Content, out var part, check.Group);
                    added.Add(part);
                    if (check.OpenPoints > 0)
                        problems.Add($"{file}: brzeg części nie domyka się w {ResourceText.Count(check.OpenPoints, "punkcie", "punktach", "punktach")}.");
                    if (files.Length == 1)
                        Put(kit, part, DescribeAdded(part));
                    else
                        Change(kit);
                }
                catch (Exception e) when (IsDiskProblem(e))
                {
                    problems.Add($"{file}: {e.Message}");
                }
            }
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problems.Add(e.Message);
        }
        finally
        {
            _isAdding = false;
            Result = "";
            if (open is null && _workshop == workshop)
                ShowAdded(added, problems);
            Refresh();
        }
        if (open is not null)
            Use(open);
    }

    private void ShowAdded(List<KitPart> added, List<string> problems)
    {
        if (added.Count > 0)
        {
            _new.UnionWith(added.Select(part => part.Id));
            if (added.All(part => part.Slot != _slot || part.IsAddition && KitGroup.Find(part.Group).Id != _group))
                Select(added[0]);
            Page = KitPage.Compose;
            ShowRows();
        }
        var places = added.GroupBy(part => part.Slot).Select(group => $"{_kit?.Slots.FirstOrDefault(slot => slot.Id == group.Key)?.Name ?? "Dodatki"}: {string.Join(", ", group.Select(part => part.Name))}.");
        string[] lines =
        [
            .. added.Count switch
            {
                0 => ["Nie dodano żadnej części."],
                1 when problems.Count == 0 => [DescribeAdded(added[0])],
                _ => places.Prepend($"Nowe części na listach: {added.Count}. Kliknij część, żeby ją założyć."),
            },
            .. problems,
        ];
        (Result, HasFailed) = (string.Join('\n', lines), added.Count == 0);
    }

    // Części innych jednostek

    /// <summary>Widać wybór części z modeli, których szkielet pasuje do tej jednostki.</summary>
    public bool IsBorrow { get; private set; }

    /// <param name="wanted">Ścieżka modelu, który ma być od razu wybrany.</param>
    public void ShowBorrow(string? wanted = null)
    {
        if (!CanAddFiles || _kit is not { } kit || _workshop is not { } workshop || _library is not { } library)
            return;
        EndPlacing();
        (IsBorrow, Result) = (true, "");
        Player.Pause();
        Borrow.Show(library, kit, workshop, _kits, wanted);
        Refresh();
    }

    public void CloseBorrow()
    {
        IsBorrow = false;
        Borrow.Close();
        Refresh();
    }

    /// <summary>Dodaje wybrane części do list zestawu.</summary>
    public async void AddBorrowed()
    {
        if (!IsBorrow || !Borrow.CanAdd || _workshop is not { } workshop || _kit is not { } start)
            return;
        var (tiles, added, problems) = (Borrow.Chosen, new List<KitPart>(), new List<string>());
        CloseBorrow();
        (_isAdding, Result, HasFailed) = (true, "Przeliczam części na szkielet tej jednostki.", false);
        Refresh();
        try
        {
            foreach (var tile in tiles)
                try
                {
                    var check = tile.Take is { } take ? await Task.Run(() => take(start)) : null;
                    if (_workshop != workshop || _kit is not { } kit)
                        return; // W tym czasie otwarto inny zestaw. Dodane części są już zapisane.
                    if (check is { CanAdd: false })
                        throw new InvalidDataException(string.Join(' ', check.Notes.Where(note => note.IsProblem).Select(note => note.Text)));
                    if ((check is null ? kit.Parts.FirstOrDefault(part => part.Removed.Length == 0 && part.Slot == tile.Part.Slot && tile.Part.Origin!.IsSame(part.Origin)) : _session.Kits.FindSame(kit, check.Slot, check.Content)) is { } same)
                    {
                        problems.Add($"{tile.Part.Name}: ta część już jest w zestawie jako „{same.Name}”.");
                        continue;
                    }
                    KitPart part;
                    if (tile.Copy is { } copy)
                        _session.Kits.WriteCopy(kit, copy);
                    if (check is null)
                        kit = kit with { Parts = [.. kit.Parts, part = tile.Part with { Id = ModelKit.CreateId(), Name = kit.FindFreeName(tile.Part.Name) }] };
                    else
                    {
                        kit = _session.Kits.AddPart(kit, tile.Part.Name, check.Slot, check.Triangles, check.Content, out part, check.Slot is null ? tile.Part.Group ?? check.Group : null);
                        part = part with { Dyes = tile.Part.HasLayers ? [] : tile.Part.Dyes, Finish = tile.Part.Finish, Effects = [.. tile.Part.Effects.Where(effect => effect.Triangle is null && (effect.Bone is null || Bones.Any(bone => bone.Id == effect.Bone)))], HidesBody = tile.Part.HidesBody && part.IsAddition };
                        kit = kit.WithPart(part);
                    }
                    if ((check?.OpenPoints ?? tile.OpenPoints) is > 0 and var open)
                        problems.Add($"{part.Name}: brzeg części nie domyka się w {ResourceText.Count(open, "punkcie", "punktach", "punktach")}.");
                    added.Add(part);
                    Change(kit);
                }
                catch (Exception e) when (IsDiskProblem(e))
                {
                    problems.Add($"{tile.Part.Name}: {e.Message}");
                }
        }
        finally
        {
            EndAdding(workshop, added, problems);
        }
    }

    /// <summary>Pokazuje listę z nowymi częściami i opowiada, co się udało.</summary>
    private void EndAdding(IModelWorkshop workshop, List<KitPart> added, List<string> problems)
    {
        (_isAdding, Result) = (false, "");
        if (_workshop == workshop)
            ShowAdded(added, problems);
        Refresh();
    }

    private void Fail(string text)
    {
        (Result, HasFailed) = (text, true);
        Refresh();
    }

    private static bool IsDiskProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;

    private void Refresh()
    {
        ForgetMarks();
        FindColors();
        FindMaterial();
        FindEffects();
        FindSharers();
        FindPartShape();
        FindDecals();
        FindSounds();
        PropertyChanged?.Invoke(this, new(null));
        ShowMap();
        ShowComparison();
        foreach (var row in ToolRows)
            row.Refresh();
        PullRow.Refresh();
        foreach (var row in FinishRows.Concat(ProportionRows).Concat(EffectRows).Concat(SpotRows).Concat(ToolTuneRows).Concat(BrushRows).Concat(DecalRows).Concat([SpeedRow, VolumeRow, MapRow]))
            row.Refresh();
    }
}

/// <summary>Nazwa i wartość w opisie.</summary>
internal sealed record PropertyText(string Name, string Value);
