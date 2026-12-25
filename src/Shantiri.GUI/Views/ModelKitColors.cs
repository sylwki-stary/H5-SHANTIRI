using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zmiana kolorów zaznaczonej części.</summary>
internal sealed partial class ModelKitModel
{
    private IReadOnlyList<PartColor> _partColors = [];
    private (IModelWorkshop Workshop, string File)? _colored; // Dla której części są te kolory.
    private string? _dyeSource;
    private (string Color, float Hue, float Saturation, float Value) _hsv = ("", 0, 0, 0); // Szary nie pamięta barwy, a suwak ma ją pamiętać.

    public IReadOnlyList<ColorRow> Colors => ShownPart is not { } part ? []
        : [.. _partColors.Select(color => new ColorRow(color.Color, FindTarget(part, color.Color), $"{color.Share:0%}"))];

    public bool HasColors => HasPartTabs && PartTab == 0 && _partColors.Count > 0;
    public string ColorsHint => HasPartTabs && PartTab == 0 && _partColors.Count == 0 && _colored is not null && !_isFindingColors
        ? "Ta część ma teksturę z gry, więc jej koloru program nie zmienia." : "";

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

    public IReadOnlyList<SampleRow> Samples { get; } = [.. KitDye.Samples.Select(sample => new SampleRow(sample.Name, sample.Color))];
    public IReadOnlyList<PlaceRow> DyeRows { get; }
    public bool CanResetDyes => ShownPart is { Dyes.Count: > 0 };

    private bool _isFindingColors;

    private static string FindTarget(KitPart part, string source) => part.Dyes.FirstOrDefault(dye => dye.Source == source)?.Target ?? source;

    private PlaceRow[] CreateDyeRows() =>
    [
        new("Barwa", null, "°", 0, 360, 1, (0, 360), () => Hsv.Hue, value => Mix(Hsv with { Hue = (float)value })),
        new("Nasycenie", null, "%", 0, 100, 1, (0, 100), () => Hsv.Saturation * 100, value => Mix(Hsv with { Saturation = (float)value / 100 })),
        new("Jasność", null, "%", 0, 100, 1, (0, 100), () => Hsv.Value * 100, value => Mix(Hsv with { Value = (float)value / 100 })),
    ];

    private (string Color, float Hue, float Saturation, float Value) Hsv
    {
        get
        {
            var color = SelectedColor?.Target ?? "#000000";
            if (_hsv.Color != color)
            {
                var (hue, saturation, value) = KitDye.ToHsv(KitDye.Parse(color));
                _hsv = (color, hue, saturation, value);
            }
            return _hsv;
        }
    }

    private void Mix((string Color, float Hue, float Saturation, float Value) color)
    {
        color.Color = KitDye.Format(KitDye.FromHsv(color.Hue, color.Saturation, color.Value));
        if (SelectedColor is not { } row || ShownPart is not { } part)
            return;
        _hsv = color;
        Adjust(part with { Dyes = CreateDyes(part, row.Source, color.Color) });
        _placing.Stop();
        _placing.Start();
    }

    public void Dye(SampleRow sample)
    {
        if (SelectedColor is { } row && ShownPart is { } part && row.Target != sample.Color)
            SetPart(part with { Dyes = CreateDyes(part, row.Source, sample.Color) });
    }

    public void ResetDyes()
    {
        if (CanResetDyes)
            SetPart(ShownPart! with { Dyes = [] });
    }

    private static KitDye[] CreateDyes(KitPart part, string source, string target) =>
        [.. part.Dyes.Where(dye => dye.Source != source), .. target == source ? [] : (KitDye[])[new(source, target)]];

    private void ShowDye()
    {
        foreach (var name in new[] { nameof(Colors), nameof(SelectedColor), nameof(CanResetDyes) })
            PropertyChanged?.Invoke(this, new(name));
        foreach (var row in DyeRows)
            row.Refresh();
    }

    /// <summary>Szuka w tle kolorów zaznaczonej części, gdy to inna niż poprzednio.</summary>
    private async void FindColors()
    {
        if (!IsReady || !IsCompose || ShownPart is not { } part || _workshop is not { } workshop || _colored == (workshop, part.File))
            return;
        (_colored, _partColors, _isFindingColors) = ((workshop, part.File), [], true);
        var kit = _kit!;
        IReadOnlyList<PartColor> colors = [];
        try
        {
            colors = await Task.Run(() => workshop.FindColors(kit, part.Id));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            // Brak pliku zgłosi miniatura tej części.
        }
        if (_colored != (workshop, part.File))
            return;
        (_partColors, _isFindingColors) = (colors, false);
        Refresh();
    }
}
