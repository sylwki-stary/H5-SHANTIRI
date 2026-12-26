using System.Numerics;
using System.Text;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Kits;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Gałąź klocka: odnośniki aż do końca, podmiana dalszych plików, pliki z dysku i ich zapis w modzie.</summary>
public sealed class BranchTests : IDisposable
{
    private const string Sign = "MapObjects/Sign.(AdvMapSignShared).xdb", Model = "Look/Sign.(Model).xdb", Wood = "Look/Wood.(Texture).xdb";
    private const string Mesh = "bin/Geometries/11111111-1111-1111-1111-111111111111";
    private const string Own = "MapObjects/Shantiri/Znak";

    private readonly GameFixture _game = new();
    private readonly string _disk = Directory.CreateTempSubdirectory("shantiri-dysk-").FullName;

    public BranchTests() => _game.AddArchive("data/data.pak",
        (Sign, """
            <AdvMapSignShared><Model href="/Look/Sign.(Model).xdb#xpointer(/Model)"/><blockedTiles/><holeTiles><Item><x>0</x><y>0</y></Item></holeTiles><activeTiles><Item><x>0</x><y>0</y></Item></activeTiles>
            <messagesFileRef/></AdvMapSignShared>
            """, GameFixture.Old),
        ("MapObjects/Other.(AdvMapSignShared).xdb", "<AdvMapSignShared><Model href=\"/Look/Sign.(Model).xdb#xpointer(/Model)\"/></AdvMapSignShared>", GameFixture.Old),
        (Model, """
            <Model><Materials><Item href="#n:inline(Material)" id="m1"><Material><Texture href="Wood.(Texture).xdb#xpointer(/Texture)"/><Bump/><Nieznane>ą</Nieznane></Material></Item>
            <Item href="Metal.(Material).xdb#xpointer(/Material)"/></Materials><Skeleton/><Geometry href="Sign.(Geometry).xdb#xpointer(/Geometry)"/><Animations/></Model>
            """, GameFixture.Old),
        ("Look/Metal.(Material).xdb", "<Material/>", GameFixture.Old),
        ("Look/Sign.(Geometry).xdb", "<Geometry><uid>11111111-1111-1111-1111-111111111111</uid><AIGeometry/></Geometry>", GameFixture.Old),
        (Mesh, "siatka", GameFixture.Old),
        (Wood, "<Texture><SrcName href=\"C:\\Wood.tga\"/><DestName href=\"Wood.dds\"/><AddrType>CLAMP</AddrType><Format>TF_DXT1</Format><Width>4</Width><Height>4</Height></Texture>", GameFixture.Old),
        ("Look/Wood.dds", "drewno", GameFixture.Old),
        ("Look/Gold.(Texture).xdb", "<Texture><DestName href=\"Gold.dds\"/></Texture>", GameFixture.Old),
        ("Look/Gold.dds", "zloto", GameFixture.Old));

    public void Dispose()
    {
        _game.Dispose();
        Directory.Delete(_disk, recursive: true);
    }

    [Fact]
    public void Branch_shows_every_link_down_to_the_data()
    {
        var library = Load();

        var root = BranchNode.Read(library, Open(library), MapObjectSlot.Model);

        Assert.Equal("""
            Model: Look/Sign.(Model).xdb
              Materiał 1: (Material)
                Tekstura: Look/Wood.(Texture).xdb
                  Obraz: Look/Wood.dds
                Bump: brak
                Połysk: brak
                Lustro: brak
                Szczegóły: brak
              Materiał 2: Look/Metal.(Material).xdb
                Tekstura: brak
                Bump: brak
                Połysk: brak
                Lustro: brak
                Szczegóły: brak
              Szkielet: brak
              Siatka: Look/Sign.(Geometry).xdb
                Dane: bin/Geometries/11111111-1111-1111-1111-111111111111
                Bryła do zderzeń: brak
            """.ReplaceLineEndings("\n"), Describe(root, ""));
        Assert.Equal(root.All.Select(node => node.Id).Distinct().Count(), root.All.Count());
        Assert.True(BranchNode.FindFiles(library, Open(library), [MapObjectSlot.Model]).SetEquals(
            [Model, Wood, "Look/Wood.dds", "Look/Metal.(Material).xdb", "Look/Sign.(Geometry).xdb", Mesh]));
    }

