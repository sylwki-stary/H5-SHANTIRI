using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

public partial class SettingsView : UserControl
{
    private PerformanceModel? _performance;

    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Session.PropertyChanged += SessionChanged;
            ShowGame();
            _performance = new(Session);
            Performance.DataContext = _performance;
            if (IsVisible)
                _performance.FindCards();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
                _performance?.FindCards();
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
            _ => $"Znaleziono archiwa: {string.Join(", ", game.Archives.Select(archive => archive.Name))}. Pliki gry są tylko do odczytu.",
        };
        GameText.SetResourceReference(ForegroundProperty, game is { IsReady: false } ? "ErrorText" : "SecondaryText");
    }

    private void ChooseGame(object sender, RoutedEventArgs e) => GameFolderPicker.Choose(this, Session);

    private void ShowThemeSamples(object sender, RoutedEventArgs e) =>
        new ThemeSamplesWindow { Owner = Window.GetWindow(this) }.ShowDialog();

    private void DetachGame(object sender, RoutedEventArgs e) => Session.SetGameFolder(null);
}
