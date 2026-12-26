using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Shantiri.Core;
using Shantiri.GUI.Views;
using Shantiri.Themes;

namespace Shantiri.GUI;

public partial class MainWindow : Window
{
    private readonly CoreSession _session;

    public MainWindow(CoreSession session)
    {
        _session = session;
        Theme.Apply(Application.Current);
        InitializeComponent();
        Shell = new ShellModel(session);
        DataContext = Shell;
        Title = $"{ProductInfo.Name} {ProductInfo.Version}";
        RestorePlace(session.Workspace.Window);
        SourceInitialized += (_, _) => TitleBar.UseDark(this);
    }

    public ShellModel Shell { get; }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;
        Shell.Save();
        if (RestoreBounds is { IsEmpty: false } place)
            _session.Workspace = _session.Workspace with
            {
                Window = new(place.Left, place.Top, place.Width, place.Height, WindowState == WindowState.Maximized),
            };
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey is (Key.Left or Key.Right))
            (e.SystemKey == Key.Left ? (Action)Shell.GoBack : Shell.GoForward)();
        else
        {
            (Shell.Content as ObjectTabsView)?.HandleKeys(e);
            (Shell.Content as MapObjectView)?.HandleKeys(e);
            (Shell.Content as MovesView)?.HandleKeys(e);
            base.OnPreviewKeyDown(e);
            return;
        }
        e.Handled = true;
    }

    /// <summary>Boczne przyciski myszy działają jak w przeglądarce internetowej.</summary>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2)
        {
            (e.ChangedButton == MouseButton.XButton1 ? (Action)Shell.GoBack : Shell.GoForward)();
            e.Handled = true;
        }
        base.OnPreviewMouseDown(e);
    }

    /// <summary>Okno wraca tam, gdzie było, o ile ten monitor nadal jest podłączony.</summary>
    private void RestorePlace(WindowPlace? place)
    {
        if (place is null)
            return;
        var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // Tyle paska tytułu musi być widać, żeby dało się okno złapać.
        if (!screens.Contains(new Rect(place.Left + 40, place.Top + 10, 100, 10)))
            return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (place.Left, place.Top, Math.Max(place.Width, MinWidth), Math.Max(place.Height, MinHeight));
        if (place.IsMaximized)
            WindowState = WindowState.Maximized;
    }

    private void GoBack(object sender, RoutedEventArgs e) => Shell.GoBack();

    private void GoForward(object sender, RoutedEventArgs e) => Shell.GoForward();

    private void OpenSettings(object sender, RoutedEventArgs e) => Shell.Navigate(ViewIds.Settings);

    private void ShowMessageView(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Message { ViewId: { } viewId })
            Shell.Navigate(viewId);
    }
}
