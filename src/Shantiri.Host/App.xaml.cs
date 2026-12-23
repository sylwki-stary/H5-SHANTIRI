using System.IO;
using System.Windows;
using System.Windows.Threading;
using Shantiri.Animation;
using Shantiri.Core;
using Shantiri.Effects;
using Shantiri.Files;
using Shantiri.Geometry;
using Shantiri.GUI;
using Shantiri.Lighting;
using Shantiri.Materials;
using Shantiri.Rendering;
using Shantiri.Resources;
using Shantiri.Scene;
using Shantiri.Terrain;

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
        new FilesModule(),
        new ResourcesModule(),
        new GeometryModule(),
        new MaterialsModule(),
        new AnimationModule(),
        new SceneModule(),
        new LightingModule(),
        new EffectsModule(),
        new TerrainModule(),
        new RenderingModule(),
    ]);
}
