using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Session.PropertyChanged += SessionChanged;
            ShowGame();
        };
    }

    private CoreSession Session => (CoreSession)DataContext;

    private void SessionChanged(object? sender, PropertyChangedEventArgs e) => ShowGame();

    private void ShowGame()
    {
        var game = Session.GameFolder;
        Detach.IsEnabled = game is not null;
        GameText.Text = game switch
        {
            null => "Wskaż główny folder Heroes V, czyli ten, w którym jest katalog data.",
            { Problem: { } problem } => problem,
            _ => $"Znaleziono archiwa: {string.Join(", ", game.Archives)}. Pliki gry są tylko do odczytu.",
        };
        GameText.SetResourceReference(ForegroundProperty, game is { IsReady: false } ? "ErrorText" : "SecondaryText");
    }

    private void ChooseGame(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Wskaż folder Heroes V" };
        if (Session.GameFolder is { IsReady: true } game)
            dialog.InitialDirectory = game.Path;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            Session.SetGameFolder(dialog.FolderName);
    }

    private void DetachGame(object sender, RoutedEventArgs e) => Session.SetGameFolder(null);
}
