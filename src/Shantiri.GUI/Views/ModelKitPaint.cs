using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Co robi kliknięcie modelu na zakładce z kolorami.</summary>
internal enum PaintMode
{
    /// <summary>Wybiera fragment do zmiany koloru.</summary>
    Dyes,

    /// <summary>Maluje pędzlem.</summary>
    Brush,

    /// <summary>Kładzie obrazek.</summary>
    Picture,
}

/// <summary>Malowanie pędzlem po części i naklejanie na nią obrazków.</summary>
internal sealed partial class ModelKitModel
{
    /// <summary>Trwające pociągnięcie pędzla.</summary>
    private sealed class Drawing(PartKey key, ModelKit kit, string part, KitView view, KitBrush brush)
    {
        private readonly KitView _start = view;
        private readonly Queue<ModelHit> _hits = [];
        private bool _isStarted;

        public PartKey Key { get; } = key;

        /// <summary>Model z tym, co już namalowano.</summary>
        public KitView View { get; private set; } = view;

        /// <summary>Malowanie, które właśnie trwa w tle.</summary>
        public Task? Work { get; private set; }

        public bool IsWaiting => _hits.Count > 0;
        public void Add(ModelHit hit) => _hits.Enqueue(hit);

        /// <summary>Maluje miejsca, które się uzbierały.</summary>
        public Task Continue()
        {
            ModelHit[] hits = [.. _hits];
            _hits.Clear();
            return Work = Task.Run(() =>
            {
                foreach (var hit in hits)
                {
                    View = Key.Workshop.Brush(kit, part, _start, hit, brush, !_isStarted);
                    _isStarted = true;
                }
            });
        }

        public void Rest() => Work = null;
    }

    private const float LeastOpacity = 0.05f;
    private const int RememberedColors = 8;

    private readonly List<string> _brushColors = []; // Kolory użyte od otwarcia programu, od ostatniego.
    private string? _brushColor;
    private KitBrush _paintBrush = new("", 0.35f, 0.4f, 1);
    private Drawing? _drawing;
    private string? _decal; // Zaznaczona naklejka.
    private KitDecal? _newDecal; // Wczytany obrazek, który czeka na wskazanie miejsca.
    private bool _isSticking, _isReadingPicture, _isChoosingPart;

    public PaintMode PaintMode
    {
        get;
        private set
        {
            EndStroke();
            field = value;
            if (value != PaintMode.Dyes)
                Player.Pause(); // Po ruszającym się modelu trudno trafić.
            if (value != PaintMode.Picture)
                _newDecal = null;
            Refresh();
        }
    }

    public bool IsDyeMode { get => PaintMode == PaintMode.Dyes; set => Choose(value, PaintMode.Dyes); }
    public bool IsBrushMode { get => PaintMode == PaintMode.Brush; set => Choose(value, PaintMode.Brush); }
    public bool IsPictureMode { get => PaintMode == PaintMode.Picture; set => Choose(value, PaintMode.Picture); }

    private void Choose(bool isChosen, PaintMode mode)
    {
        if (isChosen && mode != PaintMode)
            PaintMode = mode;
    }

    public bool ShowsPaint => HasPartTabs && PartTab == 0;
    private bool CanPaint => ShowsPaint && (IsOriginalShown || CanPlace);
    public bool ShowsDyes => HasColors && PaintMode == PaintMode.Dyes;
    public bool ShowsBoard => ShowsDyes || IsDrawing;

    /// <summary>Lewy przycisk maluje po zaznaczonej części.</summary>
    public bool IsDrawing => CanPaint && PaintMode == PaintMode.Brush;
    public bool ShowsPictures => CanPaint && PaintMode == PaintMode.Picture;
    public bool IsPaintNoted => IsDrawing || ShowsPictures;
    public string PaintOffHint => ShowsPaint && PaintMode != PaintMode.Dyes && !CanPaint ? "Załóż tę część, żeby po niej malować." : "";

    private string PaintHint => IsDrawing ? "Lewy przycisk maluje po zaznaczonej części, a kliknięcie innej ją wybiera. Prawy obraca, środkowy przesuwa, kółko zbliża."
        : !ShowsPictures ? "" : _newDecal is not null ? "Kliknij na zaznaczonej części miejsce, w którym ma być obrazek."
        : HasDecal ? "Kliknięcie na tej części przenosi tam zaznaczony obrazek. Przeciąganie nadal obraca widok." : "";

    public string PaintNote => IsOriginalShown ? CopyNote : "Malowanie i obrazki są wspólne dla wszystkich wariantów. Drugą wersję tej samej części zrobisz na kopii.";

    /// <returns>Kliknięcie coś namalowało albo położyło, więc nie wybiera już fragmentu.</returns>
    private bool PaintAt(KitView view, ModelHit hit)
    {
        if (IsIconing || !IsDrawing && !ShowsPictures)
            return false;
        if (!IsDrawing)
            Stick(view, hit);
        else if (!_isChoosingPart)
            Draw(view, hit);
        return true;
    }

