using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Dodaje plik do istniejącego projektu albo zaczyna od niego nowy. Stan jest w <see cref="ProjectChoice"/>.</summary>
public partial class ProjectPanel : UserControl
{
    public ProjectPanel() => InitializeComponent();

    private ProjectChoice Model => (ProjectChoice)DataContext;
    private ShellModel Shell => ((MainWindow)Window.GetWindow(this)!).Shell;

    private void OpenProject(object sender, RoutedEventArgs e)
    {
        var id = ((ProjectOption)((FrameworkElement)sender).DataContext).Id;
        Shell.Show<MapObjectView>(ViewIds.MapObject, view => view.Open(id));
    }

    private void CreateProject(object sender, RoutedEventArgs e) => Create();

    private void CreateOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        Create();
    }

    private void Create()
    {
        if (Model.Take() is var (name, type, file))
            Shell.Show<MapObjectView>(ViewIds.MapObject, view => view.Create(name, type, file));
    }

    private void OpenUnit(object sender, RoutedEventArgs e) => Shell.Show(ViewIds.ModelKit, Model.File!.Path);
}
