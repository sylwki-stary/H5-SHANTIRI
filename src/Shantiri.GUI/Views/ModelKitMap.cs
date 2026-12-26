using System.Globalization;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Jednostka na mapie przygody.</summary>
internal sealed partial class ModelKitModel
{
    /// <summary>Od tylu trójkątów program uprzedza, że mapa może zwolnić. Modele z gry mają na mapie poniżej tysiąca.</summary>
    private const int HeavyModel = 20_000;

    /// <summary>Mniejszej różnicy wielkości na mapie nie widać.</summary>
    private const float SameSize = 0.1f;

    private const int LimitStep = 100;

    // Klucz porównuje listy po tym, czy to ten sam obiekt.
    private static readonly IReadOnlyList<KitMove> NoMoves = [];

    private int? _wantedLimit; // Liczba z suwaka, który jeszcze się rusza.
    private (MapKey Key, ModelContent? Model)? _map;
    private bool _isDrawingMap, _isMapShown;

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

    /// <summary>Nowy wygląd trafi na mapę, więc można go dla niej uprościć.</summary>
    public bool HasSimple => IsReady && (IsOnMap || _units.Maps.Any(map => map is { Fit: KitMapFit.Same, CanSimplify: true }));

    /// <summary>Gęsty model trafia na mapę w uproszczonej kopii.</summary>
    public bool IsSimple
    {
        get => HasSimple && _kit!.MapLimit is not null;
        set
        {
            if (!HasSimple || value == IsSimple)
                return;
            EndPlacing();
            Change(_kit! with { MapLimit = value ? ModelKit.UsualMapLimit : null });
            Refresh();
        }
    }

    public PlaceRow MapRow { get; }

    private PlaceRow CreateMapRow() => new("Najwięcej trójkątów", null, "", ModelKit.LeastMapLimit, ModelKit.MostMapLimit, LimitStep, (ModelKit.LeastMapLimit, ModelKit.MostMapLimit),
        () => _wantedLimit ?? _kit?.MapLimit ?? ModelKit.UsualMapLimit, value =>
        {
            if (!IsSimple)
                return;
            _wantedLimit = (int)Math.Round(value / LimitStep) * LimitStep;
            MapRow!.Refresh();
            _placing.Stop();
            _placing.Start();
        });

    private void PutMapLimit()
    {
        if (_wantedLimit is not { } limit)
            return;
        _wantedLimit = null;
        if (!IsSimple || limit == _kit!.MapLimit)
            return;
        Change(_kit with { MapLimit = limit });
        Refresh();
    }

    private string LimitText => (_kit?.MapLimit ?? 0).ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>Składany model ma więcej trójkątów, niż ma trafić na mapę.</summary>
    private bool IsTooDense => IsSimple && _view is { } view && view.Triangles > _kit!.MapLimit;

    public string MapNote => !IsReady || _library is not { HasLinks: true } ? ""
        : HasMap ? !_kit!.IsOnMap ? "Na mapie zostanie prostszy model z gry."
            : IsTooDense ? $"Gra ma na mapie osobny, prostszy model. Po zapisie będzie tam ten sam wygląd co w bitwie, uproszczony do {LimitText} trójkątów. Animacje zostają z mapy."
            : "Gra ma na mapie osobny, prostszy model. Po zapisie będzie tam ten sam co w bitwie. Animacje zostają z mapy."
        : _units.Maps.Count == 0 ? "Żadna jednostka z mapy nie używa tego modelu."
        : _units.Maps.Any(map => map.Fit == KitMapFit.OtherBones) ? "Na mapie jednostka zostanie taka jak w grze, bo jej model ma tam inny szkielet."
        : IsTooDense ? $"Mapa pokazuje ten sam model co bitwa. Po zapisie dostanie jego kopię uproszczoną do {LimitText} trójkątów."
        : "Mapa pokazuje ten sam model co bitwa, więc zmieni się razem z nią.";

    public string MapWarning => string.Join(' ', (string[])
    [
        .. !HasSimple || IsSimple || _view is not { Triangles: > HeavyModel } view ? [] : (string[])[$"Ten model ma {view.Triangles:N0} trójkątów, a mapa rysuje go osobno dla każdej grupy. Gdy gra na mapie zwolni, uprość go."],
        .. !IsOnMap || _units.Maps.FirstOrDefault(map => map.Fit == KitMapFit.Fits && Math.Abs(map.Scale - 1) > SameSize) is not { } map ? []
            : (string[])[$"Na mapie jednostka będzie {(map.Scale > 1 ? "większa" : "mniejsza")} niż w grze o około {Math.Abs(map.Scale - 1) * 100:0}%."],
    ]);

    // Podgląd modelu z mapy

    /// <summary>Zamiast modelu z bitwy widać ten, który dostanie mapa.</summary>
    public bool IsMapShown
    {
        get => _isMapShown && IsSimple && IsCompose && !IsIconing && Spread == 0;
        set
        {
            if (value == IsMapShown)
                return;
            EndStroke();
            if (value)
                (IsIconing, Spread) = (false, 0);
            _isMapShown = value;
            Refresh();
            SwapModel();
        }
    }

    private ModelContent? ShownMap => IsMapShown ? _map?.Model : null;

    public string MapText => !IsMapShown ? "" : _map is not { } map || map.Key != FindMapKey() ? "Upraszczam model. Przy gęstym trwa to kilka sekund."
        : map.Model is { } model ? $"Tak będzie na mapie przygody: {CountTriangles(model)} zamiast {_view?.Triangles:N0}. Ruch w podglądzie jest z bitwy."
        : "Ten model mieści się w tej liczbie trójkątów, więc na mapę trafi bez zmian.";

    private MapKey? FindMapKey() => _workshop is { } workshop && _kit is { } kit ? new(IconKey.Create(workshop, kit with { Look = kit.Look with { Icon = null, Moves = NoMoves } }), kit.MapLimit) : null;

    /// <summary>Liczy uproszczony model, gdy go widać, a wygląd się zmienił.</summary>
    private async void ShowMap()
    {
        if (_isDrawingMap)
            return;
        _isDrawingMap = true;
        try
        {
            while (IsMapShown && _placeStart is null && FindMapKey() is { } key && _map?.Key != key)
            {
                var (workshop, kit) = (_workshop!, _kit!);
                ModelContent? model = null;
                try
                {
                    model = await Task.Run(() => workshop.ShowOnMap(kit, kit.Look));
                }
                catch (Exception e) when (IsDiskProblem(e))
                {
                    Fail(e.Message);
                }
                _map = (key, model);
                SwapModel();
            }
        }
        finally
        {
            _isDrawingMap = false;
        }
    }

    private void SwapModel()
    {
        if (Model is { } model)
            Player.Swap(model);
        foreach (var name in new[] { nameof(Model), nameof(Pose), nameof(MapText), nameof(PlaceTarget), nameof(MouseHint), nameof(IsBrushing) })
            PropertyChanged?.Invoke(this, new(name));
    }

    private sealed record MapKey(IconKey Look, int? Limit);
}
