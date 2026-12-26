using System.IO;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Jednostka poza bitwą: na mapie przygody i na ikonie.</summary>
internal sealed partial class ModelKitModel
{
    /// <summary>Od tylu trójkątów program uprzedza, że mapa może zwolnić. Modele z gry mają na mapie poniżej tysiąca.</summary>
    private const int HeavyModel = 20_000;

    /// <summary>Mniejszej różnicy wielkości na mapie nie widać.</summary>
    private const float SameSize = 0.1f;

    private const int IconSize = 128;

    private KitUnits _units = KitUnits.None;

    // Mapa przygody

    public bool HasMap => IsReady && _units.Maps.Any(map => map.Fit == KitMapFit.Fits);

    /// <summary>Nowy wygląd dostaje też jednostka na mapie przygody.</summary>
    public bool IsOnMap
    {
        get => HasMap && _kit!.IsOnMap;
        set
        {
            if (!HasMap || value == _kit!.IsOnMap)
                return;
            EndPlacing();
            Change(_kit with { IsOnMap = value });
            Refresh();
        }
    }

    public string MapNote => !IsReady || _library is not { HasLinks: true } ? ""
        : HasMap ? _kit!.IsOnMap ? "Gra ma na mapie osobny, prostszy model. Po zapisie będzie tam ten sam co w bitwie. Animacje zostają z mapy." : "Na mapie zostanie prostszy model z gry."
        : _units.Maps.Count == 0 ? "Żadna jednostka z mapy nie używa tego modelu."
        : _units.Maps.Any(map => map.Fit == KitMapFit.OtherBones) ? "Na mapie jednostka zostanie taka jak w grze, bo jej model ma tam inny szkielet."
        : "Mapa pokazuje ten sam model co bitwa, więc zmieni się razem z nią.";

    public string MapWarning => string.Join(' ', (string[])
    [
        .. !IsOnMap || _view is not { Triangles: > HeavyModel } view ? [] : (string[])[$"Ten model ma {view.Triangles:N0} trójkątów, a mapa rysuje go osobno dla każdej grupy. Gdy gra na mapie zwolni, wyłącz tę opcję."],
        .. !IsOnMap || _units.Maps.FirstOrDefault(map => map.Fit == KitMapFit.Fits && Math.Abs(map.Scale - 1) > SameSize) is not { } map ? []
            : (string[])[$"Na mapie jednostka będzie {(map.Scale > 1 ? "większa" : "mniejsza")} niż w grze o około {Math.Abs(map.Scale - 1) * 100:0}%."],
    ]);

    // Ikona

    private bool _isIconing, _isDrawingIcon, _isIconOutdated;
    private IconKey? _drawnIcon; // Null, gdy nie ma nowej ikony.
    private (IconKey Key, KitView View)? _iconModel;
    private (KitMove Move, AnimationContent Content)? _iconClip;
    private ModelPose? _iconPose;
    private (string? Clip, float Time, KitLoan? Loan) _iconMoment; // Chwila, w której odtwarzacz był przy ostatniej zmianie ujęcia.

    public bool HasIcon => IsReady && _units.Icons.Count > 0 && Renderer is not null;
    public BitmapSource? GameIcon { get; private set; }
    public BitmapSource? NewIcon { get; private set; }
    public bool HasNewIcon => HasIcon && _kit!.Look.Icon is not null;
    public string IconProblem { get; private set; } = "";

    /// <summary>Widać ramkę, a to, co w niej jest, trafia na ikonę.</summary>
    public bool IsIconing
    {
        get => _isIconing && HasNewIcon && IsCompose && Spread == 0;
        set
        {
            if (value == IsIconing || value && !HasIcon)
                return;
            EndPlacing();
            if (value)
            {
                // Zatrzymanie odtwarzacza nie może zmienić ujęcia, które już jest.
                Player.Pause();
                Spread = 0;
                _iconMoment = FindMoment();
                if (_kit!.Look.Icon is null)
                {
                    _iconPose = Player.Pose;
                    SetLook(_kit.Look with { Icon = KitIcon.Create(FindPortrait()) with { Clip = _iconMoment.Clip, Time = _iconMoment.Time, Loan = _iconMoment.Loan } });
                }
            }
            _isIconing = value;
            Refresh();
        }
    }

    /// <summary>Kamera z ramki albo null, gdy ramki nie ma.</summary>
    public SceneCamera? IconCamera
    {
        get => IsIconing ? _kit!.Look.Icon!.Camera : null;
        set
        {
            if (IsIconing && value is not null)
                PutIcon(_kit!.Look.Icon!.With(value));
        }
    }

    /// <summary>Ustawia w ramce głowę i ramiona.</summary>
    public void ShowHead()
    {
        if (IsIconing)
            PutIcon(_kit!.Look.Icon!.With(FindPortrait()));
    }

    public void ResetIcon()
    {
        if (HasNewIcon)
            SetLook(_kit!.Look with { Icon = null });
    }

    private SceneCamera FindPortrait()
    {
        var view = _view!;
        return (_workshop!.FindPortrait(view, Pose) ?? new((view.Model.Min + view.Model.Max) / 2, System.Numerics.Vector3.Distance(view.Model.Min, view.Model.Max))).Camera;
    }

    /// <summary>Krok zmiany, która jeszcze trwa, tak samo jak przy położeniu części.</summary>
    private void PutIcon(KitIcon icon)
    {
        if (icon == _kit!.Look.Icon)
            return;
        _placeStart ??= KitWork.Read(_kit);
        Change(_kit with { Look = _kit.Look with { Icon = icon } });
        ShowIcon();
        PropertyChanged?.Invoke(this, new(nameof(IconCamera)));
        _placing.Stop();
        _placing.Start();
    }

