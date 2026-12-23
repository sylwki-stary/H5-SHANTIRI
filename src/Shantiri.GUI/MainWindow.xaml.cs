using System.Windows;
using Shantiri.Core;
using Shantiri.Themes;

namespace Shantiri.GUI;

public partial class MainWindow : Window
{
    public MainWindow(CoreSession session)
    {
        Theme.Apply(Application.Current);
        InitializeComponent();
        Shell = new ShellModel(session);
        DataContext = Shell;
        Title = $"{ProductInfo.Name} {ProductInfo.Version}";
        SourceInitialized += (_, _) => TitleBar.UseDark(this);
    }

    public ShellModel Shell { get; }

    private void OpenSettings(object sender, RoutedEventArgs e) => Shell.Navigate(ViewIds.Settings);

    private void ShowMessageView(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Message { ViewId: { } viewId })
            Shell.Navigate(viewId);
    }
}
