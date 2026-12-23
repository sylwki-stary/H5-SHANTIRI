using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
            Model.Player.IsVisible = IsVisible;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (Editor.DataContext is ObjectModel model)
                model.Player.IsVisible = IsVisible;
        };
    }

    private ObjectModel Model => (ObjectModel)Editor.DataContext;
    private ShellModel Shell => ((MainWindow)Window.GetWindow(this)!).Shell;

    void IResourceView.Show(string path) => Model.Open(path);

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

    private void OpenAssets(object sender, RoutedEventArgs e) => Shell.Navigate(ViewIds.Assets);

    private void OpenDesigner(object sender, RoutedEventArgs e) => Shell.Show(ViewIds.Designer, Model.Roots[0].Path);

    private void ShowInAssets(object sender, RoutedEventArgs e)
    {
        if (Model.Details is { } details)
            Shell.Show(ViewIds.Assets, details.Path);
    }
}
