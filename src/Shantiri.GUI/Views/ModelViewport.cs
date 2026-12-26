using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Strona, z której widać model.</summary>
public enum ModelSide
{
    Front,
    Side,
    Top,
}

/// <summary>
/// Podgląd modelu albo sceny. Lewy przycisk myszy obraca, prawy przesuwa, kółko zbliża, a dwuklik wraca do początku.
/// To samo robią strzałki, strzałki z klawiszem Shift, plus i minus oraz Home. Pojedynczy model widać z przodu, z boku i z góry po klawiszach 1, 3 i 7
/// z klawiatury numerycznej. Kliknięcie bez ruchu myszy wskazuje obiekt sceny.
/// Gdy scena ma nagrany przejazd kamery, obraz idzie za nim, a pierwszy ruch myszy albo klawisza zatrzymuje kamerę w tym miejscu i oddaje sterowanie.
/// Rysuje tylko wtedy, gdy coś się zmieni, na przykład poza, i poza wątkiem okna. Bez animacji sam odmierza czas ruchomym materiałom.
/// </summary>
public sealed class ModelViewport : FrameworkElement
{
    // H5-Render: docs/pseudocode/camera.md. Kąt 35 stopni gra daje kamerom modeli i scen.
    private const float FieldOfView = 35;
    private const float StartYaw = 30, StartPitch = -15;
    private const float DegreesPerPixel = 0.5f, KeyStep = 10, ZoomStep = 1.15f;
    private const float MaxPitch = 89, MaxZoom = 40, MinZoom = 0.2f;

    // Z daleka widać całą mapę, nawet największą.
    private const float MinMapZoom = 0.04f;

