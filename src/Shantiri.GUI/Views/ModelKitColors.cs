using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zmiana kolorów zaznaczonej części: własnej, z innej jednostki albo oryginalnej.</summary>
internal sealed partial class ModelKitModel
{
    // Światło gry wypala taki kolor do bieli.
    private const float BurntValue = 0.8f;

    private IReadOnlyList<PartColor> _partColors = [];
    private IReadOnlyList<PartFragment> _fragments = [];
    private (PartKey Part, TextureSpot? Spot)? _colored; // Dla której części i fragmentu są te kolory.
    private TextureSpot? _spot; // Malowany fragment albo null, gdy cała część.
    private Func<TextureSpot?>? _clickedSpot; // Miejsce kliknięte na modelu, którego fragmentu trzeba dopiero poszukać.
    private string? _dyeSource;
    private (string Color, MixedColor Mixed) _mixed = ("", default); // Szary nie pamięta barwy, a plansza ma ją pamiętać.
    private KitPalette? _palette;
    private bool _isFindingColors;

    /// <summary>Na liście jest zaznaczona oryginalna część z gry.</summary>
    private bool IsOriginalShown => IsReady && IsCompose && _slot is not null && Shown is { Id: null };

    /// <summary>Część na liście w obecnym stanie.</summary>
    private PartKey? ShownKey => !IsReady || !IsCompose || ShownPart is null && !IsOriginalShown ? null
        : new(_workshop!, ShownPart?.Id ?? $"gra:{_pictureVersion}:{_slot}", ShownPart?.File, ShownPart?.Textures ?? [], ShownPart?.Removed ?? []);

    /// <summary>Zestaw, z którego da się odczytać zaznaczoną część. Część z gry dostaje kopię, która trafi do zestawu dopiero po zmianie.</summary>
    private ModelKit OpenShown(out KitPart part)
    {
        if (ShownPart is not { } shown)
            return _kit!.WithPainted(_slot!, out part);
        part = shown;
        return _kit!;
    }

    public bool HasColors => HasPartTabs && PartTab == 0 && _partColors.Count > 0;
    public string ColorsHint => HasPartTabs && PartTab == 0 && PaintMode == PaintMode.Dyes && _partColors.Count == 0 && _colored is not null && !_isFindingColors
        ? "Ta część nie ma tekstury, więc nie ma koloru do zmiany." : "";
    public string ColorsNote => IsOriginalShown ? "Pierwsza zmiana doda na listę kopię tej części w nowym kolorze. Dotychczasowa część zostaje na liście bez zmian."
        : "Kolor jest wspólny dla wszystkich wariantów. Drugi kolor tej samej części zrobisz na kopii.";

    public IReadOnlyList<ColorRow> Colors => ShownPart is null && !IsOriginalShown ? []
        : [.. _partColors.Select(color => new ColorRow(color.Color, FindTarget(ShownPart, color.Color, _spot), $"{color.Share:0%}"))];

    public ColorRow? SelectedColor
    {
        get => Colors.FirstOrDefault(color => color.Source == _dyeSource) ?? Colors.FirstOrDefault();
        set
        {
            if (value is null || value.Source == SelectedColor?.Source)
                return;
            EndPlacing();
            _dyeSource = value.Source;
            ShowDye();
        }
    }

    // Fragmenty

    /// <summary>Cała część i to, co leży na jej teksturze osobno, na przykład kaptur i twarz.</summary>
    public IReadOnlyList<FragmentRow> Fragments { get; private set; } = [];
    public bool HasFragments => ShowsDyes && Fragments.Count > 0;

    public FragmentRow? SelectedFragment
    {
        get => _isFilling ? null : Fragments.FirstOrDefault(row => row.Spot == _spot);
        set
        {
            if (_isFilling || value is null || value.Spot == _spot)
                return;
            EndPlacing();
            (_spot, _dyeSource) = (value.Spot, null);
            Refresh();
        }
    }

