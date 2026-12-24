using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Plik na karcie albo na liście ostatnich i ulubionych.</summary>
internal sealed class FileEntry(string path, CoreSession session) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path => path;
    public string Name => path[(path.LastIndexOf('/') + 1)..];
    public string Folder => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

    /// <summary>Nazwa na karcie. Każda mapa to plik map.xdb, a stworzenia mają po kilka plików o tej samej nazwie, więc wtedy widać też folder.</summary>
    public string Title => IsAmbiguous || Name.Equals("map.xdb", StringComparison.OrdinalIgnoreCase)
        ? path[(Folder.LastIndexOf('/') + 1)..] : Name;

    /// <summary>Inna karta ma plik o tej samej nazwie.</summary>
    public bool IsAmbiguous
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Title)));
        }
    }

    /// <summary>Rodzaj pliku jest znany dopiero po odczytaniu spisu.</summary>
    public string Icon => session.Library?.GetFile(path) is { } file ? ResourceText.Icon(file.Kind) : "IconFile";

    /// <summary>Zawartość karty. Powstaje dopiero wtedy, gdy ktoś na nią spojrzy.</summary>
    public ObjectView? View { get; set; }

    public void Refresh() => PropertyChanged?.Invoke(this, new(nameof(Icon)));

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => Title;
}

/// <summary>Otwarte obiekty w kartach. Które są otwarte, wie <see cref="Workspace"/>, a tu są ich widoki.</summary>
public partial class ObjectTabsView : UserControl, IResourceView, IPlaceView, IStateView
{
    private const int RecentShown = 12;

    private readonly ObservableCollection<FileEntry> _tabs = [];
    private bool _isUpdating;

