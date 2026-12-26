using System.IO;
using System.Windows;
using Shantiri.Animation;
using Shantiri.Animation.Clips;
using Shantiri.Animation.Moves;
using Shantiri.Assets;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Kits;
using Shantiri.Assets.Moves;
using Shantiri.Core;
using Shantiri.GUI;
using Shantiri.Render;
using Shantiri.Render.Models;
using Shantiri.Render.Sound;

namespace Shantiri.Host;

/// <summary>Jedyne miejsce, w którym moduły są łączone w program.</summary>
public partial class App : Application
{
    private static readonly ModelRenderer Renderer = new();
    private static readonly SoundPlayer Sounds = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--startup-smoke", var marker])
        {
            StartupSmoke.Run(this, CreateSession, marker);
            return;
        }

        if (e.Args is ["--check-game", var output, .. var game])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Task.Run(() => GameCheckRun.Run(output, game.FirstOrDefault(), new GameFileReader(), Renderer, new ClipAnimator(), CreateExchange()))
                .ContinueWith(run => Shutdown(run.Result), TaskScheduler.FromCurrentSynchronizationContext());
            return;
        }

        new MainWindow(CreateSession(Path.Combine(AppContext.BaseDirectory, "Data"))).Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Renderer.Dispose();
        Sounds.Dispose();
        base.OnExit(e);
    }

    private static CoreSession CreateSession(string dataDirectory) => new(
    [
        new AssetsModule(),
        new AnimationModule(),
        new RenderModule(),
    ], new SettingsStore(dataDirectory), new GameFileReader(), Renderer, new ClipAnimator(), Sounds, CreateExchange(),
        new ModelDesigner(new ClipAnimator(), PictureReader.Read), new MoveStudio(new MoveShaper()));

    private static ModelExchange CreateExchange() => new(new ClipAnimator(), PictureReader.Read);
}
