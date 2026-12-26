using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zakładka projektu, a bez znacznika ekran startowy.</summary>
internal sealed record ProjectTab(string? Id, string Name, bool IsChanged)
{
    public bool IsProject => Id is not null;
    public string Icon => IsProject ? "IconMapObject" : "IconStart";

    /// <summary>Gwiazdka znaczy, że projekt ma zmiany, których nie ma w modzie.</summary>
    public string Title => IsChanged ? $"{Name} *" : Name;
    public string About => !IsProject ? "Nowy projekt, istniejące obiekty i lista twoich projektów" : IsChanged ? $"{Name}. Projekt ma zmiany, których nie ma jeszcze w modzie." : Name;

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => Title;
}

/// <summary>Składa własne obiekty mapy z klocków, każdy w osobnym projekcie. Stan jest w <see cref="MapObjectModel"/>.</summary>
public partial class MapObjectView : UserControl, IResourceView, IPlaceView, IStateView
{
    private bool _isShowingTabs;
    private Window? _window;

    public MapObjectView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            var session = (CoreSession)DataContext;
            PanelSizes.Restore(session, ("mapobject.templates", ProjectColumn), ("mapobject.block", BlockColumn));
            Designer.DataContext = new MapObjectModel(session) { FindColor = FindColor };
            _ = new LibrarySelection(LibraryItems, Model.Library);
            Model.Player.IsVisible = IsVisible;
            Model.ProjectsChanged += ShowTabs;
            Model.Leaving += () => Leaving?.Invoke();
            Model.Moved += () => Moved?.Invoke();
            ShowTabs();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (Designer.DataContext is not MapObjectModel model)
                return;
            model.Player.IsVisible = IsVisible;
            // Elementy projektu dokłada się w zasobach.
            if (IsVisible)
                model.ShowShelf();
        };
        // Po powrocie z programu graficznego widać już zmieniony plik.
        Loaded += (_, _) =>
        {
            _window?.Activated -= ReadFolder;
            _window = Window.GetWindow(this);
            _window!.Activated += ReadFolder;
        };
        Unloaded += (_, _) => _window?.Activated -= ReadFolder;
    }

    public event Action? Leaving;
    public event Action? Moved;

    // Pusty tekst to ekran startowy, bo null znaczyłby, że widok nie ma miejsca do zapamiętania.
    object IPlaceView.Place => Session.Projects.CurrentId ?? "";

    void IPlaceView.Restore(object place) => Model.Go((string)place is { Length: > 0 } id ? id : null);

    private CoreSession Session => (CoreSession)DataContext;
    private ShellModel Shell => ((MainWindow)Window.GetWindow(this)!).Shell;

    private MapObjectModel Model => (MapObjectModel)Designer.DataContext;

    void IResourceView.Show(string path) => Model.Show(path);

    /// <summary>Przechodzi do projektu.</summary>
    internal void Open(string id) => Model.Go(id);

    /// <summary>Zaczyna projekt od obiektu mapy, a z innym plikiem od czystego opisu, w którym ten plik już jest.</summary>
    internal void Create(string name, MapObjectType type, ResourceFile file)
    {
        if (file.ObjectType == type.Name)
            Model.Create(name, type.Name, file.Path);
        else
            Model.Create(name, type, file);
    }

    void IStateView.Save()
    {
        Model.Finish();
        PanelSizes.Save(Session, ("mapobject.templates", ProjectColumn.ActualWidth), ("mapobject.block", BlockColumn.ActualWidth));
    }

    private void ShowTabs()
    {
        ProjectTab[] tabs = [new(null, "Projekty", false), .. Session.Projects.Open.Select(project => new ProjectTab(project.Id, project.Name, project.Design is not null))];
        _isShowingTabs = true;
        if (Tabs.ItemsSource is not ProjectTab[] shown || !shown.SequenceEqual(tabs))
            Tabs.ItemsSource = tabs;
        Tabs.SelectedItem = tabs.FirstOrDefault(tab => tab.Id == Session.Projects.CurrentId);
        _isShowingTabs = false;
    }

    private void ShowSelectedTab(object sender, SelectionChangedEventArgs e)
    {
        if (!_isShowingTabs && Tabs.SelectedItem is ProjectTab tab)
            Model.Go(tab.Id);
    }

    private void CloseTab(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ProjectTab { Id: { } id })
            Model.Close(id);
    }

    private void CloseWithMiddleButton(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
            return;
        CloseTab(sender, e);
        e.Handled = true;
    }

    /// <summary>Klawisze zakładek, te same co w widoku Obiekt. Woła je okno.</summary>
    internal void HandleKeys(KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || Tabs.ItemsSource is not ProjectTab[] tabs)
            return;
        var id = Session.Projects.CurrentId;
        if (e.Key == Key.W && id is not null)
            Model.Close(id);
        else if (e.Key == Key.Tab)
        {
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) == 0 ? 1 : tabs.Length - 1;
            Model.Go(tabs[(Array.FindIndex(tabs, tab => tab.Id == id) + step) % tabs.Length].Id);
        }
        else
            return;
        e.Handled = true;
    }

    private void CreateProject(object sender, RoutedEventArgs e) => Model.Start.Create();

    private void CopyObject(object sender, RoutedEventArgs e) => Model.Start.Copy();

    private void CreateOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        if (sender == NewNameBox)
            Model.Start.Create();
        else
            Model.Start.Copy();
        e.Handled = true;
    }

    private void CopyClickedObject(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(sender, e))
            Model.Start.Copy();
    }

    private void OpenProject(object sender, RoutedEventArgs e)
    {
        if (Model.Start.Selected is { } row)
            Model.Go(row.Id);
    }

    private void OpenClickedProject(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(sender, e))
            OpenProject(sender, e);
    }

    private void RemoveProject(object sender, RoutedEventArgs e)
    {
        if (Model.Start.Selected is { } row
            && MessageBox.Show(Window.GetWindow(this)!, $"Usunąć projekt „{row.Name}” razem ze zmianami, których nie ma w modzie, i z lokalnymi kopiami plików? Tego nie da się cofnąć. Obiekt zapisany już w modzie zostanie.",
                ProductInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            Model.Remove(row.Id);
    }

    private void InsertShelf(object sender, RoutedEventArgs e) => Model.InsertShelf();

    private void InsertClicked(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(sender, e))
            Model.InsertShelf();
    }

    private void OpenShelf(object sender, RoutedEventArgs e)
    {
        if (Model.SelectedShelf is { } row)
            Shell.Show(ViewIds.Assets, row.Path);
    }

    private void RemoveShelf(object sender, RoutedEventArgs e) => Model.RemoveShelf();

    private void OpenAssets(object sender, RoutedEventArgs e) => Shell.Navigate(ViewIds.Assets);

    private void RemoveValue(object sender, RoutedEventArgs e)
    {
        var value = (PropertyValue)((FrameworkElement)sender).DataContext;
        value.Editor.Remove(value.Index);
    }

    /// <summary>Podwójne kliknięcie paska przewijania albo pustego miejsca nic nie otwiera.</summary>
    private static bool IsOnItem(object list, MouseButtonEventArgs e) =>
        e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement((ItemsControl)list, (DependencyObject)e.OriginalSource) is not null;

    // Te same kolory ma plansza, więc pole łatwo znaleźć w podglądzie.
    private Vector3 FindColor(TileColor kind)
    {
        var color = ((SolidColorBrush)FindResource(kind switch { TileColor.Blocked => "TileBlocked", TileColor.Entry => "TileEntry", _ => "TileHole" })).Color;
        return new Vector3(color.R, color.G, color.B) / 255;
    }

    /// <summary>Przewija listę do pozycji, którą zaznaczył program.</summary>
    private void ShowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list)
            list.ScrollIntoView(item);
    }

    private void Undo(object sender, RoutedEventArgs e) => Model.Undo();

    private void Redo(object sender, RoutedEventArgs e) => Model.Redo();

    private void Save(object sender, RoutedEventArgs e) => Model.Save();

    private void Fit(object sender, RoutedEventArgs e) => Model.Fit();

    private void ShowMotion(object sender, RoutedEventArgs e) => Model.ShowMotion((MotionRow)((FrameworkElement)sender).DataContext);

    private void RemoveBlock(object sender, RoutedEventArgs e) => Model.RemoveBlock();

    private void ReadFolder(object? sender, EventArgs e)
    {
        if (IsVisible)
            Model.ReadFolder();
    }

    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        if (Model.FolderPath is not { } path)
            return;
        try
        {
            Directory.CreateDirectory(path);
            using var process = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception problem) when (problem is Win32Exception or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(_window!, $"Nie otwarto folderu. Jest tutaj: {path}", ProductInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PickFile(object sender, RoutedEventArgs e)
    {
        var type = Model.Assets.Type;
        var dialog = new OpenFileDialog
        {
            Title = $"Wskaż plik dla: {type}",
            Filter = type switch
            {
                "Texture" => "Obrazy i tekstury|*.dds;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.xdb",
                "Model" => "Modele|*.glb;*.xdb",
                "Sound" => "Nagrania i dźwięki gry|*.wav;*.ogg;*.xdb",
                _ => $"Plik XDB z obiektem {type}|*.xdb",
            },
        };
        if (dialog.ShowDialog(_window) == true)
            Model.ImportFile(dialog.FileName);
    }

    private void InsertLibrary(object sender, RoutedEventArgs e) => Model.InsertLibrary();

    private void InsertLibraryWithMouse(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(LibraryItems, (DependencyObject)e.OriginalSource) is ListBoxItem)
            Model.InsertLibrary();
    }

    private void CopyBranch(object sender, RoutedEventArgs e) => Model.CopyBranch();

    private void RestoreFile(object sender, RoutedEventArgs e) => Model.RestoreFile();

    private void ShowFile(object sender, RoutedEventArgs e)
    {
        if (Model.SelectedFile is { } file)
            Shell.Show(ViewIds.Assets, file.Path);
    }

    private void TakeTiles(object sender, RoutedEventArgs e) => Model.TakeTiles();

    private void PressTile(object sender, RoutedEventArgs e) => Model.Press(((TileCell)((FrameworkElement)sender).DataContext).Tile);

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void TogglePlaying(object sender, RoutedEventArgs e) => Model.Player.TogglePlaying();

    private void HoldTimeline(object sender, DragStartedEventArgs e) => Model.Player.IsHeld = true;

    private void ReleaseTimeline(object sender, DragCompletedEventArgs e) => Model.Player.IsHeld = false;
}
