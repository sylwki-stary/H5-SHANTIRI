using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Przeglądarka zasobów. Stan i logika są w <see cref="AssetsModel"/>, tutaj tylko mysz, klawiatura i schowek.</summary>
public partial class AssetsView : UserControl, IResourceView
{
    private GridLength _inspectorWidth = new(290);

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
            };
            Browser.DataContext = model;
            MarkSortedColumn();
        };
        Files.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(SortByColumn));
    }

    void IResourceView.Show(string path) => Model.Reveal(path);

    private AssetsModel Model => (AssetsModel)Browser.DataContext;

    private void GoBack(object sender, RoutedEventArgs e) => Model.GoBack();

    private void GoForward(object sender, RoutedEventArgs e) => Model.GoForward();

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

    /// <summary>Folder otwiera tutaj, plik XDB w widoku Obiekt, a inny znaleziony plik pokazuje w jego folderze.</summary>
    private void Open(ResourceRow row)
    {
        if (row.File is not { } file)
            Model.GoTo(row.Location);
        else if (row.IsObject)
            ((MainWindow)Window.GetWindow(this)!).Shell.Show(ViewIds.GameObject, file.Path);
        else if (Model.CanRevealSelected)
            Model.Reveal(file, Model.Location.Source);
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
        if (Files.SelectedItem is { } row)
            Files.ScrollIntoView(row);
    }

    private void CopyPath(object sender, RoutedEventArgs e)
    {
        if (Model.Details.Path is not { } path)
            return;
        try
        {
            Clipboard.SetText(path);
        }
        catch (ExternalException)
        {
            MessageBox.Show(Window.GetWindow(this)!, "Schowek jest zajęty przez inny program. Spróbuj ponownie.", ProductInfo.Name);
        }
    }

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
            Key.Left when alt => Model.GoBack,
            Key.Right when alt => Model.GoForward,
            Key.Up when alt => Model.GoUp,
            Key.Back when Files.IsKeyboardFocusWithin => Model.GoUp,
            Key.F5 => Model.Reload,
            Key.F when Keyboard.Modifiers == ModifierKeys.Control => () =>
            {
                Search.Focus();
                Search.SelectAll();
            },
            Key.C when Keyboard.Modifiers == ModifierKeys.Control && Files.IsKeyboardFocusWithin => () => CopyPath(sender, e),
            Key.Enter when Files.IsKeyboardFocusWithin && Model.Selected is { } row => () => Open(row),
            _ => null,
        };
        if (action is null)
            return;
        action();
        e.Handled = true;
    }
}
