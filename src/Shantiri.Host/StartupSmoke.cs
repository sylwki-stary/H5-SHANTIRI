using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Shantiri.Core;
using Shantiri.GUI;
using Shantiri.GUI.Views;

namespace Shantiri.Host;

/// <summary>
/// Test startu z TEST_SHANTIRI.cmd: otwiera okno, każdy widok i wzornik motywu, bez folderu gry i z folderem gry utworzonym na próbę.
/// Znacznik powstaje tylko wtedy, gdy wszystko się wczytało. Ustawień użytkownika test nie czyta ani nie zmienia.
/// </summary>
internal static class StartupSmoke
{
    private const string TestObject = "Units/Test.(Model).xdb";
    private const string TestTexture = "Units/test.dds";
    private const string TestGeometry = "bin/Geometries/00000000-0000-0000-0000-000000000001";
    private const string TestClip = "bin/animations/00000000-0000-0000-0000-000000000002";

    public static void Run(Application app, Func<string, CoreSession> createSession, string marker)
    {
        var work = marker + ".work";
        if (Directory.Exists(work))
            Directory.Delete(work, recursive: true);
        var game = Path.Combine(work, "game");
        Directory.CreateDirectory(Path.Combine(game, "data"));
        using (var archive = ZipFile.Open(Path.Combine(game, "data", "test.pak"), ZipArchiveMode.Create))
        {
            Add("test.txt", "test");
            Add(TestObject, """
                <Model>
                  <Size><x>1</x><y>2</y></Size>
                  <Geometry href="#n:inline(Geometry)" id="g"><Geometry><uid>00000000-0000-0000-0000-000000000001</uid><NumMeshes>1</NumMeshes></Geometry></Geometry>
                  <Animations>
                    <Item href="#n:inline(BasicSkelAnim)" id="b"><BasicSkelAnim><uid>00000000-0000-0000-0000-000000000002</uid></BasicSkelAnim></Item>
                  </Animations>
                  <Materials>
                    <Item href="#n:inline(Material)" id="a"><Material><Texture href="/brak.xdb#xpointer(/Texture)"/></Material></Item>
                    <Item href="/test.txt"/>
                  </Materials>
                </Model>
                """);
            AddBytes(TestTexture, CreateTexture());
            AddBytes(TestGeometry, CreateGeometry());
            AddBytes(TestClip, CreateClip());

            void AddBytes(string name, byte[] content)
            {
                using var file = archive.CreateEntry(name).Open();
                file.Write(content);
            }

            void Add(string name, string content)
            {
                using var file = new StreamWriter(archive.CreateEntry(name).Open());
                file.Write(content);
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
                if (session.Library is not { Files.Count: 5, HasLinks: true } library || library.GetMissing(library.GetFile(TestObject)!).Count != 1)
                    errors.WriteLine("Nie odczytano archiwum utworzonego na próbę.");
                await VisitAllViews(window);
                foreach (var (view, path) in new[]
                    { (ViewIds.GameObject, TestObject), (ViewIds.GameObject, TestTexture), (ViewIds.Assets, TestObject), (ViewIds.Assets, TestTexture) })
                {
                    window.Shell.Show(view, path);
                    await Task.Delay(500); // Plik jest czytany w tle.
                    if ((view, path) == (ViewIds.GameObject, TestObject))
                    {
                        await CheckModel(window, errors);
                        await CheckAnimation(window, errors);
                    }
                }
                var tiles = Find<ToggleButton>(window).First(button => button.Name == "TilesToggle");
                tiles.IsChecked = true;
                tiles.RaiseEvent(new(ButtonBase.ClickEvent));
                await Task.Delay(500);
                if (!Find<Thumbnail>(window).Any(thumbnail => thumbnail.Source is not null))
                    errors.WriteLine("Kafelki nie pokazały miniatury tekstury.");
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

    /// <summary>Pierwsze rysowanie przygotowuje kartę graficzną, więc trwa dłużej.</summary>
    private static async Task CheckModel(MainWindow window, StringWriter errors)
    {
        ModelViewport? viewport = null;
        for (var i = 0; i < 40 && viewport is not { HasImage: true } and not { Problem.Length: > 0 }; i++)
        {
            await Task.Delay(250);
            viewport = Find<ModelViewport>(window).FirstOrDefault();
        }
        if (viewport is not { HasImage: true })
            errors.WriteLine($"Podgląd 3D nie pokazał modelu. {viewport?.Problem}");
    }

    private static async Task CheckAnimation(MainWindow window, StringWriter errors)
    {
        if (Find<ListBox>(window).FirstOrDefault(list => list.Name == "Animations") is not { Items.Count: 2 } animations)
        {
            errors.WriteLine("Lista animacji nie pokazuje animacji modelu.");
            return;
        }
        animations.SelectedIndex = 1;
        await Task.Delay(1000);
        if (Find<Slider>(window).First(slider => slider.Name == "Timeline") is not { Value: > 0, Maximum: 60 })
            errors.WriteLine("Animacja się nie odtwarza.");
    }

    /// <summary>Plik Granny z minutowym klipem bez ruchu kości, w jednej niespakowanej sekcji.</summary>
    private static byte[] CreateClip()
    {
        const int table = 40, start = 32 + table + 44;
        var data = new byte[0x100];
        BitConverter.TryWriteBytes(data.AsSpan(0x4C), 1); // jedna animacja
        BitConverter.TryWriteBytes(data.AsSpan(0x68), 60f);
        BitConverter.TryWriteBytes(data.AsSpan(0x6C), 0.04f);
        int[] header = [6, 0, 0, table, 1, 0, 0, 0, 0, unchecked((int)0x80000013)];
        int[] section = [0, start, data.Length, data.Length, 4, 0, 0, start + data.Length, 2, 0, 0];
        int[] links = [0x50, 0, 0x60, 0x60, 0, 0x64];
        return
        [
            .. Convert.FromHexString("b867b0caf86db10f84728c7e5e19001e"), .. new byte[16],
            .. header.Concat(section).SelectMany(BitConverter.GetBytes), .. data, .. links.SelectMany(BitConverter.GetBytes),
        ];
    }

    /// <summary>Siatka z jednym trójkątem, w blokach: numer, długość razy dwa, treść.</summary>
    private static byte[] CreateGeometry()
    {
        byte[] positions = [.. new float[] { 0, 0, 0, 1, 0, 0, 0, 0, 1 }.SelectMany(BitConverter.GetBytes)];
        byte[] part = [.. Vector(2, 3, positions), .. Vector(3, 3, new byte[60]), .. Vector(5, 3, [0, 0, 1, 0, 2, 0]), .. Vector(7, 1, [0, 0, 1, 0, 2, 0])];
        return Block(1, Block(2, Block(1, Block(1, part))));

        static byte[] Vector(byte tag, int count, byte[] data) => Block(tag, [.. Block(1, BitConverter.GetBytes(count)), .. Block(2, data)]);
        static byte[] Block(byte tag, byte[] data) => [tag, .. BitConverter.GetBytes(data.Length * 2 | 1), .. data];
    }

    /// <summary>Tekstura DDS o boku 2 pikseli, 32 bity na piksel.</summary>
    private static byte[] CreateTexture()
    {
        var file = new byte[128 + 16];
        "DDS "u8.CopyTo(file);
        foreach (var (at, value) in new[] { (12, 2), (16, 2), (28, 1), (80, 0x41), (88, 32), (96, 0xFF00) })
            BitConverter.TryWriteBytes(file.AsSpan(at), value);
        file.AsSpan(128).Fill(0x80);
        return file;
    }

    private static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
                yield return found;
            foreach (var deeper in Find<T>(child))
                yield return deeper;
        }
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
