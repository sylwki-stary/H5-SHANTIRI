using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Obiekt z części: drzewo powiązań i pola zaznaczonej części. Stan jest w <see cref="ObjectModel"/>.</summary>
public partial class ObjectView : UserControl, IResourceView
{
    public ObjectView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Editor.DataContext = new ObjectModel((CoreSession)DataContext);
            Model.Player.Scene.FindCamera = () => Viewport.Camera;
            Model.Player.IsVisible = IsVisible;
        };
        Viewport.Picked += source => Model.Choose(source);
        IsVisibleChanged += (_, _) =>
        {
            if (Editor.DataContext is ObjectModel model)
                model.Player.IsVisible = IsVisible;
        };
    }

    private ObjectModel Model => (ObjectModel)Editor.DataContext;
    private ShellModel Shell => ((MainWindow)Window.GetWindow(this)!).Shell;

    void IResourceView.Show(string path)
    {
        Enlarger.IsChecked = false; // Nowy plik może nie mieć podglądu, a wtedy nie byłoby czym wrócić.
        Model.Open(path);
        // Bez tego klawisze trafiałyby dalej do widoku, z którego otwarto plik.
        Dispatcher.InvokeAsync(() => Parts.Focus(), DispatcherPriority.Input);
    }

    private void OpenViewMenu(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        (button.ContextMenu.PlacementTarget, button.ContextMenu.Placement, button.ContextMenu.IsOpen) = (button, PlacementMode.Top, true);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var isLarge = Enlarger.IsChecked == true;
        if (e.Key == Key.F11 && (isLarge || Model.HasModel) || e.Key == Key.Escape && isLarge)
        {
            Enlarger.IsChecked = !isLarge;
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    // Panele tylko się chowają, więc po powrocie mają te same szerokości.
    private void ResizePreview(object sender, RoutedEventArgs e)
    {
        var isLarge = Enlarger.IsChecked == true;
        foreach (var panel in new UIElement[] { PartsPanel, LeftSplitter, MiddleSplitter, PlayerPanel, RightSplitter, DetailsPanel })
            panel.Visibility = isLarge ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(Middle, isLarge ? 0 : 2);
        Grid.SetColumnSpan(Middle, isLarge ? 5 : 1);
        Grid.SetRowSpan(Preview, isLarge ? 3 : 1);
        Viewport.Focus(); // Klawisze mogły należeć do panelu, którego już nie widać.
    }

    private void SelectPart(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is PartNode node)
            Model.Select(node);
    }

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void ShowSelectedAnimation(object sender, SelectionChangedEventArgs e)
    {
        if (Animations.SelectedItem is { } animation)
            Animations.ScrollIntoView(animation);
    }

    private void TogglePlaying(object sender, RoutedEventArgs e) => Model.Player.TogglePlaying();

    private void HoldTimeline(object sender, DragStartedEventArgs e) => Model.Player.IsHeld = true;

    private void ReleaseTimeline(object sender, DragCompletedEventArgs e) => Model.Player.IsHeld = false;

    private void OpenEffect(object sender, RoutedEventArgs e) => Model.Open(Model.Player.Effect);

    private void OpenChosen(object sender, RoutedEventArgs e)
    {
        if (Model.Chosen?.Path is { } path)
            ((IResourceView)this).Show(path);
    }

    private void ShowChosenInAssets(object sender, RoutedEventArgs e)
    {
        if (Model.Chosen?.Path is { } path)
            Shell.Show(ViewIds.Assets, path);
    }

    private void CloseChosen(object sender, RoutedEventArgs e) => Model.Choose(null);

    private void OpenAssets(object sender, RoutedEventArgs e) => Shell.Navigate(ViewIds.Assets);

    private void OpenDesigner(object sender, RoutedEventArgs e) => Shell.Show(ViewIds.Designer, Model.Roots[0].Path);

    private void ShowInAssets(object sender, RoutedEventArgs e)
    {
        if (Model.Details is { } details)
            Shell.Show(ViewIds.Assets, details.Path);
    }
}