    // Pędzel

    private string BrushColor => _brushColor ?? Palette.Colors[0].Color;
    public IReadOnlyList<PlaceRow> BrushRows { get; }

    /// <summary>Pędzel ściera to, co namalowano.</summary>
    public bool IsErasing
    {
        get => _paintBrush.IsErasing;
        set
        {
            _paintBrush = _paintBrush with { IsErasing = value };
            Refresh();
        }
    }

    public bool CanClearPaint => IsDrawing && ShownPart is { Paint.Count: > 0 };

    private PlaceRow[] CreateBrushRows()
    {
        return
        [
            Create("Wielkość", 0, () => _paintBrush.Size, value => _paintBrush with { Size = value }),
            Create("Miękkość brzegu", 0, () => _paintBrush.Softness, value => _paintBrush with { Softness = value }),
            Create("Krycie", LeastOpacity * 100, () => _paintBrush.Opacity, value => _paintBrush with { Opacity = value }),
        ];

        PlaceRow Create(string name, double least, Func<float> read, Func<float, KitBrush> write) =>
            new(name, null, "%", least, 100, 1, (least, 100), () => read() * 100, value =>
            {
                _paintBrush = write((float)value / 100);
                foreach (var row in BrushRows)
                    row.Refresh();
            });
    }

    /// <summary>Kto wybiera kolor, chce nim malować, więc gumka się wyłącza.</summary>
    private void ChooseBrushColor(string color)
    {
        _brushColor = color;
        _paintBrush = _paintBrush with { IsErasing = false };
        PropertyChanged?.Invoke(this, new(nameof(IsErasing)));
        ShowDye();
    }

    private void Draw(KitView view, ModelHit hit)
    {
        if (_drawing is null)
        {
            if (ShownKey is not { } key)
                return;
            EndPlacing();
            Player.Pause();
            _drawing = new(key, OpenShown(out var part), part.Id, view, _paintBrush with { Color = BrushColor });
        }
        _drawing.Add(hit);
        KeepDrawing(_drawing);
    }

    /// <summary>Maluje w tle i od razu pokazuje wynik. Miejsca, które w tym czasie przybyły, idą razem w następnym kroku.</summary>
    private async void KeepDrawing(Drawing drawing)
    {
        if (drawing.Work is not null)
            return;
        try
        {
            while (_drawing == drawing && drawing.IsWaiting)
            {
                await drawing.Continue();
                if (_drawing == drawing)
                    Put(drawing.View, null);
            }
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            if (_drawing != drawing)
                return; // Ten sam problem zgłosił już koniec pociągnięcia.
            _drawing = null;
            Fail(e.Message);
            ShowView();
        }
        finally
        {
            drawing.Rest();
        }
    }

    /// <summary>Koniec pociągnięcia: obraz trafia do zestawu jako jedna zmiana.</summary>
    // Okno czeka tu na resztę pracy, zwykle ułamek sekundy, bo następna zmiana musi już zobaczyć zapisane malowanie.
    private void EndDrawing()
    {
        _isChoosingPart = false;
        if (_drawing is not { } drawing)
            return;
        _drawing = null;
        try
        {
            drawing.Work?.GetAwaiter().GetResult();
            if (drawing.IsWaiting)
                drawing.Continue().GetAwaiter().GetResult();
            var contents = drawing.Key.Workshop.EndBrush();
            if (contents.Count == 0 || ShownKey != drawing.Key)
            {
                ShowView();
                return;
            }
            Put(drawing.View, null);
            KitTexture[] paint = [.. contents.Where(item => item.Content.Length > 0).Select(item => _session.Kits.AddTexture(_kit!, item.Material, item.Content))];
            Edit(part => part with { Paint = [.. part.Paint.Where(known => contents.All(item => item.Material != known.Material)), .. paint] });
            if (!_paintBrush.IsErasing)
                RememberColor(BrushColor);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie zapisano malowania. {e.Message}");
            ShowView();
        }
        Refresh();
    }

    private void RememberColor(string color)
    {
        _brushColors.Remove(color);
        _brushColors.Insert(0, color);
        if (_brushColors.Count > RememberedColors)
            _brushColors.RemoveAt(RememberedColors);
    }

    public void ClearPaint()
    {
        if (CanClearPaint)
            Edit(part => part with { Paint = [] });
    }

    // Obrazki

    public IReadOnlyList<DecalRow> Decals { get; private set; } = [];
    public bool HasDecals => ShowsPictures && Decals.Count > 0;

    public DecalRow? SelectedDecal
    {
        get => _isFilling ? null : Decals.FirstOrDefault(row => row.Id == _decal);
        set
        {
            if (_isFilling || value is null || value.Id == _decal)
                return;
            EndPlacing();
            (_decal, _newDecal) = (value.Id, null);
            Refresh();
        }
    }