    private void ShowFragments(IReadOnlyList<PartFragment> fragments)
    {
        _fragments = fragments;
        FragmentRow[] rows = fragments.Count == 0 ? [] : [new(null, "Cała część", "", null), .. fragments.Select((fragment, number) =>
            new FragmentRow(fragment.Spot, $"Fragment {number + 1}", $"{fragment.Share:0%}", FragmentRow.CreateImage(fragment.Picture)))];
        Fill(nameof(SelectedFragment), nameof(Fragments), () => Fragments = rows);
    }

    // Kolory do wyboru

    public IReadOnlyList<KitPalette> Palettes => KitPalette.All;

    /// <summary>Kolory frakcji. Na początku tej, z której jest jednostka.</summary>
    public KitPalette Palette
    {
        get => _palette ?? KitPalette.Find(_kit?.Model ?? "");
        set
        {
            if (value is null || value == Palette)
                return;
            _palette = value;
            Refresh();
        }
    }

    public IReadOnlyList<SampleRow> Samples => [.. Palette.Colors.Select(color => new SampleRow(color.Name, color.Color))];

    /// <summary>Kolory, które mają już części zestawu, żeby następna mogła dostać dokładnie taki sam.</summary>
    public IReadOnlyList<SampleRow> UsedSamples => _kit is null ? []
        : [.. _kit.Parts.SelectMany(part => part.Dyes).Select(dye => dye.Target).Concat(_brushColors).Distinct().Select(color => new SampleRow($"Kolor z tego zestawu, {color}", color))];
    public bool HasUsedSamples => UsedSamples.Count > 0;

    public bool CanResetDyes => ShownPart is { Dyes.Count: > 0 };

    private static string FindTarget(KitPart? part, string source, TextureSpot? spot) => part?.Dyes.FirstOrDefault(dye => dye.Source == source && dye.Spot == spot)?.Target ?? source;

    /// <summary>Kolor z planszy.</summary>
    public MixedColor Mixed
    {
        get
        {
            var color = IsDrawing ? BrushColor : SelectedColor?.Target ?? "#000000";
            if (_mixed.Color != color)
            {
                var (hue, saturation, value) = KitDye.ToHsv(KitDye.Parse(color));
                _mixed = (color, new(hue, saturation, value));
            }
            return _mixed.Mixed;
        }
        set
        {
            if (value == Mixed || !IsDrawing && (SelectedColor is null || !HasColors))
                return;
            var color = KitDye.Format(KitDye.FromHsv(value.Hue, value.Saturation, value.Value));
            _mixed = (color, value);
            if (IsDrawing)
            {
                ChooseBrushColor(color);
                return;
            }
            var row = SelectedColor!;
            if (color == row.Target)
            {
                ShowDye(); // Barwa szarego się zmienia, a on sam nie.
                return;
            }
            Adjust(part => part with { Dyes = CreateDyes(part, row.Source, color, _spot) });
            _placing.Stop();
            _placing.Start();
        }
    }

    /// <summary>Kolor wpisany z klawiatury, na przykład skopiowany z edytora grafiki.</summary>
    public string ColorCode
    {
        get => IsDrawing ? BrushColor : SelectedColor?.Target ?? "";
        set
        {
            var code = $"#{value.Trim().TrimStart('#').ToLowerInvariant()}";
            if (KitDye.TryParse(code, out _))
                Dye(code);
            ShowDye();
        }
    }

    public string BurntHint => (IsDrawing || HasColors && SelectedColor is { IsChanged: true }) && Mixed.Value > BurntValue ? "To bardzo jasny kolor. Gra rozjaśni go światłem i zgubi cienie." : "";

    public void Dye(string color)
    {
        if (IsDrawing)
        {
            ChooseBrushColor(color);
            return;
        }
        if (!HasColors || SelectedColor is not { } row || row.Target == color)
            return;
        EndPlacing();
        Adjust(part => part with { Dyes = CreateDyes(part, row.Source, color, _spot) });
        EndPlacing();
    }

    public void ResetDyes()
    {
        if (CanResetDyes)
            SetPart(ShownPart! with { Dyes = [] });
    }