    [Fact]
    public void Animation_set_names_its_moves()
    {
        _game.AddArchive("data/moves.pak",
            ("Look/Set.(AnimSet).xdb", "<AnimSet><animations><Item><Kind>idle00</Kind><Anim href=\"Idle.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)\"/></Item><Item><Kind>death</Kind><Anim/></Item></animations></AnimSet>", GameFixture.Old),
            ("Look/Idle.(BasicSkelAnim).xdb", "<BasicSkelAnim><Sound/><Effect href=\"/Look/Loop.(Effect).xdb#xpointer(/Effect)\"/><SpeedLineMaterial/></BasicSkelAnim>", GameFixture.Old),
            // Zepsuty plik, który wraca na początek gałęzi.
            ("Look/Loop.(Effect).xdb", "<Effect><Instances/><Lights/><Models><Item href=\"/Look/Idle.(BasicSkelAnim).xdb#xpointer(/ModelInstance)\"/></Models></Effect>", GameFixture.Old));
        var library = Load();
        var design = Open(library).SetBlock(MapObjectSlot.Animations, library.GetFile("Look/Set.(AnimSet).xdb"));

        var root = BranchNode.Read(library, design, MapObjectSlot.Animations);

        Assert.Equal("""
            Animacje: Look/Set.(AnimSet).xdb
              Ruch idle00: Look/Idle.(BasicSkelAnim).xdb
                Dźwięk: brak
                Efekt: Look/Loop.(Effect).xdb
                  Model 1: Look/Idle.(BasicSkelAnim).xdb
                Smuga broni: brak
              Ruch death: brak
            """.ReplaceLineEndings("\n"), Describe(root, ""));
        Assert.Contains("wyżej", root.All.First(node => node.Link.Title == "Model 1").Problem);
    }

    [Fact]
    public void Changed_texture_moves_only_the_files_on_the_way_to_it()
    {
        var game = Load();
        var design = Open(game) with { Name = "Znak" };

        design = Change(game, design, "Tekstura", "Look/Gold.(Texture).xdb");

        // Zmieniła się tylko lokalna kopia modelu, i to w jednym miejscu.
        var (path, content) = Assert.Single(design.Files);
        Assert.Equal(Model, path);
        Assert.Equal(Text(game, Model).Replace("Wood.(Texture)", "/Look/Gold.(Texture)"), Encoding.UTF8.GetString(content));
        var (attached, view) = design.Attach(game);
        Assert.Empty(attached.ChangedFields);
        Assert.Contains("Gold", Text(view, Model));
        Assert.Contains("Wood", Text(game, Model));

        var result = game.SaveMapObject(ModPath, attached);

        Assert.Equal([$"{Own}/Sign.(Model).xdb"], result.Moves.Values);
        Assert.Equal([$"{Own}/Znak.(AdvMapSignShared).xdb", $"{Own}/Name.txt", $"{Own}/Sign.(Model).xdb", "MapObjects/_(AdvMapObjectLink)/Shantiri/Znak.(AdvMapObjectLink).xdb"], result.Files.Keys);
        game = Load();
        var saved = MapObjectDesign.Open(game, game.GetFile(result.Path)!);
        Assert.Equal($"{Own}/Sign.(Model).xdb", saved.Current.Find("Model")!.Link!.Path);
        var root = BranchNode.Read(game, saved, MapObjectSlot.Model);
        // Odnośniki względne prowadzą tam, gdzie prowadziły przed przeniesieniem.
        Assert.Equal(["Look/Gold.(Texture).xdb", "Look/Gold.dds", "Look/Metal.(Material).xdb", "Look/Sign.(Geometry).xdb", Mesh], root.All.Skip(1).Select(node => node.Link.Path).Where(link => link.Length > 0));
        Assert.DoesNotContain(saved.FindProblems(saved.ReadLook(game)), problem => problem.IsFit); // Własna kopia modelu ma tę samą dziurę w gruncie co oryginał.
        Assert.Contains("Wood", Text(game, Model)); // Inne obiekty mają dalej model z gry.
        Assert.DoesNotContain(root.All, node => node.Link is { Path.Length: > 0, File: null });
    }

