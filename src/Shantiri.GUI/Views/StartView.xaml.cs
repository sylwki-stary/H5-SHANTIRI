using System.Windows;
using System.Windows.Controls;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Ekran startowy: czy folder gry jest gotowy, co w nim jest i które funkcje programu już działają.</summary>
public partial class StartView : UserControl
{
    public StartView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Session.PropertyChanged += (_, _) => ShowGame();
            ShowGame();
            ShowFeatures();
        };
    }

    private CoreSession Session => (CoreSession)DataContext;

    private void ShowGame()
    {
        var game = Session.GameFolder;
        var ready = game is { IsReady: true };

        (Summary.Text, var color) = game switch
        {
            null => ("Wskaż folder gry, żeby zacząć.", "WarningText"),
            { Problem: { } problem } => (problem, "ErrorText"),
            _ => ("Folder gry jest gotowy.", "SuccessText"),
        };
        Summary.SetResourceReference(ForegroundProperty, color);

        GamePath.Text = game?.Path ?? "Nie wskazano. Potrzebny jest główny folder Heroes V, z katalogiem data.";
        GamePath.ToolTip = game?.Path;
        Choose.Content = game is null ? "Wskaż folder" : "Zmień folder";
        Choose.SetResourceReference(StyleProperty, ready ? typeof(Button) : "PrimaryButton");
        Refresh.IsEnabled = game is not null;

        ArchiveCount.Text = Count(game?.Archives);
        ModCount.Text = Count(game?.Mods);
        MapCount.Text = Count(game?.Maps);
        ArchiveCard.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        Archives.ItemsSource = game?.Archives.Select(archive => new { archive.Name, Size = $"{archive.Size / 1048576.0:N1} MB" });

        string Count(IReadOnlyList<GameFile>? files) => ready ? $"{files!.Count:N0}" : "–";
    }

    private void ShowFeatures()
    {
        // Kolejność etapów z docs/PLAN.md: "3a" przed "3b", "4a" przed "4b".
        ModuleFeature[] features = [.. Session.Modules.SelectMany(module => module.Features).OrderBy(feature => feature.Stage, StringComparer.Ordinal)];
        Features.ItemsSource = features;
        FeatureSummary.Text = $"Działa {features.Count(feature => feature.IsReady)} z {features.Length}. Reszta powstaje według planu prac.";
    }

    private void ChooseGame(object sender, RoutedEventArgs e) => GameFolderPicker.Choose(this, Session);

    private void RefreshGame(object sender, RoutedEventArgs e) => Session.RefreshGameFolder();
}
