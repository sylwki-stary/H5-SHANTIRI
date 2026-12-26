using System.Numerics;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Kształt części: długość, grubość, zwężenie i wygięcie wzdłuż wybranej osi.</summary>
internal sealed partial class ModelKitModel
{
    private (PartKey Part, KitShape Shape)? _axis; // Oś części, której kształt się jeszcze nie zmieniał.
    private PartKey? _askedAxis;

    /// <summary>Wybrany jest kształt, a nie położenie.</summary>
    public bool IsBending { get => Tool == PlaceTool.Shape; set => Choose(value, PlaceTool.Shape); }

    public IReadOnlyList<AxisRow> ShapeAxes => AxisRow.All;

    public AxisRow? SelectedAxis
    {
        get => CanShape ? ShapeAxes.First(row => row.Axis == PartShape.Axis) : null;
        set
        {
            if (value is not null && CanShape && value.Axis != PartShape.Axis)
                TurnShape(value.Axis);
        }
    }

    private KitShape PartShape => ShownPart is { } part && part.Shape.Along != Vector3.Zero ? part.Shape
        : _axis is { } known && ShownKey is { } key && known.Part == key ? known.Shape : KitShape.Original;

    /// <summary>Oś jest już znana.</summary>
    public bool CanShape => CanPlace && PartShape.Along != Vector3.Zero;
    public bool CanResetShape => CanPlace && !ShownPart!.Shape.IsOriginal;

    private PlaceRow[] CreateShapeRows()
    {
        return
        [
            Create("Długość", "%", KitShape.LeastLength * 100, KitShape.MostLength * 100, shape => shape.Length * 100, (shape, value) => shape with { Length = value / 100 }),
            Create("Grubość", "%", KitShape.LeastWidth * 100, KitShape.MostWidth * 100, shape => shape.Width * 100, (shape, value) => shape with { Width = value / 100 }),
            Create("Grubość na końcu", "%", 0, 200, shape => (shape.Taper + 1) * 100, (shape, value) => shape with { Taper = value / 100 - 1 }),
            Create("Wygięcie", "°", -KitShape.MostBend, KitShape.MostBend, shape => shape.Bend, (shape, value) => shape with { Bend = value }),
            Create("Strona wygięcia", "°", -180, 180, shape => shape.Turn, (shape, value) => shape with { Turn = value }),
            Create("Zaczyna się od miejsca", "%", 0, KitShape.MostFrom * 100, shape => shape.From * 100, (shape, value) => shape with { From = value / 100 }),
        ];

        PlaceRow Create(string name, string unit, double least, double most, Func<KitShape, float> read, Func<KitShape, float, KitShape> write) =>
            new(name, null, unit, least, most, 1, (least, most), () => read(PartShape), value =>
            {
                if (!CanShape)
                    return;
                Adjust(ShownPart! with { Shape = write(PartShape, (float)value) });
                _placing.Stop();
                _placing.Start();
            });
    }

    /// <summary>Szuka w tle osi zaznaczonej części, gdy jest potrzebna.</summary>
    private async void FindPartShape()
    {
        if (!IsBending || !IsPlacing || ShownKey is not { } key || ShownPart is not { } part || part.Shape.Along != Vector3.Zero || _askedAxis == key)
            return;
        _askedAxis = key;
        var kit = _kit!;
        try
        {
            var shape = await Task.Run(() => key.Workshop.FindShape(kit, part.Id, null));
            if (_askedAxis != key)
                return;
            _axis = (key, shape);
            Refresh();
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            // Brak pliku zgłosi miniatura tej części.
        }
    }

    /// <summary>Liczy ten sam kształt wzdłuż innej osi.</summary>
    private async void TurnShape(KitAxis axis)
    {
        EndPlacing();
        if (ShownKey is not { } key || ShownPart is not { } part)
            return;
        var kit = _kit!;
        try
        {
            var shape = await Task.Run(() => key.Workshop.FindShape(kit, part.Id, axis));
            if (ShownKey != key || ShownPart != part)
                return;
            _axis = (key, shape);
            if (part.Shape.Along != Vector3.Zero)
                Edit(known => known with { Shape = shape });
            Refresh();
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }
    }

    public void ResetPartShape()
    {
        if (CanResetShape)
            Edit(part => part with { Shape = KitShape.Original });
    }
}

/// <summary>Kierunek, wzdłuż którego zmienia się kształt.</summary>
internal sealed record AxisRow(KitAxis Axis, string Name)
{
    public static IReadOnlyList<AxisRow> All { get; } =
        [new(KitAxis.Part, "Wzdłuż części, od uchwytu do końca"), new(KitAxis.Height, "Od dołu do góry"), new(KitAxis.Side, "Od prawej do lewej strony ciała"), new(KitAxis.Depth, "Od przodu do tyłu")];

    public override string ToString() => Name;
}
