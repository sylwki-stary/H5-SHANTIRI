using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Threading;
using Shantiri.Core;
using Shantiri.GUI;

namespace Shantiri.Host;

/// <summary>
/// Test startu z TEST_SHANTIRI.cmd: otwiera okno, każdy widok i wzornik motywu, bez folderu gry i z folderem gry utworzonym na próbę.
/// Znacznik powstaje tylko wtedy, gdy wszystko się wczytało. Ustawień użytkownika test nie czyta ani nie zmienia.
/// </summary>
internal static class StartupSmoke
{
    public static void Run(Application app, Func<string, CoreSession> createSession, string marker)
    {
        var work = marker + ".work";
        if (Directory.Exists(work))
            Directory.Delete(work, recursive: true);
        var game = Path.Combine(work, "game");
        Directory.CreateDirectory(Path.Combine(game, "data"));
        using (var archive = ZipFile.Open(Path.Combine(game, "data", "test.pak"), ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "test.txt", "Units/Test.(Model).xdb" })
            {
                using var file = new StreamWriter(archive.CreateEntry(name).Open());
                file.Write("test");
            }
        }

        // Błędne powiązanie w XAML nie zgłasza wyjątku, tylko wpis w śladzie WPF.
        var errors = new StringWriter();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(new TextWriterTraceListener(errors));

        var session = createSession(Path.Combine(work, "Data"));
        var window = new MainWindow(session);
        window.Loaded += async (_, _) =>
        {
            try
            {
                await VisitAllViews(window);
                session.SetGameFolder(game);
                await session.LibraryLoading;
                if (session.Library is not { Files.Count: 2 })
                    errors.WriteLine("Nie odczytano archiwum utworzonego na próbę.");
                await VisitAllViews(window);
                await OpenThemeSamples(window);
            }
            catch (Exception e)
            {
                errors.WriteLine(e);
            }

            var passed = errors.ToString().Length == 0;
            if (passed)
                File.WriteAllText(marker, "SHANTIRI_STARTUP_PASS");
            else
                File.WriteAllText(marker + ".errors.txt", errors.ToString());
            app.Shutdown(passed ? 0 : 1);
        };
        window.Show();
    }

    /// <summary>Wzornik używa każdego stylu, więc błąd w motywie wychodzi tutaj, zanim trafi do widoku.</summary>
    private static async Task OpenThemeSamples(MainWindow window)
    {
        var samples = new ThemeSamplesWindow { Owner = window };
        samples.Show();
        foreach (var tab in samples.Tabs.Items)
        {
            samples.Tabs.SelectedItem = tab;
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        samples.Close();
    }

    private static async Task VisitAllViews(MainWindow window)
    {
        foreach (var view in ViewCatalog.All)
        {
            window.Shell.Navigate(view.Id);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
    }
}