    public static readonly DependencyProperty RendererProperty = Register<IModelRenderer>(nameof(Renderer), view => view.Redraw());
    public static readonly DependencyProperty LightProperty = Register<SceneLight>(nameof(Light), view => view.Redraw());
    public static readonly DependencyProperty ModelProperty = Register<ModelContent>(nameof(Model), view => view.ShowModel());
    public static readonly DependencyProperty PoseProperty = Register<ModelPose>(nameof(Pose), view => { view.UpdateTicking(); view.Redraw(); });
    public static readonly DependencyProperty BackgroundProperty = Register<SolidColorBrush>(nameof(Background), view => view.Redraw());
    public static readonly DependencyProperty FollowsCameraProperty = DependencyProperty.Register(nameof(FollowsCamera), typeof(bool), typeof(ModelViewport),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (sender, _) => ((ModelViewport)sender).Redraw()));
    public static readonly DependencyProperty SharpTexturesProperty = DependencyProperty.Register(nameof(SharpTextures), typeof(bool), typeof(ModelViewport),
        new((sender, _) => ((ModelViewport)sender).Redraw()));
    public static readonly DependencyProperty ShowsOutlinesProperty = DependencyProperty.Register(nameof(ShowsOutlines), typeof(bool), typeof(ModelViewport),
        new((sender, _) => ((ModelViewport)sender).Redraw()));
    public static readonly DependencyProperty IsGhostTurnProperty = DependencyProperty.Register(nameof(IsGhostTurn), typeof(bool), typeof(ModelViewport),
        new((sender, _) => ((ModelViewport)sender).Redraw()));
    public static readonly DependencyProperty ChosenProperty = Register<SceneObject>(nameof(Chosen), view => view.Redraw());
    public static readonly DependencyProperty ChosenMeshProperty = Register<string>(nameof(ChosenMesh), view => view.Redraw());
    public static readonly DependencyProperty IsPaintingProperty = DependencyProperty.Register(nameof(IsPainting), typeof(bool), typeof(ModelViewport),
        new((sender, e) => ((ModelViewport)sender).Cursor = (bool)e.NewValue ? Cursors.Pen : Cursors.SizeAll));
    public static readonly DependencyProperty SubjectProperty = Register<string>(nameof(Subject), _ => { });
    public static readonly DependencyProperty ReachProperty = DependencyProperty.Register(nameof(Reach), typeof(float), typeof(ModelViewport));
    public static readonly DependencyProperty PlacedProperty = Register<PlaceTarget>(nameof(Placed), view =>
    {
        if (view._handle is null)
            view._hover = null;
        view.InvalidateVisual();
    });
    public static readonly DependencyProperty FramedProperty = DependencyProperty.Register(nameof(Framed), typeof(SceneCamera), typeof(ModelViewport),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (sender, e) => ((ModelViewport)sender).UseFrame((SceneCamera?)e.OldValue, (SceneCamera?)e.NewValue)));
    public static readonly DependencyProperty BonesProperty = Register<IReadOnlyList<BonePoint>>(nameof(Bones), view => view.InvalidateVisual());
    public static readonly DependencyProperty OptionsProperty = DependencyProperty.Register(nameof(Options), typeof(PreviewOptions), typeof(ModelViewport),
        new((sender, e) => ((ModelViewport)sender).UseOptions((PreviewOptions?)e.OldValue, (PreviewOptions?)e.NewValue)));
    private static readonly DependencyPropertyKey HasModelKey = DependencyProperty.RegisterReadOnly(nameof(HasModel), typeof(bool), typeof(ModelViewport), new(false));
    private static readonly DependencyPropertyKey HasSidesKey = DependencyProperty.RegisterReadOnly(nameof(HasSides), typeof(bool), typeof(ModelViewport), new(false));
    private static readonly DependencyPropertyKey HasSkeletonKey = DependencyProperty.RegisterReadOnly(nameof(HasSkeleton), typeof(bool), typeof(ModelViewport), new(false));
    private static readonly DependencyPropertyKey BattleTextKey = DependencyProperty.RegisterReadOnly(nameof(BattleText), typeof(string), typeof(ModelViewport), new(""));
    public static readonly DependencyProperty BattleTextProperty = BattleTextKey.DependencyProperty;
    public static readonly DependencyProperty ShowsBattleProperty = DependencyProperty.Register(nameof(ShowsBattle), typeof(bool), typeof(ModelViewport),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (sender, e) => ((ModelViewport)sender).UseBattle((bool)e.NewValue)));
    public static readonly DependencyProperty LeaderProperty = DependencyProperty.Register(nameof(Leader), typeof(ModelViewport), typeof(ModelViewport),
        new((sender, e) => ((ModelViewport)sender).FollowLeader((ModelViewport?)e.OldValue, (ModelViewport?)e.NewValue)));
    public static readonly DependencyProperty HasModelProperty = HasModelKey.DependencyProperty, HasSkeletonProperty = HasSkeletonKey.DependencyProperty,
        HasSidesProperty = HasSidesKey.DependencyProperty;
    public static readonly DependencyProperty ChosenBoneProperty = DependencyProperty.Register(nameof(ChosenBone), typeof(int?), typeof(ModelViewport),
        new((sender, _) => ((ModelViewport)sender).InvalidateVisual()));
    private static readonly DependencyPropertyKey ProblemKey = DependencyProperty.RegisterReadOnly(
        nameof(Problem), typeof(string), typeof(ModelViewport), new(""));
    public static readonly DependencyProperty ProblemProperty = ProblemKey.DependencyProperty;

    private float _yaw = StartYaw, _pitch = StartPitch, _zoom = 1;
    private Vector3 _target;
    private (Vector3 Target, float Yaw, float Pitch, float Zoom)? _outside; // Widok sprzed ujęcia w ramce.
    private (Vector3 Target, float Yaw, float Pitch)? _free; // Widok sprzed kamery bitwy.
    private float _battleDistance;
    private SceneCamera? _camera; // Kamera z ostatniego rysowania.
    private float _reach;
    private float _radius; // Połowa wielkości modelu, dla której jest obecne zbliżenie.
    private float _floor; // Obrót i zbliżanie nie schodzą kamerą sceny niżej, bo pod gruntem nic nie widać.
    private Point _mouse, _pressed;
    private bool _isClick, _isStroke, _isFinding;
    private Point? _brush; // Najnowsze miejsce pędzla, którego model jeszcze nie sprawdził.
    private PlaceGizmo? _gizmo; // Uchwyty z ostatniego rysowania. Pociągnięcie liczy się od tych, które złapano.
    private (PlaceGizmo Gizmo, int Axis)? _handle;
    private int? _hover;
    private BoneOverlay? _bones;
    private int? _hoverBone, _pressedBone;
    private (ModelContent Model, IReadOnlyList<BonePoint> Bones)? _ownBones; // Szkielet, który podgląd odczytał sam.
    private string? _ownBone; // Zaznaczona w nim kość.
    private WriteableBitmap? _image;
    private string? _shownSubject;
    private bool _isDrawing, _isOutdated, _isTicking;
    private long _start;

    public ModelViewport()
    {
        (Focusable, ClipToBounds, Cursor) = (true, true, Cursors.SizeAll);
        SizeChanged += (_, _) => Redraw();
        IsVisibleChanged += (_, _) =>
        {
            UpdateTicking();
            Redraw();
        };
    }

    public IModelRenderer? Renderer { get => (IModelRenderer?)GetValue(RendererProperty); set => SetValue(RendererProperty, value); }
    public SceneLight? Light { get => (SceneLight?)GetValue(LightProperty); set => SetValue(LightProperty, value); }
    public ModelContent? Model { get => (ModelContent?)GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public ModelPose? Pose { get => (ModelPose?)GetValue(PoseProperty); set => SetValue(PoseProperty, value); }
    public SolidColorBrush? Background { get => (SolidColorBrush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    /// <summary>Czy tekstury widziane pod kątem mają być ostrzejsze niż w grze.</summary>
    public bool SharpTextures { get => (bool)GetValue(SharpTexturesProperty); set => SetValue(SharpTexturesProperty, value); }

    /// <summary>Czy obiekty mają obrys.</summary>
    public bool ShowsOutlines { get => (bool)GetValue(ShowsOutlinesProperty); set => SetValue(ShowsOutlinesProperty, value); }

    /// <summary>Obiekt sceny z obrysem albo null.</summary>
    public SceneObject? Chosen { get => (SceneObject?)GetValue(ChosenProperty); set => SetValue(ChosenProperty, value); }

    /// <summary>Nazwa siatki modelu z obrysem albo null.</summary>
    public string? ChosenMesh { get => (string?)GetValue(ChosenMeshProperty); set => SetValue(ChosenMeshProperty, value); }

    /// <summary>Lewy przycisk myszy maluje po modelu. Obraca wtedy prawy, a przesuwa środkowy.</summary>
    public bool IsPainting { get => (bool)GetValue(IsPaintingProperty); set => SetValue(IsPaintingProperty, value); }

    /// <summary>Część, przy której widać uchwyty do ustawiania, albo null. Poza uchwytami mysz działa tak jak zawsze.</summary>
    public PlaceTarget? Placed { get => (PlaceTarget?)GetValue(PlacedProperty); set => SetValue(PlacedProperty, value); }

    /// <summary>
    /// Kamera obrazka, który powstaje z kwadratowej ramki na środku podglądu, albo null, gdy ramki nie ma. Ruch myszy zmienia tę kamerę, a po
    /// zdjęciu ramki wraca wcześniejszy widok. Działa tylko z pojedynczym modelem.
    /// </summary>
    public SceneCamera? Framed { get => (SceneCamera?)GetValue(FramedProperty); set => SetValue(FramedProperty, value); }

    /// <summary>Powierzchnia, siatka i szkielet, wspólne dla wszystkich podglądów.</summary>
    public PreviewOptions? Options { get => (PreviewOptions?)GetValue(OptionsProperty); set => SetValue(OptionsProperty, value); }

    /// <summary>Czy podgląd ma co pokazać.</summary>
    public bool HasModel => (bool)GetValue(HasModelProperty);

    /// <summary>Czy to pojedynczy model, który można obejrzeć z przodu, z boku i z góry. Scena ma własną kamerę.</summary>
    public bool HasSides => (bool)GetValue(HasSidesProperty);

    /// <summary>
    /// Kamera bitwy: odległość, kąty i wielkość modelu takie jak w grze na pełnym ekranie. Mysz obraca, pochyla i zbliża ją tylko w tych granicach
    /// co w grze, a po wyłączeniu wraca wcześniejszy widok. Działa tylko z pojedynczym modelem.
    /// </summary>
    public bool ShowsBattle { get => (bool)GetValue(ShowsBattleProperty); set => SetValue(ShowsBattleProperty, value); }

    /// <summary>Odległość kamery bitwy. Puste, gdy kamera jest zwykła.</summary>
    public string BattleText => (string)GetValue(BattleTextProperty);

    /// <summary>Podgląd, za którego kamerą idzie ten. Ruchy myszy i klawiszy też trafiają do niego. Oba powinny mieć tę samą wielkość.</summary>
    public ModelViewport? Leader { get => (ModelViewport?)GetValue(LeaderProperty); set => SetValue(LeaderProperty, value); }

    /// <summary>Czy to pojedynczy model, który ma kości.</summary>
    public bool HasSkeleton => (bool)GetValue(HasSkeletonProperty);

    /// <summary>
    /// Kości, które opisał właściciel podglądu, albo null. Bez nich podgląd pokazuje na życzenie szkielet samego modelu.
    /// Kolejność jest taka jak w szkielecie.
    /// </summary>
    public IReadOnlyList<BonePoint>? Bones { get => (IReadOnlyList<BonePoint>?)GetValue(BonesProperty); set => SetValue(BonesProperty, value); }

    /// <summary>Numer zaznaczonej kości albo null.</summary>
    public int? ChosenBone { get => (int?)GetValue(ChosenBoneProperty); set => SetValue(ChosenBoneProperty, value); }

    /// <summary>
    /// Co przedstawia model. Gdy nowy model przedstawia to samo co poprzedni, na przykład po zmianie w edytorze, kamera zostaje na miejscu.
    /// Bez tej wartości każdy nowy model ustawia kamerę od nowa. W XAML musi być przed modelem.
    /// </summary>
    public string? Subject { get => (string?)GetValue(SubjectProperty); set => SetValue(SubjectProperty, value); }

    /// <summary>
    /// Najmniejszy promień wokół środka modelu, który obejmuje początkowa kamera. Późniejsza zmiana nie rusza kamery. W XAML musi być przed modelem.
    /// </summary>
    public float Reach { get => (float)GetValue(ReachProperty); set => SetValue(ReachProperty, value); }

    /// <summary>Kamera pokazuje coś innego niż przed chwilą.</summary>
    private event Action? CameraMoved;

    /// <summary>Kliknięto scenę. Obiekt jest pusty, gdy w tym miejscu żadnego nie ma.</summary>
    public event Action<SceneObject?>? Picked;

    /// <summary>Mysz bez wciśniętego przycisku wskazuje inne miejsce. Promień jest pusty, gdy wyszła poza podgląd.</summary>
    public event Action<SceneRay?>? Pointed;

    /// <summary>Kliknięto podgląd. Podaje promień, który przechodzi przez to miejsce.</summary>
    public event Action<SceneRay>? RayPicked;

    /// <summary>Kliknięto pojedynczy model albo pędzel przeszedł po nim. Podaje ten model i miejsce na nim.</summary>
    public event Action<ModelContent, ModelHit>? PartPicked;

    /// <summary>Kliknięto kość. Podaje jej numer.</summary>
    public event Action<int>? BonePicked;

    /// <summary>Puszczono przycisk, który malował albo ciągnął uchwyt.</summary>
    public event Action? Painted;

    /// <summary>Uchwyt przeciągnięto dalej. Zmiana liczy się od miejsca, w którym go złapano.</summary>
    public event Action<PlaceDrag>? PlaceDragged;

    /// <summary>Czy obraz ma barwy z tury ducha.</summary>
    public bool IsGhostTurn { get => (bool)GetValue(IsGhostTurnProperty); set => SetValue(IsGhostTurnProperty, value); }

    /// <summary>Czy obraz idzie za kamerą nagraną w grze. Bez przejazdu kamery nic nie zmienia.</summary>
    public bool FollowsCamera { get => (bool)GetValue(FollowsCameraProperty); set => SetValue(FollowsCameraProperty, value); }

    /// <summary>Dlaczego nie udało się narysować modelu. Puste, gdy wszystko działa.</summary>
    public string Problem => (string)GetValue(ProblemProperty);

    /// <summary>Kamera, z której widać teraz scenę.</summary>
    public SceneCamera Camera => FindCamera();

    /// <summary>Czy widać narysowany model.</summary>
    public bool HasImage => _image is not null;

    private void UseOptions(PreviewOptions? old, PreviewOptions? options)
    {
        // Opcje żyją tak długo jak program, a podgląd znika razem z kartą, więc nie mogą go trzymać.
        if (old is not null)
            PropertyChangedEventManager.RemoveHandler(old, ChangeOptions, "");
        if (options is not null)
            PropertyChangedEventManager.AddHandler(options, ChangeOptions, "");
        Redraw();
    }

    private void ChangeOptions(object? sender, PropertyChangedEventArgs e)
    {
        if (Options is not { ShowsBones: true })
            (_ownBone, _hoverBone) = (null, null);
        Redraw();
        InvalidateVisual();
    }

    /// <summary>Kości do pokazania teraz: opisane przez właściciela albo odczytane z modelu.</summary>
    private IReadOnlyList<BonePoint>? FindBones(ModelContent model)
    {
        if (Bones is { } described)
            return described;
        if (Options is not { ShowsBones: true } || model.Skeleton is not { } skeleton)
            return null;
        if (_ownBones is { } known && known.Model == model)
            return known.Bones;
        IReadOnlyList<BonePoint> bones = [];
        try
        {
            var found = ModelBones.Find(skeleton, model.Parts.Select(part => part.Mesh));
            bones = [.. found.Select((bone, number) => new BonePoint(ModelBones.Describe(found, number), bone.Parent, bone.Place, bone.IsFree, IsUsed: false))];
        }
        catch (InvalidDataException)
        {
            // Model z kością o skali zero widać dalej, tylko bez szkieletu.
        }
        _ownBones = (model, bones);
        return bones;
    }

    private void ShowModel()
    {
        SetValue(HasModelKey, Model is not null);
        SetValue(HasSidesKey, Model is { Scene: null });
        SetValue(HasSkeletonKey, Model is { Scene: null, Skeleton.Bones.Count: > 0 });
        UpdateTicking();
        ShowBattleText();
        if (Leader is not null)
        {
            Redraw(); // Kamera należy do tamtego podglądu.
            return;
        }
        // Bez modelu kamera czeka. Po zapisie ten sam obiekt znika na chwilę i wraca, a widok ma zostać.
        if (Model is null || Subject is not null && Subject == _shownSubject)
        {
            // Odległość kamery wynika z wielkości modelu, a odsunięta broń ją zmienia. Obraz nie może wtedy uciekać spod uchwytu.
            if (Model is { Scene: null } changed && FindRadius(changed) is var radius && _radius > 0 && _radius != radius)
                (_zoom, _radius) = (Math.Clamp(_zoom * radius / _radius, MinZoom, MaxZoom), radius);
            Redraw();
            return;
        }
        _shownSubject = Subject;
        ResetCamera();
        _radius = Model.Scene is null ? FindRadius(Model) : 0;
        SetCurrentValue(FollowsCameraProperty, true);
    }

    public void ResetCamera()
    {
        if (Leader is { } leader)
        {
            leader.ResetCamera();
            return;
        }
        if (Model is not { } model)
            return;
        _free = null;
        SetCurrentValue(FollowsCameraProperty, false);
        if (model.Scene is { } scene)
            Place(scene.Camera);
        else
            Place(new((model.Min + model.Max) / 2, 0, StartYaw, StartPitch, FieldOfView));
        MoveFrame(FindWholeDistance());
        if (ShowsBattle)
            StartBattle();
        ShowBattleText();
        Redraw();
    }

    private void UseBattle(bool isOn)
    {
        if (isOn)
            StartBattle();
        else if (_free is { } free)
        {
            ((_target, _yaw, _pitch), _free) = (free, null);
            Redraw();
        }
        ShowBattleText();
    }

    /// <summary>Ustawia kamerę tak, jak na początku walki, z modelem na środku pola.</summary>
    private void StartBattle()
    {
        if (Model is not { Scene: null } model)
            return;
        SetCurrentValue(FramedProperty, null); // Ikona ma własną kamerę.
        _free = (_target, _yaw, _pitch);
        (_target, _yaw, _pitch) = ((model.Min + model.Max) / 2, BattleCamera.StartYaw, BattleCamera.StartPitch);
        _battleDistance = FindBattleStart();
        ShowBattleText();
        Redraw();
    }

    // Założenie: gra działa na pełnym ekranie głównego monitora, w jego rozdzielczości.
    private static float FindBattleStart() => BattleCamera.FindStart(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

    private void ShowBattleText() => SetValue(BattleTextKey, _free is null || Model is null ? ""
        : $"Kamera bitwy, odległość {_battleDistance:0} (w grze od {BattleCamera.Nearest:0} do {FindBattleStart():0})");

    private void FollowLeader(ModelViewport? old, ModelViewport? leader)
    {
        old?.CameraMoved -= Redraw;
        leader?.CameraMoved += Redraw;
        Redraw();
    }

    /// <summary>Pokazuje model dokładnie z tej strony, a za drugim razem z przeciwnej. Zbliżenie i środek widoku zostają.</summary>
    public void LookFrom(ModelSide side)
    {
        if (Leader is { } leader)
        {
            leader.LookFrom(side);
            return;
        }
        if (!HasSides)
            return;
        SetCurrentValue(ShowsBattleProperty, false); // Kamera bitwy zawsze patrzy z ukosa.
        // Przód modelu patrzy w grze w stronę ujemnych Y.
        var (yaw, pitch) = side switch { ModelSide.Front => (0f, 0f), ModelSide.Side => (90f, 0f), _ => (0f, -MaxPitch) };
        if (_yaw == yaw && _pitch == pitch)
            (yaw, pitch) = side == ModelSide.Top ? (yaw, -pitch) : (yaw + 180, pitch);
        (_yaw, _pitch) = (yaw, pitch);
        MoveFrame();
        Redraw();
    }

    /// <summary>Przybliża część, przy której widać uchwyty.</summary>
    public void ShowPlaced()
    {
        if (_gizmo is not { } gizmo || Placed is not { } target || Model is not { Scene: null } model)
            return;
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var vertex in target.Parts.SelectMany(part => model.Parts[part].Mesh.Vertices))
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        SetCurrentValue(ShowsBattleProperty, false);
        const float space = 1.6f; // Wokół części ma być widać ciało.
        _target = gizmo.Center;
        _zoom = Math.Clamp(Math.Max(Vector3.Distance(model.Min, model.Max) / 2, _reach) / Math.Max(1e-3f, Vector3.Distance(min, max) / 2 * space), 1, MaxZoom);
        Redraw();
    }

    // Odległość wynika z modelu albo ze sceny, a tu wraca do początkowej.
    private void Place(SceneCamera camera)
    {
        (_target, _yaw, _pitch, _zoom, _reach) = (camera.Target, camera.Yaw, camera.Pitch, 1, Reach);
        if (Model?.Scene is { IsMap: true })
        {
            _floor = camera.Target.Z + 1; // Na mapie można zejść kamerą prawie do gruntu.
            return;
        }
        _floor = FindEyeHeight();
        if (Model?.Scene is { Camera: var start })
            _floor = Math.Min(_floor, start.Target.Z - start.Distance * MathF.Sin(start.Pitch * MathF.PI / 180));
    }

    private float FindEyeHeight() => _target.Z - FindDistance() * MathF.Sin(_pitch * MathF.PI / 180);

    private void KeepAboveFloor()
    {
        if (Model?.Scene is not null)
            _pitch = Math.Min(_pitch, MathF.Asin(Math.Clamp((_target.Z - _floor) / FindDistance(), -1, 1)) * 180 / MathF.PI);
    }

    /// <summary>Zostawia kamerę tam, gdzie doprowadził ją przejazd. Od tej chwili rusza nią użytkownik.</summary>
    private void TakeCamera()
    {
        if (FindFlightCamera() is { } camera)
            Place(camera);
        SetCurrentValue(FollowsCameraProperty, false);
    }

    private SceneCamera? FindFlightCamera() => FollowsCamera && Model?.Scene is not null ? Pose?.Camera : null;

    private SceneCamera FindCamera() => Leader?.FindCamera() ?? FindFlightCamera() ?? new(_target, FindDistance(), _yaw, _pitch, FindFieldOfView());

    private void UseFrame(SceneCamera? old, SceneCamera? camera)
    {
        if (camera is not null)
        {
            SetCurrentValue(ShowsBattleProperty, false);
            if (old is null)
                _outside = (_target, _yaw, _pitch, _zoom);
            (_target, _yaw, _pitch) = (camera.Target, camera.Yaw, camera.Pitch);
        }
        else if (_outside is { } outside)
        {
            (_target, _yaw, _pitch, _zoom) = outside;
            _outside = null;
        }
        Redraw();
        InvalidateVisual();
    }

    /// <summary>Oddaje właścicielowi ramki kamerę po ruchu użytkownika.</summary>
    private void MoveFrame(float? distance = null)
    {
        if (Framed is { } camera)
            SetCurrentValue(FramedProperty, camera with { Target = _target, Yaw = _yaw, Pitch = _pitch, Distance = distance ?? camera.Distance });
    }

    /// <summary>Bok ramki w pikselach. Wynika z kątów widzenia obrazka i podglądu, więc ramka pokazuje dokładnie to, co będzie na obrazku.</summary>
    private double FindFrameSize(SceneCamera framed) => ActualHeight * Math.Tan(framed.FieldOfView * Math.PI / 360) / Math.Tan(FindFieldOfView() * Math.PI / 360);

    private void DrawFrame(DrawingContext context, SceneCamera framed)
    {
        var side = FindFrameSize(framed);
        var frame = new Rect((ActualWidth - side) / 2, (ActualHeight - side) / 2, side, side);
        var around = Geometry.Combine(new RectangleGeometry(new(RenderSize)), new RectangleGeometry(frame), GeometryCombineMode.Exclude, null);
        context.PushOpacity(0.6);
        context.DrawGeometry(Background, null, around);
        context.Pop();
        context.DrawRectangle(null, new((Brush)FindResource("Accent"), 2), frame);
    }

    private float FindFieldOfView() => _free is not null ? BattleCamera.FindFieldOfView(ActualHeight, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight)
        : Model?.Scene?.Camera.FieldOfView ?? FieldOfView;

    protected override void OnRender(DrawingContext context)
    {
        // Tło jest potrzebne także po to, żeby mysz działała poza modelem.
        context.DrawRectangle(Background, null, new(RenderSize));
        if (_image is not null)
            context.DrawImage(_image, new(RenderSize));
        var bones = Model is { Scene: null } shown && _image is not null ? FindBones(shown) : null;
        _bones = bones is null ? null : new(bones, FindPose(Model!), FindCamera(), RenderSize);
        if (Framed is { } framed && _image is not null)
            DrawFrame(context, framed);
        _bones?.Draw(context, _hoverBone, Bones is not null ? ChosenBone : bones!.Index().Where(bone => bone.Item.Name == _ownBone).Select(bone => (int?)bone.Index).FirstOrDefault(), this);
        _gizmo = Placed is { } target && Model is { } model && _image is not null ? PlaceGizmo.Create(target, model, FindPose(model), FindCamera(), RenderSize) : null;
        _gizmo?.Draw(context, _handle?.Axis ?? _hover, key => (Brush)FindResource(key));
    }

    private void Hover(int? handle, int? bone)
    {
        if (handle == _hover && bone == _hoverBone)
            return;
        (_hover, _hoverBone) = (handle, bone);
        Cursor = handle is null && bone is null ? IsPainting ? Cursors.Pen : Cursors.SizeAll : Cursors.Hand;
        InvalidateVisual();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        if (e.ChangedButton == MouseButton.Left && _gizmo is { } gizmo && gizmo.Find(e.GetPosition(this)) is { } axis)
        {
            (_handle, _pressed, _isClick) = ((gizmo, axis), e.GetPosition(this), false);
            CaptureMouse();
            e.Handled = true;
            return;
        }
        if (e.ClickCount == 2 && e.ChangedButton == MouseButton.Left && !IsPainting)
            ResetCamera();
        _mouse = _pressed = e.GetPosition(this);
        _pressedBone = IsPainting ? null : _bones?.Find(_pressed);
        _isStroke = IsPainting && e.ChangedButton == MouseButton.Left;
        _isClick = !_isStroke && e.ChangedButton == MouseButton.Left && e.ClickCount == 1;
        CaptureMouse();
        if (_isStroke)
            Paint(_mouse);
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released && e.MiddleButton == MouseButtonState.Released)
            ReleaseMouseCapture();
        if (_handle is not null && e.ChangedButton == MouseButton.Left)
        {
            _handle = null;
            Painted?.Invoke();
            InvalidateVisual();
        }
        if (_isStroke && e.ChangedButton == MouseButton.Left)
        {
            _isStroke = false;
            if (!_isFinding)
                Painted?.Invoke();
        }
        if (_isClick && e.ChangedButton == MouseButton.Left)
        {
            if (_pressedBone is { } bone)
                PickBone(bone);
            else
            {
                RayPicked?.Invoke(FindRay(_pressed));
                Pick(_pressed);
            }
        }
        _isClick = false;
        e.Handled = true;
    }

    private void PickBone(int number)
    {
        if (Bones is not null)
        {
            BonePicked?.Invoke(number);
            return;
        }
        // Drugie kliknięcie tej samej kości ją odznacza.
        if (_ownBones is { } own && number < own.Bones.Count)
            _ownBone = own.Bones[number].Name == _ownBone ? null : own.Bones[number].Name;
        InvalidateVisual();
    }

    private async void Pick(Point place)
    {
        if (Model is { Scene: null })
        {
            Paint(place);
            return;
        }
        if (Model is not { Scene: { } scene } model || Renderer is not { } renderer || Picked is null)
            return;
        var (camera, pose) = (FindCamera(), Pose);
        var (point, aspect) = FindPoint(place);
        var found = await Task.Run(() => renderer.Find(scene, camera, pose, point, aspect));
        if (Model == model)
            Picked?.Invoke(found);
    }

    private SceneRay FindRay(Point place) => FindPoint(place) is var (point, aspect) ? FindCamera().GetRay(point, aspect) : default;

    private (Vector2 Point, float Aspect) FindPoint(Point place) =>
        (new((float)(2 * place.X / ActualWidth - 1), (float)(1 - 2 * place.Y / ActualHeight)), (float)(ActualWidth / ActualHeight));

    /// <summary>Szuka trójkąta pod pędzlem. Gdy mysz jest szybsza, liczy się tylko jej najnowsze miejsce.</summary>
    private async void Paint(Point place)
    {
        _brush = place;
        if (_isFinding || PartPicked is null)
            return;
        _isFinding = true;
        try
        {
            while (_brush is { } next && Model is { } model && Renderer is { } renderer)
            {
                _brush = null;
                var (camera, pose, (point, aspect)) = (FindCamera(), FindPose(model), FindPoint(next));
                var found = await Task.Run(() => renderer.Find(model, camera, pose, point, aspect));
                if (found is { } hit)
                    PartPicked?.Invoke(model, hit);
            }
        }
        finally
        {
            _isFinding = false;
        }
        if (IsPainting && !_isStroke)
            Painted?.Invoke();
    }

    // Przy zmianie modelu nowa poza przychodzi chwilę później niż sam model.
    private ModelPose? FindPose(ModelContent model) => Pose is { } pose && pose.Opacity.Length == model.Parts.Count ? pose : null;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        if (!IsMouseCaptured)
        {
            var handle = _gizmo?.Find(position);
            Hover(handle, handle is null && !IsPainting ? _bones?.Find(position) : null);
            Pointed?.Invoke(FindRay(position));
            return;
        }
        if (_handle is { } held)
        {
            _mouse = position;
            PlaceDragged?.Invoke(held.Gizmo.Drag(held.Axis, _pressed, position));
            return;
        }
        var (x, y) = ((float)(position.X - _mouse.X), (float)(position.Y - _mouse.Y));
        _mouse = position;
        if (x == 0 && y == 0)
            return; // Samo kliknięcie nie zatrzymuje przejazdu kamery.
        // Drobne drgnięcie ręki to jeszcze nie ruch kamery.
        if (_isClick && Math.Abs(position.X - _pressed.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(position.Y - _pressed.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        _isClick = false;
        if (_isStroke)
            Paint(position);
        else if ((IsPainting ? e.MiddleButton : e.RightButton) == MouseButtonState.Pressed)
            Move(x, y);
        else if ((IsPainting ? e.RightButton : e.LeftButton) == MouseButtonState.Pressed)
            Turn(-x * DegreesPerPixel, -y * DegreesPerPixel);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Pointed?.Invoke(null);
        if (_handle is null)
            Hover(null, null);
    }

    /// <summary>Inne okno może zabrać mysz w połowie ruchu.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_handle is null)
            return;
        _handle = null;
        Painted?.Invoke();
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Zoom(e.Delta / 120f);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var moves = Keyboard.Modifiers == ModifierKeys.Shift;
        var (x, y) = e.Key switch
        {
            Key.Left => (-KeyStep, 0f),
            Key.Right => (KeyStep, 0f),
            Key.Up => (0f, -KeyStep),
            Key.Down => (0f, KeyStep),
            _ => (0f, 0f),
        };
        if (x != 0 || y != 0)
        {
            if (moves)
                Move(x, y);
            else
                Turn(-x, -y);
        }
        else if (e.Key is Key.Add or Key.OemPlus)
            Zoom(1);
        else if (e.Key is Key.Subtract or Key.OemMinus)
            Zoom(-1);
        else if (e.Key == Key.Home)
            ResetCamera();
        else if (HasSides && e.Key is Key.NumPad1 or Key.NumPad3 or Key.NumPad7)
            LookFrom(e.Key switch { Key.NumPad1 => ModelSide.Front, Key.NumPad3 => ModelSide.Side, _ => ModelSide.Top });
        else
            return;
        e.Handled = true;
    }

    private void Turn(float yaw, float pitch)
    {
        if (Leader is { } leader)
        {
            leader.Turn(yaw, pitch);
            return;
        }
        TakeCamera();
        _yaw = (_yaw + yaw) % 360;
        // Obrót jest wolny, bo jednostka może w walce stać w każdą stronę.
        _pitch = _free is null ? Math.Clamp(_pitch + pitch, -MaxPitch, MaxPitch) : Math.Clamp(_pitch + pitch, BattleCamera.SteepestPitch, BattleCamera.FlattestPitch);
        KeepAboveFloor();
        MoveFrame();
        Redraw();
    }

    /// <summary>Przesuwa model o tyle pikseli, w płaszczyźnie obrazu.</summary>
    private void Move(float x, float y)
    {
        if (Leader is { } leader)
        {
            leader.Move(x, y);
            return;
        }
        if (ActualHeight < 1)
            return;
        TakeCamera();
        var unitsPerPixel = 2 * FindDistance() * MathF.Tan(FindFieldOfView() * MathF.PI / 360) / (float)ActualHeight;
        var (yawSin, yawCos) = MathF.SinCos(_yaw * MathF.PI / 180);
        var (pitchSin, pitchCos) = MathF.SinCos(_pitch * MathF.PI / 180);
        var right = new Vector3(yawCos, yawSin, 0);
        if (Model is { Scene.IsMap: true, Min: var min, Max: var max })
        {
            // Kamera mapy jedzie nad gruntem, tak jak w grze, i nie wyjeżdża poza mapę.
            var ahead = new Vector3(-yawSin, yawCos, 0) / Math.Max(0.3f, MathF.Abs(pitchSin));
            _target = Vector3.Clamp(_target + (ahead * y - right * x) * unitsPerPixel, min with { Z = _target.Z }, max with { Z = _target.Z });
            Redraw();
            return;
        }
        var up = new Vector3(yawSin * pitchSin, -yawCos * pitchSin, pitchCos);
        _target += (up * y - right * x) * unitsPerPixel;
        MoveFrame();
        _floor = Math.Min(_floor, FindEyeHeight());
        Redraw();
    }

    private void Zoom(float steps)
    {
        if (Leader is { } leader)
        {
            leader.Zoom(steps);
            return;
        }
        if (_free is not null)
        {
            _battleDistance = Math.Clamp(_battleDistance / MathF.Pow(ZoomStep, steps), BattleCamera.Nearest, FindBattleStart());
            ShowBattleText();
            Redraw();
            return;
        }
        if (Framed is { } framed)
        {
            var whole = FindWholeDistance();
            MoveFrame(Math.Clamp(framed.Distance / MathF.Pow(ZoomStep, steps), whole / MaxZoom, whole / MinZoom));
            return;
        }
        TakeCamera();
        _zoom = Math.Clamp(_zoom * MathF.Pow(ZoomStep, steps), Model?.Scene is { IsMap: true } ? MinMapZoom : MinZoom, MaxZoom);
        KeepAboveFloor();
        Redraw();
    }

    /// <summary>Odległość kamery sceny albo taka, z której cały model mieści się w obrazie. Dzieli ją przybliżenie.</summary>
    private float FindDistance()
    {
        if (Model?.Scene is { } scene)
            return scene.Camera.Distance / _zoom;
        if (_free is not null && Model is { } model)
            return BattleCamera.FindDepth(_battleDistance, (model.Min.Z + model.Max.Z) / 2, _pitch);
        return Framed?.Distance ?? FindWholeDistance() / _zoom;
    }

    private float FindRadius(ModelContent model) => Math.Max(Vector3.Distance(model.Min, model.Max) / 2, Math.Max(_reach, 0.001f));

    /// <summary>Odległość, z której w obrazie mieści się cały pojedynczy model.</summary>
    private float FindWholeDistance()
    {
        var radius = Model is { } model ? FindRadius(model) : 1;
        var half = MathF.Tan(FieldOfView * MathF.PI / 360) * (float)Math.Min(1, ActualWidth / Math.Max(1, ActualHeight));
        return radius / MathF.Sin(MathF.Atan(half));
    }

    // W grze tekstury, woda i liście ruszają się także wtedy, gdy on stoi.
    private void UpdateTicking()
    {
        var ticks = IsVisible && Pose is null && Model is { HasMovingMaterials: true };
        if (ticks == _isTicking)
            return;
        _isTicking = ticks;
        _start = Stopwatch.GetTimestamp();
        if (ticks)
            CompositionTarget.Rendering += Tick;
        else
            CompositionTarget.Rendering -= Tick;
    }

    private void Tick(object? sender, EventArgs e) => Redraw();

    private async void Redraw()
    {
        if (Leader is null && FindCamera() is var camera && camera != _camera)
        {
            _camera = camera;
            CameraMoved?.Invoke();
        }
        // Podczas rysowania liczy się tylko to, że trzeba je powtórzyć z najnowszym ustawieniem.
        _isOutdated = true;
        if (_isDrawing)
            return;
        _isDrawing = true;
        try
        {
            while (_isOutdated)
            {
                // Model i jego poza przychodzą osobno, jedno zaraz po drugim. Bez tej chwili jedna klatka miałaby nowy model bez pozy.
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                _isOutdated = false;
                await DrawAsync();
            }
        }
        finally
        {
            _isDrawing = false;
        }
    }

    private async Task DrawAsync()
    {
        if (!IsVisible || ActualWidth < 1 || ActualHeight < 1)
            return;
        if (Model is not { } model || Light is not { } light || Renderer is not { } renderer)
        {
            Show(null, "");
            return;
        }

        var scale = VisualTreeHelper.GetDpi(this);
        var color = Background?.Color ?? default;
        var view = new ModelView(light, FindCamera(),
            (int)Math.Ceiling(ActualWidth * scale.DpiScaleX), (int)Math.Ceiling(ActualHeight * scale.DpiScaleY), new Vector3(color.R, color.G, color.B) / 255,
            FindPose(model),
            Pose?.Seconds ?? (_isTicking ? (float)Stopwatch.GetElapsedTime(_start).TotalSeconds : 0))
        {
            SharpTextures = SharpTextures,
            Surface = Options?.Surface ?? SurfaceView.Textured,
            ShowsEdges = Options is { ShowsEdges: true },
            EdgeColor = FindResource("Accent") is SolidColorBrush { Color: var edge } ? new Vector3(edge.R, edge.G, edge.B) / 255 : Vector3.One,
            ShowsOutlines = ShowsOutlines,
            Chosen = Chosen,
            ChosenMesh = ChosenMesh,
            IsGhostTurn = IsGhostTurn,
        };
        try
        {
            Show(await Task.Run(() => renderer.Draw(model, view)), "");
        }
        catch (RenderException e)
        {
            Show(null, e.Message);
        }
        catch (ObjectDisposedException)
        {
            // Program się zamyka.
        }
    }

    private void Show(TextureImage? image, string problem)
    {
        if (image is null)
            _image = null;
        else
        {
            if (_image is null || _image.PixelWidth != image.Width || _image.PixelHeight != image.Height)
                _image = new(image.Width, image.Height, 96, 96, PixelFormats.Bgr32, null);
            _image.WritePixels(new(0, 0, image.Width, image.Height), image.Pixels, image.Width * 4, 0);
        }
        SetValue(ProblemKey, problem);
        InvalidateVisual();
    }

    private static DependencyProperty Register<T>(string name, Action<ModelViewport> changed) => DependencyProperty.Register(
        name, typeof(T), typeof(ModelViewport), new((sender, _) => changed((ModelViewport)sender)));
}