    [Fact]
    public void Motions_are_found_in_every_branch()
    {
        AddMotions();
        var library = Load();
        var design = Open(library).SetBlock(MapObjectSlot.Animations, library.GetFile("Look/Set.(AnimSet).xdb")).SetBlock(MapObjectSlot.Effect, library.GetFile("Fx/Flag.(Effect).xdb"))
            .SetBlock(MapObjectSlot.Model, library.GetFile("Look/Wheel.(Model).xdb"));

        Assert.Equal(
        [
            "Turn: Model, Szkielet. gra bierze ruch obiektu z klocka Animacje",
            "Idle: Animacje. ",
            "Wave: Animacje, Ruch idle00, Efekt, Model 1. ",
            "Death: Animacje. obiekt na mapie powtarza tylko ruch idle00",
            "Wave: Animacje, Ruch death, Efekt, Model 1. gra tylko razem ze swoim ruchem z zestawu",
            "Turn: Efekt, Model 1, Model, Szkielet. model w efekcie bierze ruch z pola SkelAnim",
            "Wave: Efekt, Model 1. ",
            "Turn: Efekt, Model 2. model w efekcie nie ma szkieletu",
            "Idle: Efekt, Model 3. ",
            "Wave: Efekt, Model 3, Ruch, Efekt, Model 1. efektu ruchu, który sam jest w efekcie, gra nie odtwarza",
        ], MapObjectMotion.Read(library, design).Select(motion => $"{motion.Name}: {motion.Place}. {motion.Obstacle}"));
    }

    [Fact]
    public void Effect_moves_an_object_without_an_animation_set()
    {
        AddMotions();
        var library = Load();
        var design = Open(library) with { Name = "Znak" };
        design = design.SetBlock(MapObjectSlot.Effect, library.GetFile("Fx/Flag.(Effect).xdb"));

        var look = design.ReadLook(library);

        // Sam obiekt nie ma zestawu, a i tak nic nie stoi bez ruchu.
        Assert.Contains(look.Motions, motion => motion is { Plays: true, Place: "Efekt, Model 1" });
        Assert.Null(look.Spare);
        Assert.DoesNotContain(design.FindProblems(look with { Animations = [new("Efekt obiektu", "", new("", "", []))] }), problem => problem.Text.Contains("idle00"));
    }

    [Theory]
    [InlineData("Look/Wheel.(Model).xdb", "Turn", true)] // Ruch jest tylko w szkielecie.
    [InlineData("Look/Flag.(Model).xdb", "Idle", false)] // Modelem porusza tylko efekt.
    public void Motion_from_the_depth_becomes_the_animation_set(string model, string clip, bool isInModel)
    {
        AddMotions();
        var library = Load();
        var design = (Open(library) with { Name = "Znak" }).SetBlock(MapObjectSlot.Model, library.GetFile(model));
        var look = design.ReadLook(library);
        Assert.Equal((clip, isInModel), (look.Spare!.Clip.ShortName, look.Spare.IsInModel));
        Assert.Contains(design.FindProblems(look), problem => problem.IsFit && problem.Text.Contains(clip));

        (design, var view) = design.Fit(look.Use).UseMotion(library, library, look.Spare.Clip).Attach(library);

        Assert.Contains(MapObjectMotion.Read(view, design), motion => motion is { Plays: true, IsDeep: false } && motion.Name == clip);
        Assert.Null(design.ReadLook(view).Spare);
        library.SaveMapObject(ModPath, design);
        library = Load();
        var saved = MapObjectDesign.Open(library, library.GetFile($"{Own}/Znak.(AdvMapSignShared).xdb")!);
        var set = saved.Current.Find("AnimSet")!.Link!.File!;
        Assert.StartsWith(Own, set.Path);
        Assert.Contains("<Kind>idle00</Kind>", Text(library, set.Path));
        Assert.Contains(MapObjectMotion.Read(library, saved), motion => motion is { Plays: true, IsDeep: false } && motion.Name == clip);
    }