    private static KitDye[] CreateDyes(KitPart part, string source, string target, TextureSpot? spot) =>
        [.. part.Dyes.Where(dye => dye.Source != source || dye.Spot != spot), .. target == source ? [] : (KitDye[])[new(source, target) { Spot = spot }]];

    /// <summary>Krok zmiany koloru. Oryginał zostaje, a kolor dostaje jego kopia, która zajmuje jego miejsce na modelu.</summary>
    private void Adjust(Func<KitPart, KitPart> change)
    {
        if (ShownPart is { } shown)
        {
            Adjust(change(shown));
            return;
        }
        if (!IsOriginalShown || _workshop is not { } workshop)
            return;
        EndPlacing();
        var tab = PartTab;
        PartTab = tab; // Własna część ma więcej zakładek, a otwarta ma zostać ta sama.
        _placeStart = KitWork.Read(_kit!);
        var kit = _kit!.WithPainted(_slot!, out var part);
        // To te same kolory i ten sam materiał, więc nie trzeba ich szukać drugi raz.
        var key = new PartKey(workshop, part.Id, part.File, part.Textures, part.Removed);
        _colored = (key, _spot);
        if (_material is { } known && _askedMaterial == known.Part)
            (_askedMaterial, _material) = (key, known with { Part = key });
        Change(kit.WithPart(change(part)) with { Look = kit.Look.Choose(_slot!, part.Id) });
        ShowRows();
        ShowView();
        Refresh();
    }

    private void ShowDye()
    {
        foreach (var name in new[] { nameof(Colors), nameof(SelectedColor), nameof(CanResetDyes), nameof(Mixed), nameof(ColorCode), nameof(BurntHint) })
            PropertyChanged?.Invoke(this, new(name));
    }

    /// <summary>Kliknięcie modelu wybiera od razu fragment do malowania, na przykład sam kaptur.</summary>
    private void PointFragment(KitView view, int number, int triangle)
    {
        if (_workshop is not { } workshop || ShownKey is not { } key)
            return;
        var kit = OpenShown(out var part);
        if (part.File.Length > 0)
            return; // Własną część autor dzielił po swojemu, więc zostaje wybrana w całości.
        TextureSpot FindSpot() => workshop.FindSpot(kit, part.Id, view, number, triangle);
        if (_colored?.Part != key)
        {
            _clickedSpot = FindSpot;
            return;
        }
        if (workshop.FindFragment(kit, part.Id, _fragments, FindSpot()) is { } fragment)
            SelectedFragment = Fragments.FirstOrDefault(row => row.Spot == fragment.Spot);
    }

    /// <summary>Szuka w tle kolorów zaznaczonej części, gdy to inna niż poprzednio.</summary>
    private async void FindColors()
    {
        if (ShownKey is not { } key || _colored == (key, _spot))
            return;
        var workshop = key.Workshop;
        var isSame = _colored?.Part == key;
        if (!isSame)
        {
            // Od razu widać ostatnio malowany fragment, żeby część w nowych kolorach nie wyglądała na niezmienioną.
            (_spot, _dyeSource) = (ShownPart?.Dyes.LastOrDefault()?.Spot, null);
            ShowFragments([]);
        }
        var (spot, pointed) = (_spot, _clickedSpot);
        (_colored, _partColors, _isFindingColors, _clickedSpot) = ((key, spot), [], true, null);
        var kit = OpenShown(out var part);
        IReadOnlyList<PartColor> colors = [];
        var fragments = _fragments;
        try
        {
            (fragments, spot, colors) = await Task.Run(() =>
            {
                var found = isSame ? fragments : workshop.FindFragments(kit, part.Id);
                var chosen = pointed?.Invoke() is { } place ? workshop.FindFragment(kit, part.Id, found, place)?.Spot : spot;
                return (found, chosen, workshop.FindColors(kit, part.Id, chosen));
            });
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            // Brak pliku zgłosi miniatura tej części.
        }
        if (_colored is not { } asked || asked.Part != key || asked.Spot != _spot)
            return;
        (_partColors, _isFindingColors, _spot, _colored) = (colors, false, spot, (key, spot));
        if (!isSame)
            ShowFragments(fragments);
        Refresh();
    }
}