    private KitDecal? ShownDecal => ShowsPictures ? ShownPart?.Decals.FirstOrDefault(decal => decal.Id == _decal) : null;
    public bool HasDecal => ShownDecal is not null;
    public bool CanRaiseDecal => ShownDecal is { } decal && ShownPart!.Decals[^1] != decal;
    public bool CanAddPicture => ShowsPictures && !_isReadingPicture;
    public string PictureText => !ShowsPictures ? "" : _newDecal is { } decal ? $"Kliknij na modelu miejsce dla obrazka „{decal.Name}”."
        : HasDecals ? "" : "Wybierz obrazek z dysku, na przykład herb, a potem kliknij na części miejsce dla niego. Przezroczyste tło w pliku PNG zostaje przezroczyste.";
    public IReadOnlyList<PlaceRow> DecalRows { get; }

    public bool IsDecalFlipped
    {
        get => ShownDecal is { IsFlipped: true };
        set
        {
            if (value != IsDecalFlipped && ShownDecal is { } decal)
                Edit(part => Swap(part, decal with { IsFlipped = value }));
        }
    }

    private PlaceRow[] CreateDecalRows()
    {
        return
        [
            Create("Wielkość", "%", 1, 60, (0.5, 200), decal => decal.Size / Height * 100, (decal, value) => decal with { Size = value / 100 * Height }),
            Create("Obrót", "°", -180, 180, (-180, 180), decal => decal.Turn, (decal, value) => decal with { Turn = value }),
            Create("Krycie", "%", LeastOpacity * 100, 100, (LeastOpacity * 100, 100), decal => decal.Opacity * 100, (decal, value) => decal with { Opacity = value / 100 }),
        ];

        PlaceRow Create(string name, string unit, double least, double most, (double, double) limit, Func<KitDecal, float> read, Func<KitDecal, float, KitDecal> write) =>
            new(name, null, unit, least, most, 1, limit, () => ShownDecal is { } decal ? read(decal) : least, value =>
            {
                if (ShownDecal is not { } decal)
                    return;
                Adjust(part => Swap(part, write(decal, (float)value)));
                _placing.Stop();
                _placing.Start();
            });
    }

    private static KitPart Swap(KitPart part, KitDecal decal) => part with { Decals = [.. part.Decals.Select(known => known.Id == decal.Id ? decal : known)] };

    private void FindDecals()
    {
        // Ostatnio położony leży na wierzchu, więc na liście jest pierwszy.
        DecalRow[] rows = ShowsPictures && ShownPart is { } part ? [.. part.Decals.Reverse().Select(decal => new DecalRow(decal.Id, decal.Name))] : [];
        if (rows.All(row => row.Id != _decal))
            _decal = rows.FirstOrDefault()?.Id;
        if (!Decals.SequenceEqual(rows))
            Fill(nameof(SelectedDecal), nameof(Decals), () => Decals = rows);
    }

    /// <summary>Wczytuje obrazek, który trafi na część po wskazaniu miejsca.</summary>
    public async void AddPicture(string path)
    {
        if (!CanAddPicture || _workshop is not { } workshop)
            return;
        (_isReadingPicture, Result) = (true, "");
        Refresh();
        try
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var content = await Task.Run(() => workshop.ReadPicture(File.ReadAllBytes(path)));
            if (_workshop == workshop)
                _newDecal = new(ModelKit.CreateId(), name, _session.Kits.AddTexture(_kit!, name, content).File, 0, 0, 0, 0);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie wczytano obrazka. {e.Message}");
        }
        _isReadingPicture = false;
        Refresh();
    }

    private async void Stick(KitView view, ModelHit hit)
    {
        if (_isSticking || (_newDecal ?? ShownDecal) is not { } decal || ShownKey is not { } key)
            return;
        EndPlacing();
        _isSticking = true;
        var kit = OpenShown(out var part);
        try
        {
            var placed = await Task.Run(() => key.Workshop.Stick(kit, part.Id, decal, view, hit));
            if (ShownKey != key || placed.Size <= 0)
                return;
            Edit(known => known.Decals.Any(one => one.Id == placed.Id) ? Swap(known, placed) : known with { Decals = [.. known.Decals, placed] });
            (_decal, _newDecal) = (placed.Id, null);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }
        finally
        {
            _isSticking = false;
            Refresh();
        }
    }

    public void RemoveDecal()
    {
        if (ShownDecal is { } decal)
            Edit(part => part with { Decals = [.. part.Decals.Where(known => known.Id != decal.Id)] });
    }

    /// <summary>Kładzie obrazek na wierzchu pozostałych.</summary>
    public void RaiseDecal()
    {
        if (CanRaiseDecal && ShownDecal is { } decal)
            Edit(part => part with { Decals = [.. part.Decals.Where(known => known.Id != decal.Id), decal] });
    }
}

/// <summary>Obrazek naklejony na część.</summary>
internal sealed record DecalRow(string Id, string Name)
{
    public override string ToString() => Name;
}