    private (string? Clip, float Time, KitLoan? Loan) FindMoment() => Player.Selected?.Animation is { } animation ? (animation.Key, Player.Time, _kit!.Look.FindMove(animation.Key).Loan) : (null, 0, null);

    /// <summary>Ikona pokazuje chwilę, w której zatrzymano animację.</summary>
    private void FollowPlayer()
    {
        // Przy wymianie listy odtwarzacz przez chwilę nie ma wybranej animacji.
        if (!IsIconing || Player.IsPlaying || Player.Selected is null || FindMoment() is var moment && moment == _iconMoment)
            return;
        _iconMoment = moment;
        PutIcon(_kit!.Look.Icon! with { Clip = moment.Clip, Time = moment.Time, Loan = moment.Loan });
    }

    private async void FindUnits()
    {
        if (_workshop is not { } workshop)
            return;
        var units = await Task.Run(workshop.FindUnits);
        if (_workshop != workshop)
            return;
        _units = units;
        GameIcon = units.Icons.MaxBy(icon => icon.Image.Width) is { } icon ? ContentPreview.CreateImage(icon.Image, hasAlpha: true) : null;
        ShowIcon();
        Refresh();
    }

    /// <summary>Rysuje ikonę w tle. Gdy w tym czasie zmieni się ujęcie albo wygląd, robi to jeszcze raz.</summary>
    private async void ShowIcon()
    {
        _isIconOutdated = true;
        if (_isDrawingIcon)
            return;
        _isDrawingIcon = true;
        try
        {
            while (_isIconOutdated && _workshop is { } workshop && _kit is { } kit)
            {
                _isIconOutdated = false;
                var key = HasNewIcon ? IconKey.Create(workshop, kit) : null;
                if (key == _drawnIcon)
                    continue;
                (BitmapSource? image, ModelPose? pose, var problem) = (null, null, "");
                if (key is not null)
                    try
                    {
                        (image, pose) = await Task.Run(() =>
                        {
                            var (view, still) = PrepareIcon(workshop, kit);
                            return (ContentPreview.CreateImage(IconPainter.Paint(Renderer!, view.Model, still, kit.Look.Icon!.Camera, IconSize), hasAlpha: true), still);
                        });
                    }
                    catch (Exception e) when (IsDiskProblem(e) || e is RenderException)
                    {
                        problem = e.Message;
                    }
                    catch (ObjectDisposedException)
                    {
                        return; // Program się zamyka.
                    }
                if (workshop != _workshop)
                    continue;
                (NewIcon, _iconPose, IconProblem, _drawnIcon) = (image, pose, problem, key);
                PropertyChanged?.Invoke(this, new(nameof(NewIcon)));
                PropertyChanged?.Invoke(this, new(nameof(IconProblem)));
                PropertyChanged?.Invoke(this, new(nameof(Pose)));
            }
        }
        finally
        {
            _isDrawingIcon = false;
        }
    }

    /// <summary>Model i poza na ikonę. Działa poza wątkiem okna, zawsze tylko raz naraz.</summary>
    private (KitView View, ModelPose? Pose) PrepareIcon(IModelWorkshop workshop, ModelKit kit)
    {
        // Ruch kamery nie zmienia modelu, a gęsty składa się długo.
        var key = IconKey.Create(workshop, kit with { Look = kit.Look with { Icon = null } });
        if (_iconModel is not { } known || known.Key != key)
            _iconModel = known = (key, workshop.Show(kit, kit.Look));
        var icon = kit.Look.Icon!;
        if (icon.Clip is null || _animations.FirstOrDefault(animation => animation.Key == icon.Clip) is not { } animation)
            return (known.View, null);
        var move = new KitMove(icon.Clip) { Loan = icon.Loan };
        if (_iconClip is not { } clip || clip.Move != move)
            _iconClip = clip = (move, workshop.ShowMove(kit, new KitLook().WithMove(move), animation));
        return (known.View, _session.Animator?.GetPose(known.View.Model, clip.Content, icon.Time));
    }

    /// <summary>Rysuje ikonę do zapisania, w każdej wielkości, którą ma gra.</summary>
    private Func<int, TextureImage>? CreateIconPainter(IModelWorkshop workshop, ModelKit kit)
    {
        if (kit.Look.Icon is not { } icon || !HasIcon)
            return null;
        var (view, pose) = PrepareIcon(workshop, kit);
        return size => IconPainter.Paint(Renderer!, view.Model, pose, icon.Camera, size);
    }

    /// <summary>Co jeszcze poza modelem trafiło do moda.</summary>
    private string DescribeSaved(ModelImport import)
    {
        var (isOnMap, hasIcon) = (_units.Maps.Any(map => import.Files.ContainsKey(map.File.Path)), _units.Icons.Any(icon => import.Files.ContainsKey(icon.File.Path)));
        return isOnMap && hasIcon ? "\nTen sam wygląd jest na mapie przygody, a jednostka ma nową ikonę." : isOnMap ? "\nTen sam wygląd jest też na mapie przygody." : hasIcon ? "\nJednostka ma nową ikonę." : "";
    }

    /// <summary>Od czego zależy obrazek. Listy i cięcie porównuje się po tym, czy to te same obiekty, bo każda zmiana tworzy nowe.</summary>
    private sealed record IconKey(IModelWorkshop Workshop, KitLook Look, IReadOnlyList<KitPart> Parts, byte[] Cut)
    {
        public static IconKey Create(IModelWorkshop workshop, ModelKit kit) => new(workshop, kit.Look, kit.Parts, kit.Cut);
    }
}
