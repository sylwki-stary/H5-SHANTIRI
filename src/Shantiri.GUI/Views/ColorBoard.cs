using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <param name="Hue">Barwa w stopniach.</param>
/// <param name="Saturation">Nasycenie od 0 do 1.</param>
/// <param name="Value">Jasność od 0 do 1.</param>
public readonly record struct MixedColor(float Hue, float Saturation, float Value);

/// <summary>
/// Plansza do mieszania koloru: na polu nasycenie rośnie w prawo, a jasność w górę, a pasek pod nim zmienia barwę. Kolory są rozjaśnione jak
/// w świetle gry, więc wyglądają tak, jak na modelu. Strzałki przesuwają znacznik na polu, a Page Up i Page Down zmieniają barwę.
/// </summary>
public sealed class ColorBoard : FrameworkElement
{
    private const int Detail = 64; // Obraz pola jest mały, a rozciąga go WPF.
    private const double BarHeight = 18, Space = 8, Radius = 6;

    public static readonly DependencyProperty MixedProperty = DependencyProperty.Register(nameof(Mixed), typeof(MixedColor), typeof(ColorBoard),
        new FrameworkPropertyMetadata(default(MixedColor), FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    private static readonly BitmapSource Bar = Draw(360, 1, (x, _) => KitDye.FromHsv(x, 1, 1 / SampleRow.GameLight));
    private (float Hue, BitmapSource Image)? _field;
    private bool _isOnBar;
    private System.Windows.Vector _start; // Przesunięcie planszy względem okna w chwili naciśnięcia myszy.

    public ColorBoard() => (Focusable, Cursor) = (true, Cursors.Cross);

    public MixedColor Mixed { get => (MixedColor)GetValue(MixedProperty); set => SetValue(MixedProperty, value); }

    private double FieldHeight => Math.Max(1, ActualHeight - BarHeight - Space);

    protected override void OnRender(DrawingContext context)
    {
        var mixed = Mixed;
        if (_field is not { } field || field.Hue != mixed.Hue)
            _field = field = (mixed.Hue, Draw(Detail, Detail, (x, y) => KitDye.FromHsv(mixed.Hue, x / (Detail - 1f), 1 - y / (Detail - 1f))));
        context.DrawImage(field.Image, new(0, 0, ActualWidth, FieldHeight));
        context.DrawImage(Bar, new(0, ActualHeight - BarHeight, ActualWidth, BarHeight));

        // Ciemny i jasny obrys razem widać na każdym kolorze.
        var (dark, light) = (new Pen((Brush)FindResource("FrameBackground"), 4), new Pen((Brush)FindResource("PrimaryText"), 2));
        var place = new Point(mixed.Saturation * ActualWidth, (1 - mixed.Value) * FieldHeight);
        var bar = new Rect(mixed.Hue / 360 * ActualWidth - 3, ActualHeight - BarHeight, 6, BarHeight);
        context.PushClip(new RectangleGeometry(new(-Radius, -Radius, ActualWidth + 2 * Radius, ActualHeight + 2 * Radius)));
        foreach (var pen in new[] { dark, light })
        {
            context.DrawEllipse(null, pen, place, Radius, Radius);
            context.DrawRectangle(null, pen, bar);
        }
        context.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        _start = e.GetPosition(this) - e.GetPosition(Window.GetWindow(this));
        _isOnBar = e.GetPosition(this).Y > FieldHeight + Space / 2;
        CaptureMouse();
        Follow(e);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured)
            Follow(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    private void Follow(MouseEventArgs e)
    {
        // Pierwsza zmiana koloru może wydłużyć panel nad planszą. Kolor nie może wtedy przeskoczyć, więc liczy się miejsce, w którym plansza była na początku.
        var place = e.GetPosition(Window.GetWindow(this)) + _start;
        var x = (float)Math.Clamp(place.X / Math.Max(1, ActualWidth), 0, 1);
        Mix(_isOnBar ? Mixed with { Hue = x * 360 } : Mixed with { Saturation = x, Value = 1 - (float)Math.Clamp(place.Y / FieldHeight, 0, 1) });
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        const float step = 0.02f, turn = 5;
        var mixed = Mixed;
        MixedColor? next = e.Key switch
        {
            Key.Left => mixed with { Saturation = mixed.Saturation - step },
            Key.Right => mixed with { Saturation = mixed.Saturation + step },
            Key.Down => mixed with { Value = mixed.Value - step },
            Key.Up => mixed with { Value = mixed.Value + step },
            Key.PageDown => mixed with { Hue = (mixed.Hue + 360 - turn) % 360 },
            Key.PageUp => mixed with { Hue = (mixed.Hue + turn) % 360 },
            _ => null,
        };
        if (next is { } value)
        {
            Mix(value);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private void Mix(MixedColor color) => SetCurrentValue(MixedProperty, color with { Saturation = Math.Clamp(color.Saturation, 0, 1), Value = Math.Clamp(color.Value, 0, 1) });

    private static BitmapSource Draw(int width, int height, Func<int, int, Vector3> getColor)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var color = Vector3.Clamp(getColor(i % width, i / width) * SampleRow.GameLight, Vector3.Zero, Vector3.One) * 255;
            (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2]) = ((byte)color.Z, (byte)color.Y, (byte)color.X);
        }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }
}
