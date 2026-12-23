using System.IO;
using System.Windows;
using System.Windows.Threading;
using Shantiri.Animation;
using Shantiri.Assets;
using Shantiri.Core;
using Shantiri.GUI;
using Shantiri.Render;

namespace Shantiri.Host;

/// <summary>Jedyne miejsce, w którym moduły są łączone w program.</summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow(CreateSession());

        // Test startu: okno się wczytuje, powstaje plik znacznika i program się zamyka.
        if (e.Args is ["--startup-smoke", var marker])
        {
            window.Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                File.WriteAllText(marker, "SHANTIRI_STARTUP_PASS");
                Shutdown();
            });
        }

        window.Show();
    }

    private static CoreSession CreateSession() => new(
    [
        new AssetsModule(),
        new AnimationModule(),
        new RenderModule(),
    ]);
}