    /// <summary>Koło, które rusza szkielet, i chorągiew, którą rusza efekt.</summary>
    private void AddMotions()
    {
        const string flag = "<Item href=\"#n:inline(ModelInstance)\" id=\"f\"><ModelInstance><Model href=\"/Look/Flag.(Model).xdb#xpointer(/Model)\"/><SkelAnim href=\"/Look/Wave.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)\"/></ModelInstance></Item>";
        _game.AddArchive("data/motions.pak",
            ("Look/Wheel.(Model).xdb", "<Model><Skeleton href=\"#n:inline(Skeleton)\" id=\"s\"><Skeleton><Animations><Item href=\"/Look/Turn.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)\"/></Animations></Skeleton></Skeleton></Model>", GameFixture.Old),
            ("Look/Flag.(Model).xdb", "<Model><Skeleton href=\"/Look/Flag.(Skeleton).xdb#xpointer(/Skeleton)\"/></Model>", GameFixture.Old),
            ("Look/Flag.(Skeleton).xdb", "<Skeleton><Animations/></Skeleton>", GameFixture.Old),
            ("Look/Set.(AnimSet).xdb", "<AnimSet><animations><Item><Kind>idle00</Kind><Anim href=\"Idle.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)\"/></Item><Item><Kind>death</Kind><Anim href=\"Death.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>", GameFixture.Old),
            ("Look/Idle.(BasicSkelAnim).xdb", "<BasicSkelAnim><Effect href=\"/Fx/Small.(Effect).xdb#xpointer(/Effect)\"/></BasicSkelAnim>", GameFixture.Old),
            ("Look/Death.(BasicSkelAnim).xdb", "<BasicSkelAnim><Effect href=\"/Fx/Small.(Effect).xdb#xpointer(/Effect)\"/></BasicSkelAnim>", GameFixture.Old),
            ("Look/Turn.(BasicSkelAnim).xdb", "<BasicSkelAnim/>", GameFixture.Old),
            ("Look/Wave.(BasicSkelAnim).xdb", "<BasicSkelAnim/>", GameFixture.Old),
            ("Fx/Small.(Effect).xdb", $"<Effect><Models>{flag}</Models></Effect>", GameFixture.Old),
            ("Fx/Flag.(Effect).xdb", $"""
                <Effect><Models>{flag.Replace("Flag.(Model)", "Wheel.(Model)")}
                <Item href="#n:inline(ModelInstance)" id="g"><ModelInstance><Model href="/Look/Sign.(Model).xdb#xpointer(/Model)"/><SkelAnim href="/Look/Turn.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)"/></ModelInstance></Item>
                <Item href="#n:inline(ModelInstance)" id="h"><ModelInstance><Model href="/Look/Flag.(Model).xdb#xpointer(/Model)"/><SkelAnim href="/Look/Idle.(BasicSkelAnim).xdb#xpointer(/BasicSkelAnim)"/></ModelInstance></Item></Models></Effect>
                """, GameFixture.Old));
    }

    [Fact]
    public void Changed_game_files_can_keep_their_paths_and_go_back()
    {
        var game = Load();
        var file = Path.Combine(_disk, "Moje drewno.png");
        File.WriteAllBytes(file, PngFile.Write(new(8, 8, new byte[8 * 8 * 4])));
        var design = Open(game) with { Name = "Znak" };
        var place = Node(game, design, "Tekstura");
        design = design.Insert(game, game, place, game.ImportFile(file, "Texture", place.Link.File));
        Assert.Equal([Model], design.FindSharedFiles(game));

        var result = game.SaveMapObject(ModPath, design with { KeepsPaths = true });

        // Zmieniony model zostaje pod ścieżką z gry, a nowa tekstura należy do obiektu.
        Assert.Equal((Model, $"{Own}/Moje_drewno.dds"), (result.Moves[Model], result.Moves["Shantiri/Nowe/Moje_drewno/Moje_drewno.dds"]));
        game = Load();
        Assert.Contains($"/{Own}/Moje_drewno.(Texture).xdb", Text(game, Model));
        Assert.Equal((2, "Znaki.h5u"), (game.GetFile(Model)!.Versions.Count, game.GetFile(Model)!.Winner.Source.Name));
        var saved = MapObjectDesign.Open(game, game.GetFile(result.Path)!);
        Assert.Equal(Model, saved.Current.Find("Model")!.Link!.Path);
        Assert.DoesNotContain(BranchNode.Read(game, saved, MapObjectSlot.Model).All, node => node.Link is { Path.Length: > 0, File: null });

        // Powrót do oryginału to brak pliku w modzie, a nie jego druga kopia.
        Assert.NotNull(game.FindOriginal(game.GetFile(Model)!));
        saved = saved.RestoreFile(game, Model);
        game.SaveMapObject(ModPath, saved with { KeepsPaths = true });
        game = Load();
        Assert.Single(game.GetFile(Model)!.Versions);
        Assert.Contains("Wood", Text(game, Model));
        Assert.Null(game.FindOriginal(game.GetFile(Model)!));
    }

