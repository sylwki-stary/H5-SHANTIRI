using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Shantiri.Themes;

/// <summary>Ciemny pasek tytułu rysowany przez Windows.</summary>
public static class TitleBar
{
    private const int UseImmersiveDarkMode = 20;

    public static void UseDark(Window window)
    {
        var enabled = 1;
        // Starszy Windows nie zna tego atrybutu i zwraca błąd. Pasek zostaje wtedy jasny.
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).EnsureHandle(), UseImmersiveDarkMode, ref enabled, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
