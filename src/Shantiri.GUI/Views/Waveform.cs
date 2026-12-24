using System.Windows;
using System.Windows.Media;

namespace Shantiri.GUI.Views;

/// <summary>Wykres głośności dźwięku. Część już odtworzona ma kolor wyróżnienia.</summary>
public sealed class Waveform : FrameworkElement
{
    public static readonly DependencyProperty PeaksProperty = Register(nameof(Peaks), typeof(IReadOnlyList<float>), Array.Empty<float>());
    public static readonly DependencyProperty PlaceProperty = Register(nameof(Place), typeof(float), 0f);
    public static readonly DependencyProperty DurationProperty = Register(nameof(Duration), typeof(float), 1f);
    public static readonly DependencyProperty PlayedBrushProperty = Register(nameof(PlayedBrush), typeof(Brush), null);
    public static readonly DependencyProperty RestBrushProperty = Register(nameof(RestBrush), typeof(Brush), null);

    /// <summary>Wysokości słupków, od 0 do 1.</summary>
    public IReadOnlyList<float> Peaks { get => (IReadOnlyList<float>)GetValue(PeaksProperty); set => SetValue(PeaksProperty, value); }

    /// <summary>Odtwarzane miejsce w sekundach.</summary>
    public float Place { get => (float)GetValue(PlaceProperty); set => SetValue(PlaceProperty, value); }
    public float Duration { get => (float)GetValue(DurationProperty); set => SetValue(DurationProperty, value); }
    public Brush? PlayedBrush { get => (Brush?)GetValue(PlayedBrushProperty); set => SetValue(PlayedBrushProperty, value); }
    public Brush? RestBrush { get => (Brush?)GetValue(RestBrushProperty); set => SetValue(RestBrushProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Peaks is not { Count: > 0 } peaks)
            return;
        var (width, middle) = (ActualWidth / peaks.Count, ActualHeight / 2);
        var played = Duration > 0 ? Place / Duration * peaks.Count : 0;
        for (var i = 0; i < peaks.Count; i++)
        {
            var height = Math.Max(peaks[i] * middle, 0.5); // Cisza też zostawia ślad.
            drawing.DrawRectangle(i < played ? PlayedBrush : RestBrush, null, new(i * width, middle - height, Math.Max(width * 0.7, 0.5), height * 2));
        }
    }

    private static DependencyProperty Register(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(Waveform), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
}
