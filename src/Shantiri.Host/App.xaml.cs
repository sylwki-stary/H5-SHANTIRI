using System.IO;
using System.Windows;
using Shantiri.Animation;
using Shantiri.Assets;
using Shantiri.Assets.Files;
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
        if (e.Args is ["--startup-smoke", var marker])
        {
            StartupSmoke.Run(this, CreateSession, marker);
            return;
        }

        new MainWindow(CreateSession(Path.Combine(AppContext.BaseDirectory, "Data"))).Show();
    }

    private static CoreSession CreateSession(string dataDirectory) => new(
    [
        new AssetsModule(),
        new AnimationModule(),
        new RenderModule(),
    ], new SettingsStore(dataDirectory), new GameFileReader());
}