    [Fact]
    public void Changed_mesh_data_gets_its_own_identifier_once()
    {
        var game = Load();
        var design = (Open(game) with { Name = "Znak" }).SetFiles(game, [new(Mesh, "nowa"u8.ToArray())]);

        var result = game.SaveMapObject(ModPath, design);

        var mesh = result.Moves[Mesh];
        Assert.StartsWith("bin/Geometries/", mesh);
        Assert.NotEqual(Mesh, mesh);
        game = Load();
        Assert.Equal(("siatka", "nowa"), (Text(game, Mesh), Text(game, mesh)));

        // Następny zapis tego samego obiektu zostaje przy swoich plikach.
        var saved = MapObjectDesign.Open(game, game.GetFile(result.Path)!).SetFiles(game, [new(mesh, "nowsza"u8.ToArray())]);
        Assert.True(saved.IsChanged);
        var next = game.SaveMapObject(ModPath, saved);
        Assert.Equal(mesh, next.Moves[mesh]);
        game = Load();
        Assert.Equal("nowsza", Text(game, mesh));
        Assert.Equal(mesh, Node(game, MapObjectDesign.Open(game, game.GetFile(result.Path)!), "Dane").Link.Path);
    }

    [Fact]
    public void File_the_object_does_not_use_stays_out_of_the_mod()
    {
        var game = Load();
        var design = (Open(game) with { Name = "Znak" }).SetFiles(game, [new("Look/Gold.dds", "inne"u8.ToArray())]);

        var result = game.CreateMapObject(design);

        Assert.Empty(result.Moves);
        Assert.Equal(3, result.Files.Count);
        // Zawartość taka jak w grze przestaje być zmianą.
        Assert.False((design with { Name = "" }).SetFiles(game, [new("Look/Gold.dds", "zloto"u8.ToArray())]).IsChanged);
    }

    [Fact]
    public void Changed_file_opens_from_every_library()
    {
        // Po zmianie okno trzyma przez chwilę plik z poprzedniego spisu.
        var game = Load();
        var file = game.WithFiles(new Dictionary<string, byte[]> { [Wood] = "<Texture/>"u8.ToArray() }).GetFile(Wood)!;

        Assert.Empty(game.ReadObject(file).Fields);
        Assert.NotEmpty(game.ReadObject(game.GetFile(Wood)!).Fields);
    }

