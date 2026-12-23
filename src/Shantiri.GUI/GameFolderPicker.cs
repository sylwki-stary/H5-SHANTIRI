using System.Windows;
using Microsoft.Win32;
using Shantiri.Core;

namespace Shantiri.GUI;

internal static class GameFolderPicker
{
    public static void Choose(FrameworkElement view, CoreSession session)
    {
        var dialog = new OpenFolderDialog { Title = "Wskaż folder Heroes V" };
        if (session.GameFolder is { IsReady: true } game)
            dialog.InitialDirectory = game.Path;
        if (dialog.ShowDialog(Window.GetWindow(view)) == true)
            session.SetGameFolder(dialog.FolderName);
    }
}
