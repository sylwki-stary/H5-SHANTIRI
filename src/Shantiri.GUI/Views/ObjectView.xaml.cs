using System.Windows;
using System.Windows.Controls;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Obiekt z części: drzewo powiązań i pola zaznaczonej części. Stan jest w <see cref="ObjectModel"/>.</summary>
public partial class ObjectView : UserControl, IResourceView
{
    public ObjectView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Editor.DataContext = new ObjectModel((CoreSession)DataContext);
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

    private void OpenAssets(object sender, RoutedEventArgs e) => Shell.Navigate(ViewIds.Assets);

    private void ShowInAssets(object sender, RoutedEventArgs e)
    {
        if (Model.Details is { } details)
            Shell.Show(ViewIds.Assets, details.Path);
    }
}
