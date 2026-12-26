using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
    private const string TestBlock = "Effects/Test.(ParticleInstance).xdb";
    private const string TestTexture = "Units/test.dds";
    private const string TestGeometry = "bin/Geometries/00000000-0000-0000-0000-000000000001";
    private const string TestClip = "bin/animations/00000000-0000-0000-0000-000000000002";
    private const string TestSound = "Sounds/Test.(Sound).xdb";
    private const string TestWave = "bin/Sounds/00000000-0000-0000-0000-000000000004";
    private const string TestScene = "Scenes/Test.(ArenaDesc).xdb";
    private const string TestSign = "MapObjects/Test.(AdvMapSignShared).xdb";
    private const string TestIcon = "Units/test_icon";
    private const string TestUnit = "Characters/Test.(Character).xdb";
    private const string TestParticles = "bin/Effects/00000000-0000-0000-0000-000000000003";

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
                    <Item href="#n:inline(BasicSkelAnim)" id="b"><BasicSkelAnim>
                      <uid>00000000-0000-0000-0000-000000000002</uid>
                      <Sound href="/Sounds/Test.(Sound).xdb#xpointer(/Sound)"/>
                      <Effect href="#n:inline(Effect)" id="e"><Effect><Instances>
                        <Item href="#n:inline(ParticleInstance)" id="i"><ParticleInstance>
                          <Particle href="#n:inline(Particle)" id="p"><Particle><uid>00000000-0000-0000-0000-000000000003</uid></Particle></Particle>
                          <Textures><Item href="#n:inline(Texture)" id="t"><Texture><DestName href="test.dds"/></Texture></Item></Textures>
                        </ParticleInstance></Item>
                      </Instances></Effect></Effect>
                    </BasicSkelAnim></Item>
                  </Animations>
                  <Materials>
                    <Item href="#n:inline(Material)" id="a"><Material><Texture href="#n:inline(Texture)" id="w"><Texture><DestName href="test.dds"/></Texture></Texture><Bump href="/brak.xdb#xpointer(/Texture)"/></Material></Item>
                    <Item href="/test.txt"/>
                  </Materials>
                </Model>
                """);
            Add(TestBlock, """
                <ParticleInstance>
                  <Particle href="#n:inline(Particle)" id="p"><Particle><uid>00000000-0000-0000-0000-000000000003</uid></Particle></Particle>
                  <Textures><Item href="#n:inline(Texture)" id="t"><Texture><DestName href="/Units/test.dds"/></Texture></Item></Textures>
                </ParticleInstance>
                """);
            Add(TestSound, "<Sound><uid>00000000-0000-0000-0000-000000000004</uid><VolumeBase>0.5</VolumeBase></Sound>");
            Add("Scenes/Test.(ArenaEnvObject).xdb", "<ArenaEnvObject><Model href=\"/Units/Test.(Model).xdb#xpointer(/Model)\"/></ArenaEnvObject>");
            Add(TestScene, """
                <ArenaDesc>
                  <objects><Item href="Test.(ArenaEnvObject).xdb#xpointer(/ArenaEnvObject)"/></objects>
                  <AmbientSound href="#n:inline(AmbientSoundSet)" id="s"><AmbientSoundSet><Loop href="/Sounds/Test.(Sound).xdb#xpointer(/Sound)"/></AmbientSoundSet></AmbientSound>
                </ArenaDesc>
                """);
            Add(TestSign, """
                <AdvMapSignShared>
                  <blockedTiles><Item><x>1</x><y>0</y></Item></blockedTiles>
                  <activeTiles><Item><x>0</x><y>0</y></Item></activeTiles>
                </AdvMapSignShared>
                """);
            Add(TestUnit, "<Character><Model href=\"/Units/Test.(Model).xdb#xpointer(/Model)\"/></Character>");
            Add(TestIcon + ".xdb", "<Texture><DestName href=\"test_icon.dds\"/></Texture>");
            Add("Units/Test.(CreatureVisual).xdb", $"<CreatureVisual><Icon128 href=\"/{TestIcon}.xdb#xpointer(/Texture)\"/><AnimCharacter href=\"/{TestUnit}#xpointer(/Character)\"/></CreatureVisual>");
            AddBytes(TestIcon + ".dds", CreateTexture());
            AddBytes(TestWave, CreateSound());
            AddBytes(TestTexture, CreateTexture());
            AddBytes(TestGeometry, CreateGeometry());
            AddBytes(TestClip, CreateClip());
            AddBytes(TestParticles, CreateParticles());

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
                if (session.Library is not { Files.Count: 16, HasLinks: true } library || library.GetMissing(library.GetFile(TestObject)!).Count != 1)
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
                await CheckExchange(window, session, Path.Combine(work, "Test.glb"), errors);
                await CheckEffect(window, errors);
                await CheckSound(window, errors);
                await CheckScene(window, errors);
                await CheckNavigation(window, session, errors);
                await CheckDesigner(window, errors);
                await CheckMapObject(window, session, errors);
                await CheckModelKit(window, session, Path.Combine(work, "Czesc.glb"), errors);
                await CheckSettings(window, session, errors);
                await CheckLibrary(window, session, Path.Combine(work, "Czesc.glb"), errors);
                await CheckMoves(window, session, game, errors);
                await CheckBattle(window, errors);
                window.Shell.Show(ViewIds.Assets, TestTexture);
                await Task.Delay(200);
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
        {
            errors.WriteLine($"Podgląd 3D nie pokazał modelu. {viewport?.Problem}");
            return;
        }
        // Pasek podglądu: każda powierzchnia, siatka na modelu i powrót do tekstur.
        var bar = Find<PreviewBar>(window).First();
        foreach (var name in new[] { "PlainChoice", "EdgesToggle", "WiresChoice", "EdgesToggle", "TexturedChoice" })
        {
            var button = Find<ToggleButton>(bar).First(button => button.Name == name);
            button.IsChecked = button is RadioButton || button.IsChecked != true;
            await Task.Delay(250);
            if (viewport is not { HasImage: true, Problem: "" })
                errors.WriteLine($"Podgląd 3D nie działa po użyciu {name}. {viewport.Problem}");
        }
        if (viewport.Options is not { Surface: SurfaceView.Textured, ShowsEdges: false })
            errors.WriteLine("Pasek podglądu nie wrócił do tekstur.");
    }

    /// <summary>Podgląd rysuje także po zmianie karty i jakości, a lista kart pokazuje prawdziwy wybór.</summary>
    private static async Task CheckSettings(MainWindow window, CoreSession session, StringWriter errors)
    {
        window.Shell.Navigate(ViewIds.Settings);
        await Task.Delay(100);
        var view = Find<SettingsView>(window).First();
        // Karty wybranej z listy test nie zapisuje, bo trafiłaby do ustawień Windows.
        foreach (var name in new[] { "SmoothingBox", "DetailBox", "ShadowBox", "CacheBox" })
        {
            var box = Find<ComboBox>(view).First(box => box.Name == name);
            for (var i = box.Items.Count - 1; i >= 0; i--)
            {
                box.SelectedIndex = i;
                if (box.SelectedIndex != i)
                    errors.WriteLine($"Ustawienie {name} zgubiło wybór numer {i}.");
            }
        }
        var graphics = session.GraphicsOptions!;
        var cards = Find<ComboBox>(view).First(box => box.Name == "CardBox");
        if (!await WaitFor(() => cards is { SelectedIndex: 0 } && cards.Items.Count == graphics.FindCards().Count + 1))
            errors.WriteLine($"Ustawienia nie pokazały kart graficznych. Na liście: {string.Join("; ", cards.Items.Cast<object>())}. Zaznaczona pozycja: {cards.SelectedIndex}. System podaje: {string.Join("; ", graphics.FindCards())}.");
        session.Graphics = new() { Smoothing = 8, Detail = 2, ShadowSide = 2048 };
        window.Shell.Show(ViewIds.GameObject, TestObject);
        if (!await WaitFor(() => Find<ModelViewport>(window).FirstOrDefault() is { HasImage: true, Problem: "" }))
            errors.WriteLine($"Podgląd 3D nie działa z najwyższą jakością. {Find<ModelViewport>(window).FirstOrDefault()?.Problem}");
        session.Graphics = new();
        session.Cache = CacheSize.Automatic;
    }

    /// <summary>Dokłada do gry jednostkę ze szkieletem, zmienia tempo jej ruchu, ustawia pozę, zapisuje je w modzie, przywraca oryginał, cofa, dołącza drugi ruch i zakłada drugi projekt.</summary>
    /// <summary>Jednostka z próby ruchów staje na polu bitwy naprzeciw samej siebie, uderza, a „Od nowa” przerywa jej minutowy cios.</summary>
    private static async Task CheckBattle(MainWindow window, StringWriter errors)
    {
        window.Shell.Navigate(ViewIds.Battle);
        await Task.Delay(200);
        var view = Find<BattleView>(window).Single();
        var units = Find<ListBox>(view).First(list => list.Name == "UnitItems");
        units.SelectedItem = units.Items.Cast<object>().First(item => item.ToString()!.StartsWith("Moving", StringComparison.Ordinal));
        var viewport = Find<ModelViewport>(view).Single();
        if (!await WaitFor(() => viewport is { HasImage: true, Pose.Models.Count: 3 } && FindButton("AttackButton").IsEnabled))
        {
            errors.WriteLine($"Makieta pola bitwy nie pokazała jednostek. {ReadTexts()}");
            return;
        }
        FindButton("AttackButton").RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => Find<TextBlock>(view).First(text => text.Name == "LogBlock").Text.Contains("attack00", StringComparison.Ordinal) && !FindButton("AttackButton").IsEnabled))
            errors.WriteLine($"Jednostka na makiecie nie uderzyła. {ReadTexts()}");
        FindButton("RestartButton").RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => FindButton("AttackButton").IsEnabled))
            errors.WriteLine($"„Od nowa” nie przerwało ciosu. {ReadTexts()}");

        Button FindButton(string name) => Find<Button>(view).First(button => button.Name == name);

        string ReadTexts() => string.Join(' ', Find<TextBlock>(view).Where(text => text.IsVisible).Select(text => text.Text));
    }

    private static async Task CheckMoves(MainWindow window, CoreSession session, string game, StringWriter errors)
    {
        const string unit = "Characters/Moving.(Character).xdb";
        using (var archive = ZipFile.Open(Path.Combine(game, "data", "moves.pak"), ZipArchiveMode.Create))
        {
            Add(unit, "<Character><Model href=\"Moving.(Model).xdb#xpointer(/Model)\"/><ArenaAnimSet href=\"Moving.(AnimSet).xdb#xpointer(/AnimSet)\"/></Character>"u8.ToArray());
            Add("Characters/Moving.(Model).xdb", """
                <Model>
                  <Geometry href="#n:inline(Geometry)" id="g"><Geometry><uid>00000000-0000-0000-0000-000000000006</uid><NumMeshes>1</NumMeshes></Geometry></Geometry>
                  <Skeleton href="#n:inline(Skeleton)" id="s"><Skeleton><uid>00000000-0000-0000-0000-000000000005</uid></Skeleton></Skeleton>
                </Model>
                """u8.ToArray());
            Add("Characters/Moving.(AnimSet).xdb", "<AnimSet><animations><Item><Kind>attack00</Kind><Anim href=\"Moving.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>"u8.ToArray());
            Add("Characters/Moving.(BasicSkelAnim).xdb", "<BasicSkelAnim><uid>00000000-0000-0000-0000-000000000002</uid></BasicSkelAnim>"u8.ToArray());
            Add("bin/Skeletons/00000000-0000-0000-0000-000000000005", CreateSkeleton());
            Add("bin/Geometries/00000000-0000-0000-0000-000000000006", CreateGeometry(hasBones: true));

            void Add(string name, byte[] content)
            {
                using var file = archive.CreateEntry(name).Open();
                file.Write(content);
            }
        }
        session.RefreshGameFolder();
        await session.LibraryLoading;
        window.Shell.Show(ViewIds.Moves, unit);
        await Task.Delay(100);
        var view = Find<MovesView>(window).Single();
        var timeline = Find<MoveTimeline>(view).Single();
        if (!await WaitFor(() => timeline.Timing is { Duration: 60 } && Find<ModelViewport>(view).First(known => known.Name == "Viewport") is { HasImage: true, Pose: not null }))
        {
            errors.WriteLine($"Zakładka Animacje nie pokazała ruchu jednostki. {ReadTexts()}");
            return;
        }
        Find<Slider>(view).First(slider => slider.Maximum == 300).Value = 200;
        // Tego samego klipu używa też druga postać, więc trzeba wybrać, kto dostanie zmianę.
        await WaitFor(() => Find<RadioButton>(view).Any(radio => radio is { Name: "OnlyHereRadio", IsVisible: true }));
        Find<RadioButton>(view).First(radio => radio.Name == "OnlyHereRadio").IsChecked = true;
        if (!await WaitFor(() => timeline.Timing is { Duration: 30 } && IsEnabled("SaveButton")))
            errors.WriteLine($"Zmienionego tempa nie da się zapisać. {ReadTexts()}");
        Click("SaveButton");
        if (!await WaitFor(() => IsEnabled("RestoreButton") && !IsEnabled("SaveButton")))
            errors.WriteLine($"Zapisany ruch nie wrócił z gry. {ReadTexts()}");
        Click("RestoreButton");
        if (!await WaitFor(() => timeline.Timing is { Duration: 60 } && !IsEnabled("RestoreButton") && session.Moves.Items is [{ IsChanged: false, Edits.Moves.Count: 0 }]))
            errors.WriteLine("Oryginalny ruch nie wrócił.");
        Click("UndoButton");
        if (!await WaitFor(() => timeline.Timing is { Duration: 30 }))
            errors.WriteLine("„Cofnij” nie przywróciło zmienionego ruchu.");
        Find<ComboBox>(view).First(box => box.Name == "NextBox").SelectedIndex = 0;
        if (!await WaitFor(() => timeline.Timing is { Duration: > 59 and < 60 } && Find<ItemsControl>(view).First(list => list.Name == "JoinedItems").Items.Count == 1))
            errors.WriteLine($"Drugi ruch nie dołączył się do pierwszego. {ReadTexts()}");
        await CheckPoses();
        await CheckNewMove();
        // Druga postać próby nie ma szkieletu, więc nie da się pożyczyć jej ruchu, a powód ma być widoczny.
        Find<CheckBox>(view).First(box => box.Name == "BorrowBox").IsChecked = true;
        var donors = Find<ListBox>(view).First(list => list.Name == "DonorUnits");
        if (!await WaitFor(() => donors is { IsVisible: true, Items.Count: > 1 }))
            errors.WriteLine($"Nie ma jednostek, od których można pożyczyć ruch. {ReadTexts()}");
        foreach (var donor in donors.Items.Cast<object>().ToArray())
        {
            donors.SelectedItem = donor;
            if (await WaitFor(() => IsEnabled("AddDonorButton")))
                break;
        }
        Click("AddDonorButton");
        if (!await WaitFor(() => ReadTexts().Contains("nie ma w nim ruchu", StringComparison.Ordinal)))
            errors.WriteLine($"Zakładka nie wyjaśniła, czemu nie da się pożyczyć ruchu. {ReadTexts()}");
        Find<CheckBox>(view).First(box => box.Name == "BorrowBox").IsChecked = false;
        // Drugi projekt tej samej jednostki zaczyna od ruchów z gry, a pierwszy zostaje przy swoich.
        Find<ListBox>(view).First(list => list.Name == "Tabs").SelectedIndex = 0;
        await Task.Delay(100);
        Find<ListBox>(view).First(list => list.Name == "UnitItems").SelectedItem = Find<ListBox>(view).First(list => list.Name == "UnitItems").Items.Cast<object>().First(item => item.ToString()!.StartsWith("Moving", StringComparison.Ordinal));
        await Task.Delay(100);
        Click("CreateButton");
        if (!await WaitFor(() => timeline.Timing is { Duration: 60 } && Find<ListBox>(view).First(list => list.Name == "Tabs").Items.Count == 3))
            errors.WriteLine($"Drugi projekt tej samej jednostki nie zaczął od ruchów z gry. {ReadTexts()}");
        window.Shell.GoBack();
        window.Shell.GoBack();
        if (!await WaitFor(() => timeline.Timing is { Duration: > 59 and < 60 }))
            errors.WriteLine($"„Wstecz” nie wróciło do pierwszego projektu ruchów. {ReadTexts()}");

        // Poza powstaje w chwili, na której stoi podgląd, kopia trafia w inną, a „Usuń pozę” i „Cofnij” działają na nich po kolei.
        async Task CheckPoses()
        {
            var viewport = Find<ModelViewport>(view).First(known => known.Name == "Viewport");
            Find<CheckBox>(view).First(box => box.Name == "PosingBox").IsChecked = true;
            timeline.Place = 10;
            Find<ComboBox>(view).First(box => box.Name == "BoneBox").SelectedIndex = 0;
            if (!await WaitFor(() => viewport is { Placed: not null, ChosenBone: not null, Bones.Count: > 0 } && IsEnabled("AddPoseButton")))
                errors.WriteLine($"Nie da się wybrać kości do ustawienia pozy. {ReadTexts()}");
            Click("AddPoseButton");
            await WaitFor(() => IsEnabled("CopyPoseButton"));
            Click("CopyPoseButton");
            timeline.Place = 20;
            await WaitFor(() => IsEnabled("PastePoseButton"));
            Click("PastePoseButton");
            if (!await WaitFor(() => timeline is { Poses.Count: 2, ChosenPose: 1 }))
                errors.WriteLine($"Skopiowana poza nie trafiła na oś czasu. {ReadTexts()}");
            Click("RemovePoseButton");
            if (!await WaitFor(() => timeline is { Poses.Count: 1, ChosenPose: null }))
                errors.WriteLine("Poza nie zniknęła z osi czasu.");
            Click("UndoButton");
            if (!await WaitFor(() => timeline.Poses?.Count == 2))
                errors.WriteLine("„Cofnij” nie przywróciło usuniętej pozy.");
            Find<CheckBox>(view).First(box => box.Name == "PosingBox").IsChecked = false;
        }

        // Nowy ruch zaczyna od postawy, ma swoją długość i trafienie, a po usunięciu wraca zaznaczenie ruchu z gry.
        async Task CheckNewMove()
        {
            var moves = Find<ListBox>(view).First(list => list.Name == "MoveItems");
            Find<CheckBox>(view).First(box => box.Name == "AddMoveBox").IsChecked = true;
            if (!await WaitFor(() => IsEnabled("AddMoveButton")))
                errors.WriteLine($"Nie da się dodać nowego ruchu. {ReadTexts()}");
            Click("AddMoveButton");
            if (!await WaitFor(() => moves is { Items.Count: 2, SelectedIndex: 1 } && timeline.Timing is { Duration: 1.5f, HasHit: true }))
                errors.WriteLine($"Nowy ruch nie zaczął od postawy. {ReadTexts()}");
            var length = Find<ItemsControl>(view).First(list => list.Name == "LengthSliders");
            Find<Slider>(length).Single().Value = 3;
            if (!await WaitFor(() => timeline.Timing is { Duration: 3 } && IsEnabled("SaveButton")))
                errors.WriteLine($"Nowego ruchu nie da się wydłużyć albo zapisać. {ReadTexts()}");
            Click("RemoveMoveButton");
            if (!await WaitFor(() => moves is { Items.Count: 1, SelectedIndex: 0 } && timeline.Timing is { Duration: > 59 }))
                errors.WriteLine($"Usunięty ruch nie zniknął z listy. {ReadTexts()}");
        }

        string ReadTexts() => string.Join(' ', Find<TextBlock>(view).Where(text => text.IsVisible).Select(text => text.Text));

        bool IsEnabled(string name) => Find<Button>(view).First(button => button.Name == name).IsEnabled;

        void Click(string name) => Find<Button>(view).First(button => button.Name == name).RaiseEvent(new(ButtonBase.ClickEvent));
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
        if (Find<ModelViewport>(window).FirstOrDefault() is not { Pose.Sprites.Count: 1, HasImage: true })
            errors.WriteLine("Podgląd nie pokazuje efektu animacji.");
    }

    /// <summary>Eksportuje model do folderu próby i sprawdza, że panel „Wymiana” widzi w nim to samo, co w grze, a uszkodzony plik zgłasza.</summary>
    private static async Task CheckExchange(MainWindow window, CoreSession session, string path, StringWriter errors)
    {
        window.Shell.Show(ViewIds.GameObject, TestObject);
        await Task.Delay(500);
        Find<TabItem>(window).First(tab => tab is { Name: "ExchangeTab", IsVisible: true }).IsSelected = true;
        await Task.Delay(200);
        var panel = Find<ExchangePanel>(window).First(panel => panel.IsVisible);
        session.Exchange!.Export(session.Library!, session.Library!.GetFile(TestObject)!, path);
        panel.Use(path);
        await Expect("to samo, co w grze");
        File.WriteAllText(path, "to nie jest model");
        await Expect("Nie da się użyć pliku");

        async Task Expect(string text)
        {
            var status = Find<TextBlock>(panel).First(block => block.Name == "Status");
            for (var i = 0; i < 40 && !status.Text.Contains(text, StringComparison.Ordinal); i++)
                await Task.Delay(250);
            if (!status.Text.Contains(text, StringComparison.Ordinal))
                errors.WriteLine($"Panel „Wymiana” powinien pokazać „{text}”, a pokazuje „{status.Text}”.");
        }
    }

    /// <summary>Otwiera sam klocek efektu, bez obiektu, i czeka, aż zacznie się odtwarzać.</summary>
    private static async Task CheckEffect(MainWindow window, StringWriter errors)
    {
        window.Shell.Show(ViewIds.GameObject, TestBlock);
        await Task.Delay(1500);
        if (Find<ModelViewport>(window).FirstOrDefault() is not { Pose.Sprites.Count: 1, HasImage: true })
            errors.WriteLine("Efekt otwarty osobno się nie odtwarza.");
    }

    /// <summary>Otwiera dźwięk i go odtwarza. Komputer bez głośników ma powiedzieć, dlaczego nic nie słychać.</summary>
    private static async Task CheckSound(MainWindow window, StringWriter errors)
    {
        window.Shell.Show(ViewIds.GameObject, TestSound);
        await Task.Delay(500);
        if (Find<SoundPanel>(window).FirstOrDefault(panel => panel.IsVisible) is not { } panel || Find<Button>(panel).FirstOrDefault() is not { } play)
        {
            errors.WriteLine("Dźwięk nie ma odsłuchu.");
            return;
        }
        play.RaiseEvent(new(ButtonBase.ClickEvent));
        await Task.Delay(1000);
        if (Find<Slider>(panel).First().Value <= 0 && !Find<TextBlock>(panel).Any(text => text.Text.StartsWith("Windows", StringComparison.Ordinal)))
            errors.WriteLine("Dźwięk się nie odtwarza.");
        play.RaiseEvent(new(ButtonBase.ClickEvent));
    }

    /// <summary>Otwiera scenę z dźwiękiem tła. Komputer bez głośników ma powiedzieć, dlaczego nic nie słychać.</summary>
    private static async Task CheckScene(MainWindow window, StringWriter errors)
    {
        window.Shell.Show(ViewIds.GameObject, TestScene);
        await Task.Delay(1500);
        if (!Find<CheckBox>(window).Any(box => box is { Content: "Dźwięk", IsVisible: true }))
            errors.WriteLine("Scena nie ma dźwięku tła.");
    }

    /// <summary>Karty, „Wstecz” między obiektami i widokami, odnośnik na liście pól i zapamiętany stan.</summary>
    private static async Task CheckNavigation(MainWindow window, CoreSession session, StringWriter errors)
    {
        window.Shell.Show(ViewIds.GameObject, TestSound);
        window.Shell.Show(ViewIds.GameObject, TestScene);
        await Task.Delay(500);
        if (Find<Button>(window).FirstOrDefault(button => button is { IsVisible: true, DataContext: FieldRow { HasTarget: true } }) is not { } link)
        {
            errors.WriteLine("Lista pól nie ma odnośnika do pliku.");
            return;
        }
        var target = ((FieldRow)link.DataContext).Target!.Path;
        link.RaiseEvent(new(ButtonBase.ClickEvent));
        Expect(target, "Odnośnik nie otworzył pliku.");
        window.Shell.Navigate(ViewIds.Assets);
        window.Shell.GoBack();
        Expect(target, "„Wstecz” nie wróciło z zasobów do obiektu.");
        window.Shell.GoBack();
        Expect(TestScene, "„Wstecz” nie wróciło do poprzedniego obiektu.");
        window.Shell.GoBack();
        Expect(TestSound, "„Wstecz” nie wróciło do pierwszego obiektu.");
        window.Shell.GoForward();
        Expect(TestScene, "„Naprzód” nie przeszło do następnego obiektu.");
        await Task.Delay(500);
        if (Find<ObjectView>(window).Count() != 1 || Find<ListBox>(window).First(list => list.Name == "Tabs").Items.Count != session.Workspace.Tabs.Count)
            errors.WriteLine("Karty nie zgadzają się z otwartymi obiektami.");
        window.Shell.Save();
        if (session.Workspace.View != ViewIds.GameObject || !session.Workspace.Sizes.ContainsKey("object.parts"))
            errors.WriteLine("Układ okna nie został zapamiętany.");

        void Expect(string path, string problem)
        {
            if (window.Shell.Current.View.Id != ViewIds.GameObject || session.Workspace.CurrentTab != path)
                errors.WriteLine($"{problem} Widać: {window.Shell.Current.View.Id}, {session.Workspace.CurrentTab}.");
        }
    }

    /// <summary>Otwiera obiekt, dodaje klocek do animacji, która ma już efekt, i łączy oba.</summary>
    private static async Task CheckDesigner(MainWindow window, StringWriter errors)
    {
        window.Shell.Show(ViewIds.Designer, TestObject);
        await Task.Delay(1000);
        window.Shell.Show(ViewIds.Designer, TestBlock);
        await Task.Delay(1000);
        if (Find<TreeView>(window).FirstOrDefault(tree => tree.Name == "Tree") is not { Items.Count: 2 } tree)
        {
            errors.WriteLine("Projektant nie dodał klocka do obiektu.");
            return;
        }
        if (Find<Button>(window).FirstOrDefault(button => button.Content is "Połącz w jeden") is not { } merge)
        {
            errors.WriteLine("Projektant nie zgłasza dwóch efektów jednej animacji.");
            return;
        }
        merge.RaiseEvent(new(ButtonBase.ClickEvent));
        await Task.Delay(1000);
        if (tree.Items.Count != 1 || Find<ModelViewport>(window).FirstOrDefault() is not { Pose.Sprites.Count: 2, HasImage: true })
            errors.WriteLine("Podgląd projektanta nie pokazuje połączonych efektów.");
    }

    /// <summary>Robi z szablonu własny obiekt: wstawia model, nadaje nazwę, zapisuje mod i czeka, aż gra zobaczy nowy obiekt.</summary>
    private static async Task CheckMapObject(MainWindow window, CoreSession session, StringWriter errors)
    {
        window.Shell.Navigate(ViewIds.MapObject);
        await Task.Delay(500);
        var view = Find<MapObjectView>(window).Single();
        Find<TextBox>(view).First(box => box.Name == "NewNameBox").Text = "Czysty";
        Find<Button>(view).First(button => button.Name == "CreateButton").RaiseEvent(new(ButtonBase.ClickEvent));
        await Task.Delay(1000);
        var parts = Find<ListBox>(view).First(list => list.Name == "Parts");
        parts.SelectedItem = parts.Items.OfType<object>().FirstOrDefault(part => part.ToString()!.StartsWith("Właściwości", StringComparison.Ordinal));
        await Task.Delay(300);
        if (session.Projects.Current is not { Name: "Czysty", Source: null } || !Find<CheckBox>(view).Any(box => box is { IsVisible: true, Content: "Stoi na wodzie" }))
            errors.WriteLine("Projektant obiektów nie otworzył czystego pliku z właściwościami.");

        window.Shell.Show(ViewIds.MapObject, TestSign);
        await Task.Delay(1000);
        if (Find<ListBox>(view).First(list => list.Name == "Tabs").Items.Count != 3)
            errors.WriteLine("Projekty nie mają osobnych zakładek.");
        var models = Find<ListBox>(view).First(list => list.Name == "AssetItems");
        if (models.Items.Count != 1)
        {
            errors.WriteLine("Projektant obiektów nie pokazuje modeli do wstawienia.");
            return;
        }
        // Plik odłożony w zasobach czeka na półce projektu.
        var sign = session.Projects.CurrentId!;
        window.Shell.Show(ViewIds.Assets, TestObject);
        await Task.Delay(300);
        var assets = Find<AssetsView>(window).Single();
        Find<ToggleButton>(assets).First(button => button.Name == "ProjectButton").IsChecked = true;
        await Task.Delay(300);
        var panel = Find<ProjectPanel>(assets).Single();
        Find<CheckBox>(panel).First().IsChecked = true; // Najnowszy projekt jest pierwszy.
        await Task.Delay(100);
        Find<Button>(panel).First(button => button.Name == "CreateProjectButton").RaiseEvent(new(ButtonBase.ClickEvent));
        await Task.Delay(1500);
        if (session.Projects.Current is not { Source: null, Assets: [TestObject] } started || started.Id == sign || Find<ModelViewport>(view).First() is not { HasImage: true })
            errors.WriteLine("Nowy projekt z zasobów nie ma od razu wybranego modelu.");
        window.Shell.Show(ViewIds.Assets, TestObject);
        await Task.Delay(300);
        Find<Button>(panel).Where(button => Equals(button.Content, "Otwórz")).ElementAt(1).RaiseEvent(new(ButtonBase.ClickEvent));
        await Task.Delay(1000);
        if (session.Projects.CurrentId != sign || Find<ListBox>(view).First(list => list.Name == "ShelfItems").Items.Count != 1)
            errors.WriteLine("Projekt nie pokazuje pliku dodanego w zasobach.");
        models.SelectedIndex = 0;
        await Task.Delay(1500);
        if (Find<ModelViewport>(view).First() is not { HasImage: true, Pose.Models.Count: 1 })
            errors.WriteLine("Projektant obiektów nie pokazuje modelu na polach mapy.");
        // Gałąź modelu sięga do tekstury, której brakuje, a folder projektu ma kopię podpiętego modelu.
        var branch = Find<TreeView>(view).First(tree => tree.Name == "BranchItems");
        if (!Find<TextBlock>(branch).Any(block => block.Text == "brak pliku"))
            errors.WriteLine("Projektant obiektów nie pokazuje gałęzi modelu.");
        await Task.Delay(1000);
        if (!File.Exists(Path.Combine(session.GetProjectFolder(session.Projects.CurrentId!)!.Path, TestObject)))
            errors.WriteLine("Folder projektu nie ma kopii podpiętego modelu.");
        Find<TextBox>(view).First(box => box.Name == "NameBox").Text = "Próba";
        var save = Find<Button>(view).First(button => button.Name == "SaveButton");
        if (!save.IsEnabled)
        {
            errors.WriteLine("Nie da się zapisać własnego obiektu.");
            return;
        }
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Task.Delay(500);
        await session.LibraryLoading;
        if (session.Library?.Files.Any(MapObjectDesign.IsOwnFile) != true)
            errors.WriteLine("W modzie nie ma zapisanego obiektu.");
        await Task.Delay(1000);
        if (Find<ModelViewport>(view).First() is not { HasImage: true })
            errors.WriteLine("Projektant obiektów nie otworzył zapisanego obiektu.");
    }

    /// <summary>Tnie jednostkę na części, dodaje do zestawu część z pliku dla Blendera, zapisuje wariant i mod, a potem przywraca oryginał.</summary>
    /// <summary>Model zaznaczony w zasobach trafia do istniejącego zestawu albo zaczyna nowy.</summary>
    private static async Task CheckKitChoice(MainWindow window, CoreSession session, ModelKitView view, StringWriter errors)
    {
        var kits = session.Kits.Load(out _).Count;
        window.Shell.Show(ViewIds.Assets, TestObject);
        await Task.Delay(300);
        var assets = Find<AssetsView>(window).Single();
        Find<ToggleButton>(assets).First(button => button.Name == "KitButton").IsChecked = true;
        var panel = Find<KitPanel>(assets).Single();
        if (Find<ProjectPanel>(assets).Single().IsVisible)
            errors.WriteLine("W zasobach widać naraz wybór projektu i zestawu.");
        if (!await WaitFor(() => Find<Button>(panel).Count(button => Equals(button.Content, "Otwórz")) == kits))
        {
            errors.WriteLine("Zasoby nie pokazały zestawów zaznaczonego modelu.");
            return;
        }
        Find<Button>(panel).First(button => Equals(button.Content, "Otwórz")).RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => view.IsVisible))
            errors.WriteLine("Zasoby nie otworzyły zestawu.");
        window.Shell.Show(ViewIds.Assets, TestUnit);
        var create = Find<Button>(panel).First(button => button.Name == "NewKitFromFileButton");
        if (!await WaitFor(() => create is { IsVisible: true, IsEnabled: true }))
            errors.WriteLine("Zasoby nie pozwalają zacząć zestawu od jednostki.");
        Find<TextBox>(panel).First(box => box.Name == "NewKitNameBox").Text = "Z zasobów";
        create.RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => session.Kits.Load(out _) is var known && known.Count == kits + 1 && known.Any(kit => kit.Name == "Z zasobów")))
            errors.WriteLine("Zasoby nie utworzyły nowego zestawu.");
    }

    private static async Task CheckModelKit(MainWindow window, CoreSession session, string path, StringWriter errors)
    {
        window.Shell.Show(ViewIds.ModelKit, TestUnit);
        await Task.Delay(100);
        var view = Find<ModelKitView>(window).Single();
        await WaitFor(() => IsEnabled("CreateKitButton"));
        Click("CreateKitButton");
        await WaitFor(() => Find<ModelViewport>(view).First(known => known.Name == "Viewport") is { HasImage: true });
        if (session.Kits.Load(out _) is not [{ Slots.Count: 1 } kit] || Find<ModelViewport>(view).First(known => known.Name == "Viewport") is not { HasImage: true })
        {
            errors.WriteLine("Projektant modeli nie utworzył zestawu z jednostki.");
            return;
        }
        var library = session.Library!;
        await Task.Run(() => session.ModelDesigner!.Open(library, kit, session.Kits.GetFolder(kit)).Export(kit, kit.Slots[0].Id, path));
        view.Use(path);
        var places = Find<ComboBox>(view).First(box => box.Name == "ImportSlotBox");
        await WaitFor(() => IsEnabled("AddButton"));
        if (places is not { SelectedIndex: 0, Items.Count: 2 })
            errors.WriteLine("Projektant modeli nie rozpoznał miejsca części z pliku.");
        places.SelectedIndex = 1; // Ta sama część jako dodatek leży na modelu i zmienia jego siatkę.
        await Task.Delay(100);
        await WaitFor(() => IsEnabled("AddButton"));
        Click("AddButton");
        await Task.Delay(100);
        // Nowa część tylko czeka na liście, a zakłada ją kliknięcie albo Enter.
        if (session.Kits.Load(out _) is not [{ Parts.Count: 1, Look.Additions.Count: 0 }])
            errors.WriteLine("Projektant modeli sam założył dodaną część.");
        var newTile = Find<ListBoxItem>(Find<ListBox>(view).First(list => list.Name == "TileItems")).First();
        newTile.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        await Task.Delay(100);
        Find<TextBox>(view).First(box => box.Name == "VariantBox").Text = "Próba";
        Click("VariantButton");
        await Task.Delay(100);
        if (session.Kits.Load(out _) is not [{ Parts.Count: 1, Variants: [{ Look.Additions.Count: 1 }] }])
            errors.WriteLine("Projektant modeli nie zapamiętał części albo wariantu.");
        // Ten sam plik wskazany w składaniu sam trafia na swoje miejsce, a drugi raz już się nie dodaje.
        for (var i = 0; i < 2; i++)
        {
            await WaitFor(() => IsEnabled("AddFilesButton"));
            view.Add([Path.GetDirectoryName(path)!]);
        }
        await WaitFor(() => IsEnabled("AddFilesButton"));
        if (session.Kits.Load(out _) is not [{ Parts: [{ Slot: null }, { Slot: not null } own] }] || !File.Exists(Path.Combine(session.Kits.GetFolder(kit), own.File)))
            errors.WriteLine("Projektant modeli nie dodał pliku wskazanego w składaniu.");
        // Suwak i uchwyty ustawiają część, a zestaw to zapamiętuje.
        Find<ListBox>(view).First(list => list.Name == "TileItems").SelectedIndex = 1;
        await Task.Delay(100);
        Find<ToggleButton>(view).First(button => button.Name == "PlaceToggle").IsChecked = true;
        if (!await WaitFor(() => Find<ModelViewport>(view).First(known => known.Name == "Viewport").Placed is not null && FindPlaceSliders().Length == 3))
            errors.WriteLine("Projektant modeli nie pokazał ustawiania części.");
        else
        {
            FindPlaceSliders()[2].Value = 10;
            if (!await WaitFor(() => session.Kits.Load(out _) is [{ Parts: [{ Place.IsOriginal: true }, { Place.Z: > 0 }] }]))
                errors.WriteLine("Projektant modeli nie zapamiętał położenia części.");
        }
        // Widok z przodu, z boku i z góry zmienia tylko kąt kamery, a drugie kliknięcie pokazuje przeciwną stronę.
        var viewport = Find<ModelViewport>(view).First(known => known.Name == "Viewport");
        var target = viewport.Camera.Target;
        foreach (var (button, yaw, pitch) in new[] { ("FrontButton", 0f, 0f), ("SideButton", 90f, 0f), ("TopButton", 0f, -89f), ("FrontButton", 0f, 0f), ("FrontButton", 180f, 0f) })
        {
            Click(button);
            if (viewport.Camera is var camera && (camera.Yaw, camera.Pitch, camera.Target) != (yaw, pitch, target))
                errors.WriteLine($"Podgląd nie pokazał modelu z wybranej strony ({button}).");
        }
        viewport.ResetCamera();
        // Kamera bitwy ma własną odległość i kąt, a po wyłączeniu wraca poprzedni widok.
        var free = viewport.Camera;
        Find<ToggleButton>(view).First(button => button.Name == "BattleToggle").IsChecked = true;
        if (viewport.Camera is not { Pitch: BattleCamera.StartPitch, Yaw: BattleCamera.StartYaw } || viewport.Camera.Distance == free.Distance || viewport.BattleText.Length == 0)
            errors.WriteLine("Podgląd nie pokazał modelu z kamery bitwy.");
        // Oryginał stoi obok i ma tę samą kamerę.
        Find<ToggleButton>(view).First(button => button.Name == "CompareToggle").IsChecked = true;
        var original = Find<ModelViewport>(view).First(known => known.Name == "OriginalViewport");
        if (!await WaitFor(() => original is { IsVisible: true, HasImage: true }) || original.Camera != viewport.Camera || viewport.Camera.Pitch != BattleCamera.StartPitch)
            errors.WriteLine("Projektant modeli nie pokazał oryginału obok składanego modelu.");
        Find<ToggleButton>(view).First(button => button.Name == "CompareToggle").IsChecked = false;
        Find<ToggleButton>(view).First(button => button.Name == "BattleToggle").IsChecked = false;
        // Odległość zwykłej kamery zależy od szerokości podglądu, a ta wraca dopiero po ułożeniu okna.
        if (!await WaitFor(() => !original.IsVisible && viewport.Camera == free))
            errors.WriteLine("Podgląd nie wrócił do zwykłego widoku.");
        // Dodatek na drugiej stronie ciała to osobna część z tym samym plikiem.
        var rows = Find<ListBox>(view).First(list => list.Name == "SlotItems");
        rows.SelectedIndex = rows.Items.Count - 1;
        await WaitFor(() => Find<Button>(view).First(button => button.Name == "MirrorButton").IsVisible);
        Click("MirrorButton");
        if (!await WaitFor(() => session.Kits.Load(out _) is [{ Parts: [{ IsMirrored: false, Group: not null } first, _, { IsMirrored: true } copy], Look.Additions.Count: 2 }] && copy.File == first.File))
            errors.WriteLine("Projektant modeli nie odbił dodatku na drugą stronę.");
        Find<ToggleButton>(view).First(button => button.Name == "BonesToggle").IsChecked = true;
        var hasBones = session.ModelDesigner!.Open(library, kit, session.Kits.GetFolder(kit)).Bones.Count > 0;
        if (!await WaitFor(() => Find<ModelViewport>(view).First(known => known.Name == "Viewport").Bones is { Count: > 0 } == hasBones))
            errors.WriteLine("Projektant modeli nie pokazał szkieletu.");
        Find<ToggleButton>(view).First(button => button.Name == "BonesToggle").IsChecked = false;
        // Zmiana koloru części z gry dokłada jej kopię, a część z gry zostaje na liście.
        rows.SelectedIndex = 0;
        await Task.Delay(100);
        Find<ListBox>(view).First(list => list.Name == "TileItems").SelectedIndex = 0;
        // Zakładka zostaje ta sama co przy poprzedniej części, a część z gry też ma położenie. Samo wejście nie robi kopii.
        var tabs = Find<TabControl>(view).First(control => control.Name == "PartTabs");
        if (!await WaitFor(() => tabs.SelectedIndex == 2 && Find<ToggleButton>(view).First(button => button.Name == "PlaceToggle").IsVisible))
            errors.WriteLine("Projektant modeli nie pokazał położenia części z gry.");
        tabs.SelectedIndex = 0;
        var samples = Find<ItemsControl>(view).First(list => list.Name == "SampleItems");
        if (!await WaitFor(() => samples.IsVisible && Find<Button>(samples).Any()))
            errors.WriteLine("Projektant modeli nie pokazał kolorów części z gry.");
        else
            Find<Button>(samples).First().RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => session.Kits.Load(out _) is [{ Parts: var parts }] && parts.Count(part => part is { IsPainted: true, Dyes.Count: 1 }) == 1))
            errors.WriteLine("Projektant modeli nie pomalował części z gry.");
        // Gotowy materiał zmienia tę samą kopię, a zakładka kawałków czeka na wskazanie ich na modelu.
        tabs.SelectedIndex = 3;
        var finishes = Find<ItemsControl>(view).First(list => list.Name == "FinishItems");
        if (!await WaitFor(() => finishes.IsVisible && Find<Button>(finishes).Any()))
            errors.WriteLine("Projektant modeli nie pokazał materiału części.");
        else
            Find<Button>(finishes).First(button => button.Content is "Metal").RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => session.Kits.Load(out _) is [{ Parts: var parts }] && parts.Count(part => part is { IsPainted: true, Dyes.Count: 1, Finish.IsOriginal: false }) == 1))
            errors.WriteLine("Projektant modeli nie zmienił materiału części.");
        // Suwak wydłuża tę samą kopię, a jej położenie się nie zmienia.
        tabs.SelectedIndex = 2;
        Find<ToggleButton>(view).First(button => button.Name == "PlaceToggle").IsChecked = true;
        Find<RadioButton>(view).First(button => button.Name == "BendTool").IsChecked = true;
        if (!await WaitFor(() => Find<ComboBox>(view).First(box => box.Name == "AxisBox") is { IsEnabled: true, SelectedItem: not null } && FindPlaceSliders().Length == 6))
            errors.WriteLine("Projektant modeli nie pokazał kształtu części.");
        else
        {
            FindPlaceSliders()[0].Value = 150;
            if (!await WaitFor(() => session.Kits.Load(out _) is [{ Parts: var parts }] && parts.Count(part => part is { IsPainted: true, Shape: { IsOriginal: false, Length: 1.5f }, Place.IsOriginal: true }) == 1))
                errors.WriteLine("Projektant modeli nie zmienił kształtu części.");
        }
        // Pędzel zabiera lewy przycisk myszy, a obrazek nie, bo kładzie go jedno kliknięcie.
        tabs.SelectedIndex = 0;
        Find<RadioButton>(view).First(button => button.Name == "PaintBrushMode").IsChecked = true;
        if (!await WaitFor(() => viewport.IsPainting && Find<ItemsControl>(view).First(list => list.Name == "BrushSliders") is { IsVisible: true } brush && Find<Slider>(brush).Count() == 3))
            errors.WriteLine("Projektant modeli nie pokazał pędzla.");
        Find<RadioButton>(view).First(button => button.Name == "PictureMode").IsChecked = true;
        if (!await WaitFor(() => !viewport.IsPainting && Find<Button>(view).First(button => button.Name == "PictureButton") is { IsVisible: true, IsEnabled: true }))
            errors.WriteLine("Projektant modeli nie pozwala nakleić obrazka.");
        tabs.SelectedIndex = 4;
        if (!await WaitFor(() => Find<TextBlock>(view).First(block => block.Name == "MarkBlock").IsVisible) || IsEnabled("RemovePieceButton"))
            errors.WriteLine("Projektant modeli nie pokazał kawałków części.");
        // Jednostka z testu nie ma szkieletu, więc zakładka efektów tylko wyjaśnia, czego brakuje, a ruchu nie da się zmienić.
        tabs.SelectedIndex = 5;
        if (!await WaitFor(() => Find<TextBlock>(view).First(block => block.Name == "EffectHintBlock") is { IsVisible: true, Text.Length: > 0 }) || Find<ToggleButton>(view).Any(button => button.Name is "MoveToggle" or "VoiceToggle" && button.IsVisible))
            errors.WriteLine("Projektant modeli pozwala na efekty, ruch i dźwięki bez szkieletu.");
        // Ikona powstaje z tego, co jest w ramce, a po zapisie trafia do moda razem z modelem.
        var icon = Find<ToggleButton>(view).First(button => button.Name == "IconToggle");
        icon.IsChecked = true;
        if (!await WaitFor(() => Find<ModelViewport>(view).First(known => known.Name == "Viewport").Framed is not null && Find<Image>(view).First(image => image.Name == "NewIconImage").Source is not null
            && session.Kits.Load(out _) is [{ Look.Icon: not null }]))
            errors.WriteLine("Projektant modeli nie zrobił ikony.");
        icon.IsChecked = false;
        if (!await WaitFor(() => Find<ModelViewport>(view).First(known => known.Name == "Viewport").Framed is null))
            errors.WriteLine("Projektant modeli nie zdjął ramki ikony.");
        // Mała gra z testu ma tylko jeden szkielet, więc wybór części innych jednostek jest pusty, ale musi się otworzyć i zamknąć.
        await WaitFor(() => IsEnabled("BorrowButton"));
        Click("BorrowButton");
        var borrow = Find<Button>(view).First(button => button.Name == "CloseBorrowButton");
        if (!await WaitFor(() => borrow.IsVisible))
            errors.WriteLine("Projektant modeli nie pokazał części innych jednostek.");
        await Task.Delay(200);
        Click("CloseBorrowButton");
        await WaitFor(() => IsEnabled("LibraryButton"));
        Click("LibraryButton");
        if (!await WaitFor(() => Find<Button>(view).First(button => button.Name == "CloseLibraryButton").IsVisible))
            errors.WriteLine("Projektant modeli nie pokazał biblioteki.");
        await Task.Delay(200);
        Click("CloseLibraryButton");
        await WaitFor(() => IsEnabled("SaveButton"));
        Click("SaveButton");
        await WaitForMods(1);
        if (session.Library!.GetFile(TestIcon + ".dds")!.Winner.Source.Kind != ResourceSourceKind.Extra)
            errors.WriteLine("Projektant modeli nie zapisał ikony w modzie.");
        // Nowy zestaw może zacząć od modelu, który jest już w modzie, i trzyma jego kopię.
        Click("NewKitButton");
        if (!await WaitFor(() => Find<RadioButton>(view).First(button => button.Name == "StartFromMod") is { IsVisible: true, IsChecked: true }))
            errors.WriteLine("Projektant modeli nie zaproponował wersji z moda.");
        Click("CreateKitButton");
        if (!await WaitFor(() => session.Kits.Load(out _).Any(known => known.Copy is { } copy && File.Exists(Path.Combine(session.Kits.GetFolder(known), copy)))))
            errors.WriteLine("Projektant modeli nie utworzył zestawu od wersji z moda.");
        await WaitFor(() => IsEnabled("RestoreButton"));
        Click("RestoreButton");
        await WaitForMods(0);
        await CheckKitChoice(window, session, view, errors);

        void Click(string name)
        {
            var button = Find<Button>(view).First(button => button.Name == name);
            if (button.IsEnabled)
                button.RaiseEvent(new(ButtonBase.ClickEvent));
            else
                errors.WriteLine($"Projektant modeli ma nieczynny przycisk {name}.");
        }

        Slider[] FindPlaceSliders() => [.. Find<Slider>(Find<ItemsControl>(view).First(list => list.Name == "PlaceItems"))];

        bool IsEnabled(string name) => Find<Button>(view).First(button => button.Name == name).IsEnabled;

        async Task WaitForMods(int count)
        {
            var file = library.GetFile(TestObject)!;
            if (!await WaitFor(() => session.Exchange!.FindSaved(session.Library!, file).Count == count))
                errors.WriteLine(count > 0 ? "Projektant modeli nie zapisał moda." : "Projektant modeli nie przywrócił oryginału.");
            await session.LibraryLoading;
        }
    }

    /// <summary>Plik trafia do biblioteki, dostaje miniaturę i podgląd, a po przymiarce kopia idzie do zestawu. Nowa wersja pliku zmienia też część w zestawie.</summary>
    private static async Task CheckLibrary(MainWindow window, CoreSession session, string path, StringWriter errors)
    {
        window.Shell.Navigate(ViewIds.Library);
        await Task.Delay(100);
        var view = Find<LibraryView>(window).First();
        view.Add([path]);
        if (!await WaitFor(() => Find<ListBox>(view).First(list => list.Name == "ItemList").SelectedItems.Count == 1 && session.PartLibrary.Items is [{ Facts: { } facts } item]
            && File.Exists(session.PartLibrary.GetPicture(item.Id, item.Stamp))))
        {
            errors.WriteLine("Biblioteka nie dodała pliku albo nie zrobiła miniatury.");
            return;
        }
        if (!await WaitFor(() => Find<ModelViewport>(view).First().HasImage))
            errors.WriteLine("Biblioteka nie pokazała modelu.");
        // Każdy wybór na liście filtrów musi zostać zaznaczony, bo lista, która gubi go przy odświeżaniu, zamykała program.
        foreach (var filter in Find<ComboBox>(view).Where(box => box.Name.EndsWith("Filter", StringComparison.Ordinal)).ToArray())
        {
            for (var i = filter.Items.Count - 1; i >= 0; i--)
            {
                filter.SelectedIndex = i;
                await Task.Delay(20);
                if (filter.SelectedIndex != i)
                    errors.WriteLine($"Lista {filter.Name} w bibliotece zgubiła wybór numer {i}.");
            }
        }
        Find<ListBox>(view).First(list => list.Name == "ItemList").SelectedIndex = 0;
        await Task.Delay(100);
        Find<CheckBox>(view).First(box => box.Name == "Favorite").IsChecked = true;
        if (session.PartLibrary.Items is not [{ IsFavorite: true }])
            errors.WriteLine("Biblioteka nie zapisała etykiety.");
        var count = CountParts();
        var tryOn = Find<Button>(view).First(button => button.Name == "TryButton");
        if (!await WaitFor(() => tryOn.IsEnabled))
        {
            errors.WriteLine("Biblioteka nie widzi zestawów.");
            return;
        }
        tryOn.RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => Find<ModelKitView>(window).FirstOrDefault() is { IsVisible: true } kit && Find<ListBox>(kit).First(list => list.Name == "PieceItems") is { IsVisible: true, SelectedItems.Count: > 0 }
            && Find<ModelViewport>(kit).First(viewport => viewport.Name == "TryViewport").HasImage))
        {
            errors.WriteLine("Projektant modeli nie przymierzył elementu z biblioteki.");
            return;
        }
        var designer = Find<ModelKitView>(window).First();
        if (CountParts() != count)
            errors.WriteLine("Przymiarka zmieniła zestaw.");
        FindButton("AddLibraryButton").RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => CountParts() > count))
            errors.WriteLine("Element z biblioteki nie trafił do zestawu.");
        await WaitFor(() => FindButton("LibraryButton") is { IsEnabled: true });
        // Plik różni się tylko opisem, więc część wygląda tak samo, ale pochodzi z nowszej wersji.
        var newer = path + ".nowy.glb";
        File.WriteAllBytes(newer, AddSpaces(File.ReadAllBytes(path)));
        view.Replace(newer);
        if (!await WaitFor(() => FindButton("UpdateButton") is { IsVisible: true, IsEnabled: true }))
            errors.WriteLine("Projektant modeli nie zauważył nowej wersji w bibliotece.");
        else
        {
            FindButton("UpdateButton").RaiseEvent(new(ButtonBase.ClickEvent));
            if (!await WaitFor(() => !FindButton("UpdateButton").IsVisible && FindButton("LibraryButton").IsEnabled && session.Kits.Load(out _).SelectMany(kit => kit.Parts).Select(part => part.Source?.Stamp).OfType<string>().ToArray() is [var stamp]
                && stamp == PartLibrary.FindStamp(session.PartLibrary.GetPath(session.PartLibrary.Items[0]))))
                errors.WriteLine("Projektant modeli nie zaktualizował części.");
        }
        await CheckOwnParts(window, session, view, designer, path + PartLibrary.PackExtension, errors);

        Button FindButton(string name) => Find<Button>(designer).First(button => button.Name == name);
        int CountParts() => session.Kits.Load(out _).Sum(kit => kit.Parts.Count);
    }

    /// <summary>Część z zestawu idzie do biblioteki, założone części robią komplet, paczka przenosi to wszystko, a obiekt mapy dostaje model z biblioteki.</summary>
    private static async Task CheckOwnParts(MainWindow window, CoreSession session, LibraryView view, ModelKitView designer, string pack, StringWriter errors)
    {
        var library = session.PartLibrary;
        var count = library.Items.Count;
        var tile = Find<ListBoxItem>(Find<ListBox>(designer).First(list => list.Name == "TileItems")).First();
        tile.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(designer)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        if (!await WaitFor(() => FindButton(designer, "ShareButton").IsEnabled && FindButton(designer, "ShareLookButton").IsEnabled))
        {
            errors.WriteLine("Projektant modeli nie pozwala odłożyć części do biblioteki.");
            return;
        }
        FindButton(designer, "ShareButton").RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => library.Items.Count == count + 1 && FindButton(designer, "ShareLookButton").IsEnabled))
            errors.WriteLine("Część z zestawu nie trafiła do biblioteki.");
        Find<TextBox>(designer).First(box => box.Name == "ShareNameBox").Text = "Komplet z próby";
        FindButton(designer, "ShareLookButton").RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => library.Sets is [{ Name: "Komplet z próby", Items.Count: > 0 }]))
        {
            errors.WriteLine("Założone części nie zrobiły kompletu.");
            return;
        }

        window.Shell.Navigate(ViewIds.Library);
        await Task.Delay(100);
        var list = Find<ListBox>(view).First(list => list.Name == "ItemList");
        Find<ComboBox>(view).First(box => box.Name == "SetFilter").SelectedIndex = 1;
        if (!await WaitFor(() => list.SelectedItems.Count == library.Sets[0].Items.Count))
            errors.WriteLine("Wybrany komplet nie zaznacza swoich elementów.");
        view.WritePack(pack);
        if (!await WaitFor(() => File.Exists(pack)))
        {
            errors.WriteLine("Biblioteka nie zapisała paczki.");
            return;
        }
        var packed = library.Sets[0].Items.Select(item => item.Item).ToHashSet();
        foreach (var item in library.Items.Where(item => packed.Contains(item.Id)).ToArray())
            library.Remove(item);
        view.Add([pack]);
        if (!await WaitFor(() => library.Sets is [{ Name: "Komplet z próby" } set] && set.Items.All(item => library.Items.Any(known => known.Id == item.Item))))
            errors.WriteLine("Biblioteka nie wczytała paczki.");

        window.Shell.Navigate(ViewIds.MapObject);
        await Task.Delay(300);
        var objects = Find<MapObjectView>(window).Single();
        var parts = Find<ListBox>(objects).First(list => list.Name == "Parts");
        parts.SelectedItem = parts.Items.OfType<object>().First(part => part.ToString()!.StartsWith("Model", StringComparison.Ordinal));
        var source = Find<RadioButton>(objects).First(button => button.Name == "FromLibrary");
        if (!await WaitFor(() => source.IsVisible))
        {
            errors.WriteLine("Projektant obiektów nie proponuje biblioteki.");
            return;
        }
        source.IsChecked = true;
        var tiles = Find<ListBox>(objects).First(list => list.Name == "LibraryItems");
        await WaitFor(() => tiles is { IsVisible: true, Items.Count: > 0 });
        tiles.SelectedIndex = 0;
        if (!await WaitFor(() => FindButton(objects, "InsertLibraryButton").IsEnabled))
        {
            errors.WriteLine("Projektant obiektów nie pokazał biblioteki.");
            return;
        }
        FindButton(objects, "InsertLibraryButton").RaiseEvent(new(ButtonBase.ClickEvent));
        if (!await WaitFor(() => Directory.EnumerateFiles(session.GetProjectFolder(session.Projects.CurrentId!)!.Path, "*.(Geometry).xdb", SearchOption.AllDirectories).Any(file => file.Contains("Nowe", StringComparison.Ordinal)) && Find<ModelViewport>(objects).First().HasImage))
            errors.WriteLine($"Model z biblioteki nie trafił do obiektu. {Find<TextBlock>(objects).First(block => block.Name == "BranchNote").Text}");
        source.IsChecked = false;

        static Button FindButton(DependencyObject view, string name) => Find<Button>(view).First(button => button.Name == name);
    }

    /// <summary>Dokłada w pliku .glb spacje na końcu opisu. Format na to pozwala, a model zostaje taki sam.</summary>
    private static byte[] AddSpaces(byte[] file)
    {
        const int header = 12, start = header + 8;
        var length = BitConverter.ToInt32(file, header);
        byte[] longer = [.. file[..(start + length)], .. "    "u8, .. file[(start + length)..]];
        BitConverter.TryWriteBytes(longer.AsSpan(8), longer.Length);
        BitConverter.TryWriteBytes(longer.AsSpan(header), length + 4);
        return longer;
    }

    private static async Task<bool> WaitFor(Func<bool> isDone)
    {
        for (var i = 0; i < 50 && !isDone(); i++)
            await Task.Delay(100);
        return isDone();
    }

    /// <summary>Pięć sekund ciszy w pliku WAV.</summary>
    private static byte[] CreateSound()
    {
        const int rate = 8000, size = rate * 5;
        return
        [
            .. "RIFF"u8, .. BitConverter.GetBytes(36 + size), .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0, .. BitConverter.GetBytes(rate), .. BitConverter.GetBytes(rate),
            1, 0, 8, 0, .. "data"u8, .. BitConverter.GetBytes(size), .. Enumerable.Repeat((byte)128, size),
        ];
    }

    /// <summary>Plik Granny z minutowym klipem bez ruchu kości, w jednej niespakowanej sekcji.</summary>
    private static byte[] CreateClip()
    {
        var data = new byte[0x140];
        BitConverter.TryWriteBytes(data.AsSpan(0x4C), 1); // jedna animacja
        BitConverter.TryWriteBytes(data.AsSpan(0x68), 60f);
        BitConverter.TryWriteBytes(data.AsSpan(0x6C), 0.04f);
        BitConverter.TryWriteBytes(data.AsSpan(0x74), 1); // Jedna pusta grupa ścieżek, żeby program miał gdzie zapisać zmieniony ruch.
        return CreateGranny(data, [0x50, 0, 0x60, 0x60, 0, 0x64, 0x78, 0, 0x80, 0x80, 0, 0x90]);
    }

    /// <summary>Szkielet z jedną kością w środku modelu.</summary>
    private static byte[] CreateSkeleton()
    {
        var data = new byte[0x140];
        foreach (var (at, value) in new[] { (0x3C, 1), (0x74, 1), (0x84, -1) }) // Jeden model, jedna kość, bez nadrzędnej.
            BitConverter.TryWriteBytes(data.AsSpan(at), value);
        foreach (var at in new[] { 0xA4, 0xCC, 0xE0, 0xF4, 0x108 }) // Obrót i macierz bez zmian.
            BitConverter.TryWriteBytes(data.AsSpan(at), 1f);
        "Root"u8.CopyTo(data.AsSpan(0x120));
        return CreateGranny(data, [0x40, 0, 0x60, 0x60, 0, 0x64, 0x68, 0, 0x70, 0x78, 0, 0x80, 0x80, 0, 0x120]);
    }

    /// <summary>Plik Granny z jedną sekcją.</summary>
    /// <param name="links">Wskaźniki po trzy liczby: miejsce, sekcja i cel.</param>
    private static byte[] CreateGranny(byte[] data, int[] links)
    {
        const int table = 40, start = 32 + table + 44;
        int[] header = [6, 0, 0, table, 1, 0, 0, 0, 0, unchecked((int)0x80000013)];
        int[] section = [0, start, data.Length, data.Length, 4, 0, 0, start + data.Length, links.Length / 3, 0, 0];
        return
        [
            .. Convert.FromHexString("b867b0caf86db10f84728c7e5e19001e"), .. new byte[16],
            .. header.Concat(section).SelectMany(BitConverter.GetBytes), .. data, .. links.SelectMany(BitConverter.GetBytes),
        ];
    }

    /// <summary>Nagranie z jedną cząsteczką, która przez cały czas stoi w miejscu.</summary>
    private static byte[] CreateParticles()
    {
        byte[][] keys = [new byte[14], new byte[6], [0, 0, .. BitConverter.GetBytes(1f), .. BitConverter.GetBytes(1f)], [0, 0, 255, 255, 255, 255], new byte[4]];
        var (lists, at) = (new List<byte>(), 12 + 34);
        foreach (var key in keys)
        {
            lists.AddRange([1, 0, .. BitConverter.GetBytes(at)]);
            at += key.Length;
        }
        byte[] content = [.. BitConverter.GetBytes(60f), .. BitConverter.GetBytes(30f), 1, 0, 0, 0, 0, 0, 0xFF, 0x7F, .. lists, .. keys.SelectMany(key => key)];
        return [.. BitConverter.GetBytes(content.Length), .. content];
    }

    /// <summary>Siatka z jednym trójkątem, w blokach: numer, długość razy dwa, treść.</summary>
    /// <param name="hasBones">Rusza nią pierwsza kość szkieletu.</param>
    private static byte[] CreateGeometry(bool hasBones = false)
    {
        byte[] positions = [.. new float[] { 0, 0, 0, 1, 0, 0, 0, 0, 1 }.SelectMany(BitConverter.GetBytes)];
        byte[] part = [.. Vector(2, 3, positions), .. Vector(3, 3, new byte[60]), .. hasBones ? Vector(4, 3, new byte[72]) : [], .. Vector(5, 3, [0, 0, 1, 0, 2, 0]), .. Vector(7, 1, [0, 0, 1, 0, 2, 0])];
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