    [Fact]
    public void Empty_and_missing_places_can_be_filled()
    {
        var game = Load();
        var design = Open(game);
        var root = BranchNode.Read(game, design, MapObjectSlot.Model);
        var gold = game.GetFile("Look/Gold.(Texture).xdb");

        // Puste pole, pole, którego nie ma, i obiekt zapisany jednym znacznikiem.
        foreach (var id in root.All.Where(node => node.Link.Title is "Bump" or "Połysk").Select(node => node.Id).ToArray())
        {
            var (now, view) = design.Attach(game);
            design = now.SetLink(view, game, BranchNode.Read(view, now, MapObjectSlot.Model).All.First(node => node.Id == id), gold);
        }

        Assert.Contains("<Bump href=\"/Look/Gold.(Texture).xdb#xpointer(/Texture)\"/><Nieznane>ą</Nieznane><Gloss href=\"/Look/Gold.(Texture).xdb#xpointer(/Texture)\"/></Material>", Encoding.UTF8.GetString(design.Files[Model]));
        Assert.Equal("<Material><Bump href=\"/Look/Gold.(Texture).xdb#xpointer(/Texture)\"/><Gloss href=\"/Look/Gold.(Texture).xdb#xpointer(/Texture)\"/></Material>",
            Encoding.UTF8.GetString(design.Files["Look/Metal.(Material).xdb"]));
        // Wyjęty materiał zostawia puste miejsce, żeby pozostałe nie zmieniły numerów.
        var (last, library) = design.Attach(game);
        design = last.SetLink(library, game, Node(library, last, "Materiał 1"), null);
        Assert.Equal(["Materiał 1", "Materiał 2"], BranchNode.Read(design.Attach(game).Library, design, MapObjectSlot.Model).Links.Take(2).Select(node => node.Link.Title));
    }

    [Theory]
    [InlineData(8, 8, "")]
    [InlineData(7, 9, "7×9")]
    public void Picture_from_the_disk_becomes_a_texture_with_the_old_settings(int width, int height, string note)
    {
        var game = Load();
        var design = Open(game) with { Name = "Znak" };
        var file = Path.Combine(_disk, "Moje drewno.png");
        File.WriteAllBytes(file, PngFile.Write(new(width, height, [.. Enumerable.Repeat<byte>(200, width * height * 4)])));
        var place = Node(game, design, "Tekstura");

        var import = game.ImportFile(file, "Texture", place.Link.File);
        design = design.Insert(game, game, place, import);

        Assert.Equal("Shantiri/Nowe/Moje_drewno/Moje_drewno.(Texture).xdb", import.Path);
        Assert.Equal(note.Length > 0 ? 1 : 0, import.Notes.Count(text => text.Contains(note)));
        var (attached, view) = design.Attach(game);
        var texture = view.ReadObject(view.GetFile(import.Path)!);
        Assert.Equal(("CLAMP", "TF_DXT5", "8", "8"), (texture.Find("AddrType")!.Text, texture.Find("Format")!.Text, texture.Find("Width")!.Text, texture.Find("Height")!.Text));
        Assert.Equal((8, 8), view.ReadContent(texture.ContentFile!) is TextureContent content ? (content.Width, content.Height) : default);
        Assert.Contains(view.Files, item => item.Path == import.Path && item.ObjectType == "Texture");
        // Drugi taki sam plik dostaje własny folder.
        Assert.Equal("Shantiri/Nowe/Moje_drewno_2/Moje_drewno.(Texture).xdb", view.ImportFile(file, "Texture", null).Path);

        var result = game.SaveMapObject(ModPath, attached);

        game = Load();
        var saved = BranchNode.Read(game, MapObjectDesign.Open(game, game.GetFile(result.Path)!), MapObjectSlot.Model);
        Assert.Equal([$"{Own}/Sign.(Model).xdb", $"{Own}/Moje_drewno.(Texture).xdb", $"{Own}/Moje_drewno.dds"], saved.All.Select(node => node.Link.Path).Where(path => path.StartsWith(Own)));
        Assert.DoesNotContain(game.Files, item => item.Path.StartsWith("Shantiri/Nowe"));
    }

    [Fact]
    public void Ready_dds_is_taken_byte_for_byte()
    {
        var file = Path.Combine(_disk, "a.dds");
        var content = DdsWriter.Write(new(16, 8, new byte[16 * 8 * 4]), DdsFormat.Dxt3);
        File.WriteAllBytes(file, content);

        var import = Load().ImportFile(file, "Texture", null);

        Assert.Equal(content, import.Files["Shantiri/Nowe/a/a.dds"]);
        Assert.Contains("<Format>TF_DXT3</Format>", Encoding.UTF8.GetString(import.Files[import.Path]));
    }

