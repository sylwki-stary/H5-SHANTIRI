using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Oś czasu zmienionego ruchu: przedział uderzenia, znaczniki klipu i odtwarzane miejsce. Znaczniki da się przeciągać.</summary>
public sealed class MoveTimeline : FrameworkElement
{
    private const double Side = 8; // Skrajne znaczniki też muszą się zmieścić.
    private const double Reach = 7; // Tak blisko znacznika mysz łapie jego, a nie czas.
    private const double TrackHeight = 14, TickHeight = 6;
    private const float Step = 0.04f;

    public static readonly DependencyProperty TimingProperty = Register(nameof(Timing), typeof(MoveTiming), null);
    public static readonly DependencyProperty PlaceProperty = DependencyProperty.Register(nameof(Place), typeof(float), typeof(MoveTimeline),
        new FrameworkPropertyMetadata(0f, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty TrackBrushProperty = Register(nameof(TrackBrush), typeof(Brush), null);
    public static readonly DependencyProperty StrikeBrushProperty = Register(nameof(StrikeBrush), typeof(Brush), null);
    public static readonly DependencyProperty MarkerBrushProperty = Register(nameof(MarkerBrush), typeof(Brush), null);
    public static readonly DependencyProperty HitBrushProperty = Register(nameof(HitBrush), typeof(Brush), null);
    public static readonly DependencyProperty PlaceBrushProperty = Register(nameof(PlaceBrush), typeof(Brush), null);

    private int? _dragged; // Numer znacznika w klipie z gry.
    private bool _isScrubbing;

    public MoveTimeline() => Focusable = true;

    /// <summary>Znacznik jest przeciągany: jego numer i nowa chwila klipu z gry.</summary>
    public event Action<int, float>? MarkerMoved;

    /// <summary>Użytkownik zaczął albo skończył przesuwać odtwarzane miejsce.</summary>
    public event Action<bool>? Held;

    public MoveTiming? Timing { get => (MoveTiming?)GetValue(TimingProperty); set => SetValue(TimingProperty, value); }

    /// <summary>Odtwarzane miejsce w sekundach zmienionego ruchu.</summary>
    public float Place { get => (float)GetValue(PlaceProperty); set => SetValue(PlaceProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? StrikeBrush { get => (Brush?)GetValue(StrikeBrushProperty); set => SetValue(StrikeBrushProperty, value); }
    public Brush? MarkerBrush { get => (Brush?)GetValue(MarkerBrushProperty); set => SetValue(MarkerBrushProperty, value); }
    public Brush? HitBrush { get => (Brush?)GetValue(HitBrushProperty); set => SetValue(HitBrushProperty, value); }
    public Brush? PlaceBrush { get => (Brush?)GetValue(PlaceBrushProperty); set => SetValue(PlaceBrushProperty, value); }

    /// <summary>Nazwa znacznika zrozumiała bez znajomości plików gry.</summary>
    // H5-Render: docs/engine/07-animation.md
    public static string Describe(string marker) => marker switch
    {
        MoveTiming.Hit => "trafienie",
        MoveTiming.StartCut => "wejście",
        MoveTiming.EndCut => "wyjście",
        _ => marker,
    };

    private double Span => Math.Max(1, ActualWidth - 2 * Side);

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 200 : available.Width, 2 * LineHeight + TrackHeight + TickHeight + LineHeight);

    private double LineHeight => Math.Ceiling(TextElement.GetFontSize(this) * 1.35);

    protected override void OnRender(DrawingContext drawing)
    {
        // Puste tło też ma łapać mysz.
        drawing.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        if (Timing is not { Duration: > 0 } timing)
            return;
        var top = 2 * LineHeight;
        drawing.DrawRoundedRectangle(TrackBrush, null, new(Side, top, Span, TrackHeight), 3, 3);
        if (timing.StrikeRange is var (from, to))
            drawing.DrawRectangle(StrikeBrush, null, new(new Point(FindX(from), top), new Point(FindX(to), top + TrackHeight)));

        var step = new[] { 0.1, 0.2, 0.5, 1, 2, 5, 10 }.FirstOrDefault(step => step / timing.Duration * Span > 52, 30);
        for (var time = 0.0; time <= timing.Duration + 1e-4; time += step)
        {
            var x = FindX((float)time);
            drawing.DrawRectangle(MarkerBrush, null, new(x - 0.5, top + TrackHeight, 1, TickHeight));
            var text = CreateText($"{time:0.##} s", MarkerBrush);
            drawing.DrawText(text, new(Math.Clamp(x - text.Width / 2, 0, Math.Max(0, ActualWidth - text.Width)), top + TrackHeight + TickHeight));
        }

        // Podpis, na który nie ma miejsca, trafia do drugiego wiersza.
        double[] ends = [double.MinValue, double.MinValue];
        foreach (var (index, marker) in timing.Markers)
        {
            if (marker.Time > timing.Duration)
                continue;
            var x = FindX(marker.Time);
            var brush = marker.Text == MoveTiming.Hit ? HitBrush : MarkerBrush;
            var isDragged = index == _dragged;
            var width = isDragged ? 4 : 2;
            var text = CreateText(isDragged ? $"{Describe(marker.Text)} {marker.Time:0.00} s" : Describe(marker.Text), brush);
            var left = Math.Clamp(x - text.Width / 2, 0, Math.Max(0, ActualWidth - text.Width));
            var row = left >= ends[0] ? 0 : left >= ends[1] ? 1 : -1;
            var start = row < 0 ? top - 4 : row * LineHeight + LineHeight;
            drawing.DrawRectangle(brush, null, new(x - width / 2.0, start, width, top + TrackHeight - start));
            if (row < 0)
                continue;
            drawing.DrawText(text, new(left, row * LineHeight));
            ends[row] = left + text.Width + 6;
        }

        var place = FindX(Math.Clamp(Place, 0, timing.Duration));
        drawing.DrawRectangle(PlaceBrush, null, new(place - 1, top - 4, 2, TrackHeight + 8));
        drawing.DrawEllipse(PlaceBrush, null, new(place, top + TrackHeight + 4), 4, 4);
        if (IsKeyboardFocused)
            drawing.DrawRoundedRectangle(null, new(PlaceBrush, 1), new(Side - 3, top - 5, Span + 6, TrackHeight + 10), 3, 3);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Timing is not { } timing)
            return;
        Focus();
        var x = e.GetPosition(this).X;
        _dragged = FindMarker(e.GetPosition(this));
        _isScrubbing = _dragged is null;
        CaptureMouse();
        Held?.Invoke(true);
        if (_isScrubbing)
            Place = FindTime(x, timing);
        else
            InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Timing is not { } timing)
            return;
        var time = FindTime(e.GetPosition(this).X, timing);
        if (_dragged is { } index)
        {
            // Podgląd stoi na przeciąganym znaczniku, więc widać, przy której pozie wypadnie.
            Place = time;
            MarkerMoved?.Invoke(index, timing.ToSource(time));
        }
        else if (_isScrubbing)
            Place = time;
        else
            Cursor = FindMarker(e.GetPosition(this)) is null ? Cursors.Arrow : Cursors.SizeWE;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragged is null && !_isScrubbing)
            return;
        (_dragged, _isScrubbing) = (null, false);
        Held?.Invoke(false);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Timing is not { } timing || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End))
            return;
        Place = e.Key switch
        {
            Key.Home => 0,
            Key.End => timing.Duration,
            _ => Math.Clamp(Place + (e.Key == Key.Left ? -Step : Step), 0, timing.Duration),
        };
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    private double FindX(float time) => Side + time / Timing!.Duration * Span;

    private float FindTime(double x, MoveTiming timing) => (float)Math.Clamp((x - Side) / Span, 0, 1) * timing.Duration;

    /// <summary>Najbliższy znacznik pod myszą. Pod osią mysz zawsze przesuwa czas, więc da się trafić także w miejsce znacznika.</summary>
    private int? FindMarker(Point mouse)
    {
        if (Timing is not { } timing || mouse.Y > 2 * LineHeight + TrackHeight)
            return null;
        var near = timing.Markers.Where(marker => marker.Marker.Time <= timing.Duration && Math.Abs(FindX(marker.Marker.Time) - mouse.X) <= Reach).ToArray();
        return near.Length == 0 ? null : near.MinBy(marker => Math.Abs(FindX(marker.Marker.Time) - mouse.X)).Index;
    }

    private FormattedText CreateText(string text, Brush? brush) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), TextElement.GetFontSize(this) * 0.92, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static DependencyProperty Register(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(MoveTimeline), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
}
