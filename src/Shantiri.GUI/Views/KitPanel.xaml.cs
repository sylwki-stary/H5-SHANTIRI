using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Używa modelu z zasobów w istniejącym zestawie części albo zaczyna od niego nowy. Stan jest w <see cref="KitChoice"/>.</summary>
public partial class KitPanel : UserControl
{
    public KitPanel() => InitializeComponent();

    private KitChoice Model => (KitChoice)DataContext;
    private ShellModel Shell => ((MainWindow)Window.GetWindow(this)!).Shell;

    private void UseKit(object sender, RoutedEventArgs e)
    {
        var option = (KitOption)((FrameworkElement)sender).DataContext;
        if (Model.Model is { } model)
            Shell.Show<ModelKitView>(ViewIds.ModelKit, view => view.Use(option.Fit, model));
    }

    private void CreateKit(object sender, RoutedEventArgs e) => Create();

    private void CreateOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        Create();
    }

    private void Create()
    {
        if (Model.Take() is var (model, name, copy))
            Shell.Show<ModelKitView>(ViewIds.ModelKit, view => view.Create(model, name, copy));
    }
}