    [Fact]
    public void Object_from_the_disk_brings_the_files_it_needs()
    {
        // Rozpakowany mod: odnośniki od korzenia, względne i przez identyfikator.
        Write("Moj/Zamek.(Model).xdb", """
            <Model><Materials><Item href="/Tekstury/Mur.(Material).xdb#xpointer(/Material)"/></Materials><Skeleton/><Geometry href="Zamek.(Geometry).xdb#xpointer(/Geometry)"/>
            <Animations><Item href="/Brak/Ruch.(BasicSkelAnim).xdb"/><Item href="../../poza.xdb"/></Animations></Model>
            """);
        Write("Moj/Zamek.(Geometry).xdb", "<Geometry><uid>22222222-2222-2222-2222-222222222222</uid></Geometry>");
        Write("bin/Geometries/22222222-2222-2222-2222-222222222222", "zamek");
        Write("Tekstury/Mur.(Material).xdb", "<Material><Texture href=\"/Look/Wood.(Texture).xdb#xpointer(/Texture)\"/></Material>");
        Write("Look/Wood.(Texture).xdb", Text(Load(), Wood)); // Taki sam jak w grze.
        var game = Load();

        var import = game.ImportFile(Path.Combine(_disk, "Moj", "Zamek.(Model).xdb"), "Model", null);

        Assert.Equal(["Shantiri/Nowe/Zamek/Zamek.(Model).xdb", "Tekstury/Mur.(Material).xdb", "Shantiri/Nowe/Zamek/Zamek.(Geometry).xdb", "bin/Geometries/22222222-2222-2222-2222-222222222222"], import.Files.Keys);
        var note = Assert.Single(import.Notes);
        Assert.Contains("Brak/Ruch.(BasicSkelAnim).xdb", note);

        var design = (Open(game) with { Name = "Znak" }).Insert(game, game, BranchNode.Read(game, Open(game), MapObjectSlot.Model), import);
        var result = game.SaveMapObject(ModPath, design);
        Assert.Equal(4, result.Moves.Count);
        game = Load();
        var saved = BranchNode.Read(game, MapObjectDesign.Open(game, game.GetFile(result.Path)!), MapObjectSlot.Model);
        Assert.Equal("zamek", Text(game, saved.All.Single(node => node.Link.Title == "Dane").Link.Path));

        Assert.Contains("Model", Assert.Throws<InvalidDataException>(() => game.ImportFile(Path.Combine(_disk, "Moj", "Zamek.(Model).xdb"), "Effect", null)).Message);
    }

    [Fact]
    public void Recording_takes_the_settings_of_the_sound_it_replaces()
    {
        _game.AddArchive("data/sounds.pak", ("Fx/Bell.(Sound).xdb", "<Sound><Loop>true</Loop><EndingSamples>5</EndingSamples><NeedLocalization>true</NeedLocalization><uid>33333333-3333-3333-3333-333333333333</uid></Sound>", GameFixture.Old));
        var library = Load();
        var file = Path.Combine(_disk, "dzwon.wav");
        File.WriteAllBytes(file, [.. "RIFF"u8, .. BitConverter.GetBytes(40), .. "WAVEfmt "u8, .. BitConverter.GetBytes(16), 1, 0, 1, 0, .. BitConverter.GetBytes(22050), .. BitConverter.GetBytes(44100), 2, 0, 16, 0,
            .. "data"u8, .. BitConverter.GetBytes(4), 1, 0, 2, 0]);

        var import = library.ImportFile(file, "Sound", library.GetFile("Fx/Bell.(Sound).xdb"));

        library = library.WithFiles(import.Files);
        var sound = library.GetFile(import.Path)!;
        var read = library.ReadSound(sound, library.ReadObject(sound))!;
        Assert.True(read.IsLooped);
        Assert.StartsWith("bin/Sounds/", read.Path);
        Assert.Contains("wstaw", Assert.Throws<InvalidDataException>(() => library.ImportFile(file, "Sound", null)).Message);
    }

    private string ModPath => Path.Combine(_game.Path, "UserMODs", "Znaki.h5u");

    private IResourceLibrary Load() => _game.Load().WithLinks(TestContext.Current.CancellationToken);