    public ObjectTabsView()
    {
        InitializeComponent();
        Tabs.ItemsSource = _tabs;
        DataContextChanged += (_, _) =>
        {
            Session.PropertyChanged += (_, _) =>
            {
                foreach (var tab in _tabs)
                    tab.Refresh();
            };
            ShowTabs();
        };
        // Ulubione można zmienić także w zasobach.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
                ShowFiles();
        };
    }

    public event Action? Leaving;
    public event Action? Moved;

    object? IPlaceView.Place => Session.Workspace.CurrentTab;

    private CoreSession Session => (CoreSession)DataContext;
    private ShellModel Shell => ((MainWindow)Window.GetWindow(this)!).Shell;

    // Karta mogła zostać zamknięta, a powrót otwiera ją na nowo.
    void IPlaceView.Restore(object place) => Change(Session.Workspace.Open((string)place));

    void IResourceView.Show(string path)
    {
        Change(Session.Workspace.Open(path));
        (Shown.Content as ObjectView)?.FocusParts();
    }

    void IStateView.Save() => (Shown.Content as ObjectView)?.SaveLayout();

    private void Change(Workspace workspace)
    {
        var moves = workspace.CurrentTab != Session.Workspace.CurrentTab;
        if (moves)
            Leaving?.Invoke();
        Session.Workspace = workspace;
        ShowTabs();
        if (moves)
            Moved?.Invoke();
    }

    private void ShowTabs()
    {
        var workspace = Session.Workspace;
        _isUpdating = true;
        foreach (var closed in _tabs.Where(tab => !workspace.Tabs.Contains(tab.Path)).ToArray())
        {
            _tabs.Remove(closed);
            closed.View?.Close();
        }
        foreach (var path in workspace.Tabs.Where(path => _tabs.All(tab => tab.Path != path)))
            _tabs.Add(new(path, Session));
        foreach (var tab in _tabs)
            tab.IsAmbiguous = _tabs.Any(other => other != tab && other.Name.Equals(tab.Name, StringComparison.OrdinalIgnoreCase));
        var current = _tabs.FirstOrDefault(tab => tab.Path == workspace.CurrentTab);
        Tabs.SelectedItem = current;
        _isUpdating = false;

        if (current is { View: null })
        {
            current.View = new() { DataContext = Session };
            current.View.Show(current.Path);
        }
        if (Shown.Content != current?.View)
            Shown.Content = current?.View;
        ShowFiles();
    }

    private void ShowFiles()
    {
        var workspace = Session.Workspace;
        Favorite.IsEnabled = workspace.CurrentTab is not null;
        Favorite.IsChecked = workspace.IsFavorite(workspace.CurrentTab);
        Empty.Visibility = workspace.CurrentTab is null ? Visibility.Visible : Visibility.Collapsed;
        if (workspace.CurrentTab is not null)
            return;
        FavoriteList.ItemsSource = workspace.Favorites.Select(path => new FileEntry(path, Session));
        RecentList.ItemsSource = workspace.Recent.Take(RecentShown).Select(path => new FileEntry(path, Session));
        FavoritePanel.Visibility = workspace.Favorites.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentPanel.Visibility = workspace.Recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Koniec ścieżki mówi więcej niż jej początek.</summary>
    private static string Shorten(string folder) => folder.Length > 40 ? $"…{folder[^40..]}" : folder;

    private static FileEntry EntryOf(object sender) => (FileEntry)((FrameworkElement)sender).DataContext;

    private void ShowSelectedTab(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUpdating && Tabs.SelectedItem is FileEntry tab)
            Change(Session.Workspace.Open(tab.Path));
    }

    private void CloseTab(object sender, RoutedEventArgs e) => Change(Session.Workspace.Close(EntryOf(sender).Path));

    private void CloseOtherTabs(object sender, RoutedEventArgs e) => Change(Session.Workspace.CloseOthers(EntryOf(sender).Path));

    private void CloseWithMiddleButton(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
            return;
        CloseTab(sender, e);
        e.Handled = true;
    }

    private void CopyTabPath(object sender, RoutedEventArgs e) => ClipboardText.Copy(this, EntryOf(sender).Path);

    private void OpenListed(object sender, RoutedEventArgs e) => Shell.Open(EntryOf(sender).Path);

    private void OpenAssets(object sender, RoutedEventArgs e) => Shell.Navigate(ViewIds.Assets);

    private void ToggleFavorite(object sender, RoutedEventArgs e)
    {
        if (Session.Workspace.CurrentTab is { } path)
            Session.Workspace = Session.Workspace.ToggleFavorite(path);
        ShowFiles();
    }

    private void OpenFilesMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = PlacementMode.Bottom };
        Add("Ulubione", Session.Workspace.Favorites, "Nie ma jeszcze ulubionych");
        menu.Items.Add(new Separator());
        Add("Ostatnio otwarte", Session.Workspace.Recent.Take(RecentShown), "Nie otwarto jeszcze żadnego pliku");
        menu.IsOpen = true;

        void Add(string title, IEnumerable<string> paths, string empty)
        {
            menu.Items.Add(new MenuItem { Header = title, IsEnabled = false });
            var entries = paths.Select(path => new FileEntry(path, Session)).ToArray();
            if (entries.Length == 0)
                menu.Items.Add(new MenuItem { Header = empty, IsEnabled = false });
            foreach (var entry in entries)
            {
                // Podkreślenie w nazwie pliku nie może stać się skrótem menu, dlatego nazwa jest w polu tekstowym.
                var item = new MenuItem { Header = new TextBlock { Text = entry.Title }, InputGestureText = Shorten(entry.Folder), ToolTip = entry.Path };
                item.Click += (_, _) => Shell.Open(entry.Path);
                menu.Items.Add(item);
            }
        }
    }

    /// <summary>Klawisze kart. Woła je okno, więc działają także wtedy, gdy nic w widoku nie jest zaznaczone.</summary>
    internal void HandleKeys(KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || Session.Workspace is not { CurrentTab: { } path, Tabs: var tabs })
            return;
        if (e.Key == Key.W)
            Change(Session.Workspace.Close(path));
        else if (e.Key == Key.Tab)
        {
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) == 0 ? 1 : tabs.Count - 1;
            Change(Session.Workspace.Open(tabs[(tabs.ToList().IndexOf(path) + step) % tabs.Count]));
        }
        else
            return;
        e.Handled = true;
    }
}
