using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Przeglądarka zasobów. Stan i logika są w <see cref="AssetsModel"/>, tutaj tylko mysz, klawiatura i schowek.</summary>
public partial class AssetsView : UserControl, IResourceView, IPlaceView, IStateView
{
    private GridLength _inspectorWidth = new(290);
    private IReadOnlyList<ResourceRow>? _shownRows;
    private ResourceLocation? _shownLocation;

    public AssetsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            var model = new AssetsModel((CoreSession)DataContext);
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AssetsModel.Order))
                    MarkSortedColumn();
                else if (e.PropertyName is null)
                    ShowTopOfNewFolder();
            };
            model.Leaving += () => Leaving?.Invoke();
            model.Moved += () => Moved?.Invoke();
            Browser.DataContext = model;
            RestoreLayout();
            MarkSortedColumn();
        };
        // Projekty i zestawy zmieniają się w projektantach.
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible || Browser.DataContext is not AssetsModel model)
                return;
            model.Projects.Refresh();
            model.Kits.Refresh();
        };
        Files.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(SortByColumn));
    }

    public event Action? Leaving;
    public event Action? Moved;

    object IPlaceView.Place => Model.Place;

    void IPlaceView.Restore(object place) => Model.Restore((BrowserPlace)place);

    void IResourceView.Show(string path) => Model.Reveal(path);

    private CoreSession Session => (CoreSession)DataContext;

    private void RestoreLayout()
    {
        var state = Session.Workspace.Browser;
        PanelSizes.Restore(Session, ("assets.folders", FoldersColumn), ("assets.inspector", InspectorColumn));
        for (var i = 0; i < Columns.Columns.Count; i++)
            if (Session.Workspace.Sizes.TryGetValue($"assets.column{i}", out var width) && width >= 20)
                Columns.Columns[i].Width = width;
        TilesToggle.IsChecked = state.ShowsTiles;
        ToggleTiles(this, null!);
        InspectorToggle.IsChecked = !state.HidesInspector;
        if (state.HidesInspector)
            ToggleInspector(this, null!);
    }

    void IStateView.Save()
    {
        var isInspectorHidden = InspectorToggle.IsChecked != true;
        PanelSizes.Save(Session, [("assets.folders", FoldersColumn.ActualWidth), ("assets.inspector", isInspectorHidden ? _inspectorWidth.Value : InspectorColumn.ActualWidth),
            .. Columns.Columns.Select((column, i) => ($"assets.column{i}", column.ActualWidth))]);
        Session.Workspace = Session.Workspace with
        {
            Browser = Model.Save(Session.Workspace.Browser) with { ShowsTiles = TilesToggle.IsChecked == true, HidesInspector = isInspectorHidden },
        };
    }

    /// <summary>Widoczna lista: tabela albo kafelki. Obie pokazują te same wiersze i to samo zaznaczenie.</summary>
    private ListBox List => TilesToggle.IsChecked == true ? Tiles : Files;

    private AssetsModel Model => (AssetsModel)Browser.DataContext;

    private void GoUp(object sender, RoutedEventArgs e) => Model.GoUp();

    private void Reload(object sender, RoutedEventArgs e) => Model.Reload();

    private void ClearFilters(object sender, RoutedEventArgs e) => Model.ClearFilters();

    private void SearchEverywhere(object sender, RoutedEventArgs e) => Model.SearchEverywhere();

    private void OpenCrumb(object sender, RoutedEventArgs e) => Model.GoTo((ResourceLocation)((FrameworkElement)sender).DataContext);

    private void OpenSelected(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is { } row)
            Open(row);
    }

    private void RevealSelected(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is { File: { } file })
            Model.Reveal(file, Model.Location.Source);
    }

    private void RevealUser(object sender, RoutedEventArgs e) => Model.Reveal((string)((Button)sender).Tag);

    private void OpenClickedRow(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ResourceRow row)
            Open(row);
    }

    /// <summary>Folder otwiera tutaj, obiekt i dane modelu w widoku Obiekt, a inny znaleziony plik pokazuje w jego folderze.</summary>
    private void Open(ResourceRow row)
    {
        if (row.File is not { } file)
            Model.GoTo(row.Location);
        else if (row.IsObject)
            ((MainWindow)Window.GetWindow(this)!).Shell.Show(ViewIds.GameObject, file.Path);
        else if (Model.CanRevealSelected)
            Model.Reveal(file, Model.Location.Source);
    }

    private void AddToDesigner(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is { File: { } file })
            ((MainWindow)Window.GetWindow(this)!).Shell.Show(ViewIds.Designer, file.Path);
    }

    private void OpenTreeFolder(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is FolderNode node)
            Model.GoTo(node.Location);
    }

    // Świeżo rozwinięta gałąź nie ma jeszcze położenia, dlatego przewijamy dopiero po ułożeniu drzewa.
    private void ShowTreeItem(object sender, RoutedEventArgs e) =>
        Dispatcher.InvokeAsync(((FrameworkElement)e.OriginalSource).BringIntoView, DispatcherPriority.Background);

    private void ShowPathEnd(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentWidthChange != 0 || e.ViewportWidthChange != 0)
            ((ScrollViewer)sender).ScrollToRightEnd();
    }

    private void ShowSelectedRow(object sender, SelectionChangedEventArgs e)
    {
        if (sender == List && List.SelectedItem is { } row)
            List.ScrollIntoView(row);
    }

    private void ToggleTiles(object sender, RoutedEventArgs e)
    {
        Tiles.Visibility = TilesToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Files.Visibility = TilesToggle.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        List.UpdateLayout();
        ShowSelectedRow(List, null!);
    }

    private void ShowTopOfNewFolder()
    {
        if (Model.Rows == _shownRows)
            return;
        _shownRows = Model.Rows;
        if (Model.Location == _shownLocation)
            return;
        _shownLocation = Model.Location;
        if (Model.Selected is null && Model.Rows.Count > 0)
            List.ScrollIntoView(Model.Rows[0]);
    }

    /// <summary>Strzałki między kafelkami. Lista sama nie zna kafelków, których jeszcze nie utworzyła.</summary>
    private bool MoveInTiles(Key key)
    {
        if (!Tiles.IsKeyboardFocusWithin || Keyboard.Modifiers != ModifierKeys.None || Model.Rows.Count == 0 || FindTilePanel(Tiles) is not { } panel)
            return false;
        var current = Tiles.SelectedIndex;
        int? next = key switch
        {
            Key.Left => current - 1,
            Key.Right => current + 1,
            Key.Up => current - panel.Columns,
            Key.Down => current < 0 ? 0 : current + panel.Columns,
            Key.PageUp => current - panel.Columns * panel.VisibleRows,
            Key.PageDown => current + panel.Columns * panel.VisibleRows,
            Key.Home => 0,
            Key.End => Model.Rows.Count - 1,
            _ => null,
        };
        if (next is not { } index)
            return false;
        // W górę i w dół zostajemy w tej samej kolumnie, dopóki jest tam kafelek.
        if (key is Key.Up && index < 0)
            index = Math.Max(current, 0);
        Tiles.SelectedIndex = Math.Clamp(index, 0, Model.Rows.Count - 1);
        Tiles.UpdateLayout();
        (Tiles.ItemContainerGenerator.ContainerFromIndex(Tiles.SelectedIndex) as UIElement)?.Focus();
        return true;
    }

    private static TilePanel? FindTilePanel(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as TilePanel ?? FindTilePanel(child)) is { } panel)
                return panel;
        }
        return null;
    }

    private void ToggleFavorite(object sender, RoutedEventArgs e) => Model.ToggleFavorite();

    private void ShowProjects(object sender, RoutedEventArgs e)
    {
        Model.Projects.IsOpen = true;
        ShowPanel(ProjectPanel, e);
    }

    private void ShowKits(object sender, RoutedEventArgs e)
    {
        Model.Kits.IsOpen = true;
        ShowPanel(KitPanel, e);
    }

    /// <summary>Oba panele są w inspektorze, a ten można schować.</summary>
    private void ShowPanel(FrameworkElement panel, RoutedEventArgs e)
    {
        if (InspectorToggle.IsChecked != true)
        {
            InspectorToggle.IsChecked = true;
            ToggleInspector(panel, e);
        }
        panel.UpdateLayout();
        panel.BringIntoView();
    }

    private void CopyPath(object sender, RoutedEventArgs e)
    {
        if (Model.Details.Path is { } path)
            ClipboardText.Copy(this, path);
    }

    private void SaveCopy(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is { File: { } file })
        {
            SaveVersion(file, file.Chosen ?? file.Versions.FirstOrDefault(version => version.Source == Model.Location.Source) ?? file.Winner);
            return;
        }
        var folder = Model.Selected?.Location ?? Model.Location;
        var dialog = new OpenFolderDialog { Title = $"Gdzie zapisać kopię folderu {folder.Name}" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true && IsAllowed(dialog.FolderName))
            _ = Model.SaveFolderAsync(folder, dialog.FolderName);
    }

    private void ChooseVersion(object sender, RoutedEventArgs e) => Model.ChooseVersion((ResourceVersion)((FrameworkElement)sender).Tag);

    private void ClearChosenVersions(object sender, RoutedEventArgs e) => Model.ClearChosenVersions();

    private void SaveVersion(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is { File: { } file })
            SaveVersion(file, (ResourceVersion)((Button)sender).Tag);
    }

    private void SaveVersion(ResourceFile file, ResourceVersion version)
    {
        var dialog = new SaveFileDialog { Title = $"Kopia ze źródła {version.Source.Name}", FileName = file.Name, Filter = "Wszystkie pliki|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true && IsAllowed(dialog.FileName))
            _ = Model.SaveCopyAsync(file, version, dialog.FileName);
    }

    private bool IsAllowed(string path)
    {
        if (Model.CheckTarget(path) is not { } problem)
            return true;
        MessageBox.Show(Window.GetWindow(this)!, problem, ProductInfo.Name);
        return false;
    }

    private void StopCopying(object sender, RoutedEventArgs e) => Model.StopCopying();

    private void ToggleInspector(object sender, RoutedEventArgs e)
    {
        var show = InspectorToggle.IsChecked == true;
        if (!show)
            _inspectorWidth = InspectorColumn.Width;
        InspectorColumn.MinWidth = show ? 200 : 0;
        InspectorColumn.Width = show ? _inspectorWidth : new(0);
        InspectorSplitter.Visibility = Inspector.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SortByColumn(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is GridViewColumnHeader { Column: { } column })
            Model.SortBy((ResourceOrder)Columns.Columns.IndexOf(column));
    }

    /// <summary>Kolejność kolumn w XAML odpowiada wartościom <see cref="ResourceOrder"/>.</summary>
    private void MarkSortedColumn()
    {
        string[] titles = ["Nazwa", "Rodzaj", "Pochodzenie", "Wersje", "Rozmiar"];
        for (var i = 0; i < titles.Length; i++)
            Columns.Columns[i].Header = new { Title = titles[i], Icon = (int)Model.Order != i ? null : Model.Descending ? "IconDown" : "IconUp" };
    }

    private void HandleKeys(object sender, KeyEventArgs e)
    {
        var alt = Keyboard.Modifiers == ModifierKeys.Alt;
        Action? action = (e.Key == Key.System ? e.SystemKey : e.Key) switch
        {
            Key.Up when alt => Model.GoUp,
            Key.Back when List.IsKeyboardFocusWithin => Model.GoUp,
            Key.F5 => Model.Reload,
            Key.F when Keyboard.Modifiers == ModifierKeys.Control => () =>
            {
                Search.Focus();
                Search.SelectAll();
            },
            Key.C when Keyboard.Modifiers == ModifierKeys.Control && List.IsKeyboardFocusWithin => () => CopyPath(sender, e),
            Key.Enter when List.IsKeyboardFocusWithin && Model.Selected is { } row => () => Open(row),
            _ => null,
        };
        if (action is null)
        {
            e.Handled = MoveInTiles(e.Key);
            return;
        }
        action();
        e.Handled = true;
    }
}