    [Fact]
    public void Model_from_an_editor_becomes_a_block_with_its_own_files()
    {
        // Dwa klocki, z czego jeden ma teksturę. Całość leży z boku i wisi w powietrzu.
        var (house, roof) = (ExchangeFixture.CreateBox("House", 0, new(10, 0, 6), new(2, 2, 2), _ => []), ExchangeFixture.CreateBox("Roof", 1, new(10, 0, 7.5f), new(3, 3, 1), _ => []));
        var file = Path.Combine(_disk, "Moja chata.glb");
        File.WriteAllBytes(file, GltfWriter.Write(new([new("House", -1, GltfTransform.Identity, 0), new("Roof", -1, GltfTransform.Identity, 1)],
            [new("House", [PartReader.ToPrimitive(house, 0)]), new("Roof", [PartReader.ToPrimitive(roof, 1)])],
            [new("Wall", Vector4.One, 0), new("Tiles", new(0.5f, 0.1f, 0.1f, 1), -1)], [new("Wall", PngFile.Write(ExchangeFixture.Paint(8, 8, 200, 100, 50)))], [], [], [])));
        var game = Load();

        var import = game.ImportFile(file, "Model", game.GetFile(Model), scale: 0.5f);
        Assert.StartsWith("Shantiri/Nowe/Moja_chata/", import.Path);
        Assert.All(import.Files.Keys, path => Assert.Null(game.GetFile(path)));
        Assert.Contains(import.Notes, note => note.Contains("na ziemi", StringComparison.Ordinal));

        var design = (Open(game) with { Name = "Znak" }).Insert(game, game, BranchNode.Read(game, Open(game), MapObjectSlot.Model), import);
        Check(design.Attach(game).Library, import.Path);
        var result = game.SaveMapObject(ModPath, design);
        game = Load();
        var root = BranchNode.Read(game, MapObjectDesign.Open(game, game.GetFile(result.Path)!), MapObjectSlot.Model);
        Assert.StartsWith(Own, root.Link.Path);
        Assert.DoesNotContain(root.All, node => node.Link.Path.Length > 0 && node.Link.File is null);
        Check(game, root.Link.Path);
        Assert.Equal("siatka", Text(game, Mesh));

        // Tam, gdzie pasuje co innego, model nie wejdzie, a zepsuty plik niczego nie robi.
        Assert.Throws<InvalidDataException>(() => game.ImportFile(file, "Texture", null));
        File.WriteAllBytes(file, [1, 2, 3]);
        Assert.Throws<InvalidDataException>(() => game.ImportFile(file, "Model", null));

        static void Check(IResourceLibrary library, string path)
        {
            var model = ExchangeFixture.Read(library, path);
            Assert.Equal((2, 72), (model.Parts.Count, model.Parts.Sum(part => part.Mesh.Indices.Length)));
            Assert.InRange(Vector3.Distance(new(-0.75f, -0.75f, 0), model.Min) + Vector3.Distance(new(0.75f, 0.75f, 1.5f), model.Max), 0, 0.01f);
            Assert.NotNull(model.Parts[0].Material.Texture);
        }
    }

    private void Write(string path, string content)
    {
        var full = Path.Combine(_disk, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private static MapObjectDesign Open(IResourceLibrary library) => MapObjectDesign.Open(library, library.GetFile(Sign)!);

    private static BranchNode Node(IResourceLibrary library, MapObjectDesign design, string title) =>
        BranchNode.Read(library, design, MapObjectSlot.Model).All.First(node => node.Link.Title == title);

    private static MapObjectDesign Change(IResourceLibrary game, MapObjectDesign design, string title, string target) =>
        design.SetLink(game, game, Node(game, design, title), game.GetFile(target));

    private static string Text(IResourceLibrary library, string path) => Encoding.UTF8.GetString(library.ReadBytes(library.GetFile(path)!));

    private static string Describe(BranchNode node, string indent) =>
        $"{indent}{node.Link.Title}: {(node.Link.IsInline ? $"({node.Link.Type})" : node.Link.Path.Length > 0 ? node.Link.Path : "brak")}" + string.Concat(node.Links.Select(child => $"\n{Describe(child, indent + "  ")}"));
}
