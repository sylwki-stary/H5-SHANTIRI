using System.Runtime.InteropServices;
using System.Windows;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

internal static class ClipboardText
{
    public static void Copy(FrameworkElement view, string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException)
        {
            MessageBox.Show(Window.GetWindow(view)!, "Schowek jest zajęty przez inny program. Spróbuj ponownie.", ProductInfo.Name);
        }
    }
}
