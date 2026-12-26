using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shantiri.GUI.Views;

/// <summary>Zakładka projektu, a bez znacznika ekran startowy.</summary>
internal sealed record ProjectTab(string? Id, string Name, string Icon, bool IsChanged)
{
    public static ProjectTab Start { get; } = new(null, "Projekty", "IconStart", false);

    public bool IsProject => Id is not null;

    /// <summary>Gwiazdka znaczy, że projekt ma zmiany, których nie ma w modzie.</summary>
    public string Title => IsChanged ? $"{Name} *" : Name;
    public string About => !IsProject ? "Nowy projekt i lista twoich projektów" : IsChanged ? $"{Name}. Projekt ma zmiany, których nie ma jeszcze w modzie." : Name;

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => Title;
}

/// <summary>Pasek zakładek projektów, wspólny dla projektantów.</summary>
public partial class ProjectTabs : UserControl
{
    private bool _isShowing;

    public ProjectTabs() => InitializeComponent();

    /// <summary>Użytkownik wybrał projekt albo, przy null, ekran startowy.</summary>
    internal event Action<string?>? Chosen;

    internal event Action<string>? Closed;

    internal void Show(IEnumerable<ProjectTab> projects, string? current)
    {
        ProjectTab[] tabs = [ProjectTab.Start, .. projects];
        _isShowing = true;
        if (Tabs.ItemsSource is not ProjectTab[] shown || !shown.SequenceEqual(tabs))
            Tabs.ItemsSource = tabs;
        Tabs.SelectedItem = tabs.FirstOrDefault(tab => tab.Id == current);
        _isShowing = false;
    }

    private void Choose(object sender, SelectionChangedEventArgs e)
    {
        if (!_isShowing && Tabs.SelectedItem is ProjectTab tab)
            Chosen?.Invoke(tab.Id);
    }

    private void CloseTab(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ProjectTab { Id: { } id })
            Closed?.Invoke(id);
    }

    private void CloseWithMiddleButton(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
            return;
        CloseTab(sender, e);
        e.Handled = true;
    }

    /// <summary>Klawisze zakładek, te same co w widoku Obiekt.</summary>
    internal void HandleKeys(KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || Tabs.ItemsSource is not ProjectTab[] tabs)
            return;
        var id = (Tabs.SelectedItem as ProjectTab)?.Id;
        if (e.Key == Key.W && id is not null)
            Closed?.Invoke(id);
        else if (e.Key == Key.Tab)
        {
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) == 0 ? 1 : tabs.Length - 1;
            Chosen?.Invoke(tabs[(Array.FindIndex(tabs, tab => tab.Id == id) + step) % tabs.Length].Id);
        }
        else
            return;
        e.Handled = true;
    }
}
