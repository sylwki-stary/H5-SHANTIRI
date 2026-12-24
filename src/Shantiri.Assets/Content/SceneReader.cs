using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>
/// Składa scenę z obiektu ArenaDesc. Tak samo zapisane są menu główne, miasta, areny walki i napisy końcowe.
/// </summary>
// H5-Render: docs/pseudocode/town-scene.md §2 i §3, VA 00A867C0 (obiekty), 00A85F20 (efekty i światła)
internal sealed class SceneReader(ResourceLibrary library)
{
    // Bez przejazdu kamery scena nie ma własnej długości. Pasek odtwarzania potrzebuje jakiejś, a efekty bez końca i tak grają dalej.
    private const float DefaultDuration = 60;

    // Areny nie mają kamery w pliku, bo ustawia ją ekran walki. Odległość to dwa razy liczba z rodzaju areny, tu środkowa z pięciu.
    // H5-Render: docs/pseudocode/camera.md §8, VA 007D3990 i 007D34C0
    private const float ArenaPitch = -45, ArenaFieldOfView = 54, ArenaDistance = 2 * 21, ArenaHeight = -2;

    private readonly HashSet<string> _problems = [];

    public IReadOnlyCollection<string> Problems => _problems;

    public static bool IsScene(ResourceObject source) => source.Type == "ArenaDesc";

    /// <summary>Modele, światła i kamera. Lista części jest pusta, bo wszystko jest w scenie.</summary>
    public ModelContent Read(ResourceObject source, ResourceFile file)
    {
        var lightmaps = ReadLightmaps(source);
        var models = new ModelReader(library);
        IReadOnlyList<string> modelProblems = [];
        var actors = new List<SceneActor>();
        foreach (var (field, animations, item) in FindModels(source))
        {
            if (TryRead(() => library.ReadObject(field) is { } found ? models.Read(FileOf(field), found, allowsEmpty: true) : null) is not { } model)
            {
                _problems.Add($"Nie odczytano modelu sceny: {FileOf(field)}.");
                continue;
            }
            if (model.Parts.Count == 0)
                continue;
            modelProblems = model.Problems; // Czytnik zbiera problemy wszystkich swoich modeli.
            actors.Add(new(model with { Parts = [.. model.Parts.Select(part => AddLightmap(part, lightmaps))], Problems = [] }, ReadIdle(animations)) { Source = item });
        }

        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var actor in actors)
            (min, max) = (Vector3.Min(min, actor.Model.Min), Vector3.Max(max, actor.Model.Max));
        if (actors.Count == 0)
            (min, max) = (new(-1), new(1));
        var scene = new SceneContent(actors, ReadLights(source), ReadCamera(source.Find("initialCamPos")), ReadLight(source))
        {
            Sounds = FindSounds(source, file),
        };
        return new(file.Name, [], min, max, [.. _problems, .. modelProblems]) { Scene = scene };
    }

    /// <summary>Efekty sceny i przejazd kamery.</summary>
    public AnimationContent ReadAnimation(ResourceObject source)
    {
        var effects = new EffectReader(library);
        var effect = effects.ReadPlaced(FindEffects(source));
        var flight = ReadFlight(source);
        return new(new("", flight?.Duration ?? DefaultDuration, 0, [], [], []), 1, 0, [.. effects.Problems, .. _problems]) { Effect = effect, Flight = flight };
    }

    // Pola placement modeli gra nie czyta: leżą od razu we współrzędnych sceny.
    private IEnumerable<(ResourceField Model, ResourceField? Animations, SceneObject Source)> FindModels(ResourceObject source)
    {
        var chosen = source.Find(LookVariants.BuildingLevel);
        foreach (var (item, place) in ReadNumberedObjects(source))
        {
            if (item.Type == "ArenaEnvObject" && item.Find("Model") is { } model && IsSet(model))
                yield return (model, item.Find("AnimSet"), place);
            // Budynki miasta stoją w grze zawsze nieruchomo. H5-Render: docs/pseudocode/town-scene.md §3
            if (item.Type == "ArenaModObject" && FindLook(item, chosen)?.FirstOrDefault(field => field.Name == "Model") is { } look && IsSet(look))
                yield return (look, null, place);
        }
    }

    private IReadOnlyList<(ResourceField Effect, Matrix4x4 Place)> FindEffects(ResourceObject source)
    {
        var chosen = source.Find(LookVariants.BuildingLevel);
        ResourceObject[] objects = [.. ReadObjects(source)];
        var places = FindPlaces(objects);
        return
        [
            .. Find(source.Items("effects")),
            .. objects.Where(item => item.Type == "ArenaModObject")
                .SelectMany(item => Find(FindLook(item, chosen)?.FirstOrDefault(field => field.Name == "effects")?.Fields ?? [])),
        ];

        IEnumerable<(ResourceField, Matrix4x4)> Find(IEnumerable<ResourceField> items) =>
            from item in items
            let effect = Part(item, "Effect")
            where effect is not null && IsSet(effect)
            // Bez miejsca o tej nazwie efekt zostaje na początku układu sceny.
            select (effect, places.GetValueOrDefault(Part(item, "Locator")?.Text ?? "", Matrix4x4.Identity));
    }

    private static Dictionary<string, Matrix4x4> FindPlaces(IEnumerable<ResourceObject> objects)
    {
        var places = new Dictionary<string, Matrix4x4>();
        foreach (var item in objects.Where(item => item.Type == "ArenaLocObject"))
            places[item.Text("Name")] = ReadPlace(item.Text("placement"));
        return places;
    }

    // Dźwięk bez miejsca o tej nazwie gra pomija, inaczej niż efekt. H5-Render: docs/pseudocode/town-scene.md §2, VA 00A85F20
    private SceneSoundLinks FindSounds(ResourceObject source, ResourceFile file)
    {
        var (background, track) = FindBackground(source, file);
        var sounds = source.Items("sounds");
        var places = sounds.Count == 0 ? [] : FindPlaces(ReadObjects(source));
        return new(IsSet(background) ? [background!] : [], IsSet(track) ? [track!] : [],
        [
            .. from item in sounds
               let sound = Part(item, "SoundEffect")
               where IsSet(sound) && places.ContainsKey(Part(item, "Locator")?.Text ?? "")
               select new PlacedSoundLink(sound, places[Part(item, "Locator")!.Text].Translation, IsAlwaysPlaced: false),
        ]);
    }

    /// <summary>Tło i muzyka. Miasto bierze je z tabeli ras, menu ma utwór o stałej nazwie, a arena tło ze swojego pliku.</summary>
    // H5-Render: docs/pseudocode/sound-code.md §8, VA 0081B450 i 0081D320 (miasto), 0081B570 (arena); docs/pseudocode/menu-main-code.md, VA 006931A0
    // Założenie: scena menu to plik MainMenu, bo gra wskazuje go w kodzie, a badania nie podają ścieżki.
    // Muzyka areny zależy od ras obu stron, których tu nie ma, więc arena gra tylko utwór ze swojego pliku, o ile go ma.
    private (ResourceField? Background, ResourceField? Track) FindBackground(ResourceObject source, ResourceFile file)
    {
        var isMenu = file.Name.StartsWith("MainMenu.", StringComparison.OrdinalIgnoreCase);
        // Do spisu powiązań miasto jest dla programu zwykłą sceną. Potem widok otwiera się jeszcze raz.
        var town = library.GetUsers(file).Where(user => user.ObjectType == "AdvMapTownShared")
            .Select(user => TryRead(() => library.ReadObject(user))?.Text("Type")).FirstOrDefault(type => type is not null);
        if ((isMenu || town is not null) && library.Files.FirstOrDefault(item => item.Name.Equals("UIGameRoot.(UIGameRoot).xdb", StringComparison.OrdinalIgnoreCase)) is { } rootFile
            && TryRead(() => library.ReadObject(rootFile)) is { } root)
        {
            if (isMenu)
                return (null, root.Items("musics").FirstOrDefault(item => Part(item, "ID")?.Text == "MAIN_MENU_MUSIC_ID") is { } menu ? Part(menu, "Music") : null);
            var race = TryRead(() => library.ReadObject(root.Find("TableRaceMusic")))?.Items("objects").FirstOrDefault(row => Part(row, "race")?.Text == town);
            if (race is not null && Part(race, "musicInfo") is { } info)
                return (Part(info, "TownAmbientSoundSet"), Part(info, "TownMusic"));
        }
        return (source.Find("AmbientSound"), source.Find("Music"));
    }

    private IEnumerable<ResourceObject> ReadObjects(ResourceObject source) => ReadNumberedObjects(source).Select(item => item.Object);

    private IEnumerable<(ResourceObject Object, SceneObject Source)> ReadNumberedObjects(ResourceObject source)
    {
        foreach (var (index, field) in source.Items("objects").Index().Where(item => IsSet(item.Item)))
            if (TryRead(() => library.ReadObject(field)) is { } item)
                yield return (item, new(index + 1, field));
            else
                _problems.Add($"Nie odczytano obiektu sceny: {FileOf(field)}.");
    }

    // Miasto w grze bierze poziomy budynków z rozgrywki. Podgląd pokazuje te, które są zapisane w pliku, albo wybrany.
    // H5-Render: docs/pseudocode/town-scene.md §3, VA 00A85DE0; siatka pól walki na starcie jest wyłączona: VA 0050F2A0
    private static IReadOnlyList<ResourceField>? FindLook(ResourceObject building, ResourceField? chosen)
    {
        var levels = building.Items("upgrades");
        var level = building.Text("Name") == "grid" ? 0 : chosen is not null ? Math.Min((int)FieldValues.ToNumber(chosen), levels.Count - 1) : Math.Max(0, (int)building.Number("DefUpgLevel"));
        var ruin = Math.Max(0, (int)building.Number("DefRuinLevel"));
        return Ruins(level).ElementAtOrDefault(ruin)?.Fields ?? Ruins(levels.Count - 1).FirstOrDefault()?.Fields;

        IReadOnlyList<ResourceField> Ruins(int index) => levels.ElementAtOrDefault(index) is { } found ? Part(found, "ruins")?.Fields ?? [] : [];
    }

    /// <summary>Klip, który gra powtarza, gdy obiekt stoi.</summary>
    // H5-Render: docs/pseudocode/adventure-object-base.md, VA 004B6400
    internal const string Idle = "idle00";

    /// <param name="clip">Klip, który gra powtarza. Bez niego podgląd bierze pierwszy klip spoczynku.</param>
    internal AnimationContent? ReadIdle(ResourceField? field, string clip = Idle)
    {
        if (!IsSet(field))
            return null;
        var animations = TryRead(() => library.ReadObject(field))?.Items("animations") ?? [];
        var idle = FindKind(clip) ?? FindKind("idle") ?? animations.FirstOrDefault();
        if (idle is not null && ReadMotion(idle) is { } content)
            return content;
        _problems.Add($"Nie odczytano ruchu z zestawu {FileOf(field)}, więc jego model stoi.");
        return null;

        ResourceField? FindKind(string start) =>
            animations.FirstOrDefault(item => Part(item, "Kind")?.Text.StartsWith(start, StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>Wszystkie klipy zestawu, które da się odczytać.</summary>
    internal IReadOnlyList<AnimationContent> ReadMotions(ResourceField? field) =>
        IsSet(field) ? [.. (TryRead(() => library.ReadObject(field))?.Items("animations") ?? []).Select(ReadMotion).OfType<AnimationContent>()] : [];

    private AnimationContent? ReadMotion(ResourceField item)
    {
        if (Part(item, "Anim") is not { } animation || TryRead(() => new AnimationReader(library).Read(new("", "", animation))) is not { } content)
            return null;
        _problems.UnionWith(content.Problems);
        return content;
    }

    // H5-Render: docs/pseudocode/menu-main-code.md §2, VA 00694490; docs/engine/16-camera.md §7, VA 007D1B80 (znacznik), 007D2460 (kąt z kamery sceny)
    private CameraFlight? ReadFlight(ResourceObject source)
    {
        if (source.Find("cameraFlyupRole") is not { } role || Part(role, "Model") is not { } modelField || Part(role, "AnimSet") is not { } setField
            || !IsSet(modelField) || !IsSet(setField))
            return null;
        var flight = TryRead(() =>
        {
            if (library.ReadObject(modelField) is not { } model || library.ReadObject(model.Find("Skeleton")) is not { ContentFile: { } skeleton }
                || library.ReadObject(setField)?.Items("animations").FirstOrDefault() is not { } first
                || library.ReadObject(Part(first, "Anim")) is not { ContentFile: { } file } animation)
                return null;
            var clip = library.Read(file, GrannyReader.ReadClip);
            var start = clip.Markers.FirstOrDefault(marker => marker.Text == "B_cut")?.Time ?? 0;
            var speed = animation.Number("SpeedFactor", 1);
            return clip.Duration > start && speed > 0
                ? new CameraFlight(library.Read(skeleton, GrannyReader.ReadSkeleton), clip, speed, start, ReadCamera(source.Find("initialCamPos"))) : null;
        });
        if (flight is null)
            _problems.Add("Nie odczytano przejazdu kamery.");
        return flight;
    }

    // H5-Render: docs/pseudocode/camera.md §7, VA 007CE030: Pos to miejsce oka, a punkt patrzenia leży o Rod dalej.
    private static SceneCamera ReadCamera(ResourceField? field)
    {
        var camera = new ResourceObject("Camera", default, null, field?.Fields ?? []);
        var (eye, turn, rod, fieldOfView) = (camera.Vector("Pos"), camera.Vector("Rot"), camera.Number("Rod"), camera.Number("FOV"));
        if (eye == Vector3.Zero && rod == 0)
            return new(new(0, 0, ArenaHeight), ArenaDistance, 0, ArenaPitch, FindHeightAngle(ArenaFieldOfView));
        rod = Math.Max(rod, 1);
        var (pitchSin, pitchCos) = MathF.SinCos(turn.X * MathF.PI / 180);
        var (yawSin, yawCos) = MathF.SinCos(turn.Y * MathF.PI / 180);
        return new(eye + rod * new Vector3(-yawSin * pitchCos, yawCos * pitchCos, pitchSin), rod, turn.Y, turn.X, FindHeightAngle(fieldOfView > 0 ? fieldOfView : 35));
    }

    // Kąt z pliku jest poziomy dla obrazu 4:3. Gra na szerszym ekranie obcina wtedy górę i dół, a podgląd pokazuje zawsze całą wysokość.
    // H5-Render: docs/pseudocode/camera.md §4, VA 00CF7C30
    internal static float FindHeightAngle(float widthAngle) => 360 / MathF.PI * MathF.Atan(MathF.Tan(widthAngle * MathF.PI / 360) * 0.75f);

    private static IReadOnlyList<PointLight> ReadLights(ResourceObject source) =>
    [
        .. from item in source.Items("lights")
           let light = new ResourceObject("Light", default, null, item.Fields)
           where light.Flag("Enabled", true) && light.Number("Radius") > 0
           select new PointLight(light.Vector("Position"), light.Number("Radius"), Vector3.Min(light.Vector("Color") * light.Number("Intensity", 1), Vector3.One))
               { IsStill = true },
    ];

    // Gra losuje jedno światło z listy. Podgląd bierze pierwsze, żeby za każdym razem wyglądał tak samo. H5-Render: docs/pseudocode/town-scene.md §4
    private SceneLight? ReadLight(ResourceObject source)
    {
        if (source.Items("AmbientLights").FirstOrDefault(IsSet) is not { } field)
            return null;
        if (TryRead(() => library.ReadObject(field) is { } light ? LightReader.Read(library, FileOf(field), light) : null) is { } found)
            return found;
        _problems.Add($"Nie odczytano światła sceny: {FileOf(field)}.");
        return null;
    }

    /// <summary>Gotowe obrazy światła. Większość scen poza miastami ich nie ma.</summary>
    // H5-Render: docs/pseudocode/lighting.md §9, VA 008F4F70 (lista) i 004FACF0 (obraz)
    private ModelTexture[] ReadLightmaps(ResourceObject source)
    {
        if (source.ContentFile is not { } file)
            return [];
        var images = TryRead(() => library.Read(file, ReadLightmaps));
        if (images is null)
            _problems.Add("Nie odczytano gotowego światła tej sceny.");
        return images ?? [];
    }

    internal static ModelTexture[] ReadLightmaps(byte[] file)
    {
        return [.. (TaggedBlock.OpenFile(file).Find(3)?.FindAll(1) ?? []).Select(ReadImage)];

        static ModelTexture ReadImage(TaggedBlock image)
        {
            var (width, height) = (ReadNumber(image, 1), ReadNumber(image, 2));
            var pixels = image.Find(3)?.Data.ToArray() ?? [];
            return width > 0 && height > 0 && pixels.Length == (long)width * height * 4
                ? new([new(width, height, pixels)], false, false)
                : throw new InvalidDataException("Obraz światła ma inną wielkość, niż podaje.");
        }

        static int ReadNumber(TaggedBlock block, byte tag) => block.Find(tag) is { } number ? BinaryPrimitives.ReadInt32LittleEndian(number.Data) : 0;
    }

    // Numer spoza listy oznacza zwykłe światło. H5-Render: docs/engine/12c-lightmaps.md §1, VA 008ED810
    private static ModelPart AddLightmap(ModelPart part, ModelTexture[] lightmaps) =>
        part.Mesh.Skin.Length == 0 && lightmaps.ElementAtOrDefault(part.Mesh.Lightmap) is { } lightmap ? part with { Lightmap = lightmap } : part;

    /// <summary>Macierz zapisana jako 16 liczb szesnastkowo, wierszami. Przesunięcie jest w czwartej kolumnie.</summary>
    // H5-Render: docs/engine/07-animation.md (SFBTransform), docs/pseudocode/camera.md §1 (układ macierzy). Zapis w XDB sprawdzony na plikach miejsc z gry.
    internal static Matrix4x4 ReadPlace(string text)
    {
        if (text.Length != 128 || !text.All(char.IsAsciiHexDigit))
            return Matrix4x4.Identity;
        var values = MemoryMarshal.Cast<byte, float>(Convert.FromHexString(text));
        var matrix = Matrix4x4.Transpose(new(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7],
            values[8], values[9], values[10], values[11], values[12], values[13], values[14], values[15]));
        return matrix.M44 == 1 ? matrix : Matrix4x4.Identity;
    }

    internal static ResourceField? Part(ResourceField field, string name) => field.Fields.FirstOrDefault(part => part.Name == name);

    internal static bool IsSet(ResourceField? field) => field is { Object: not null } or { Link: not null };

    internal static string FileOf(ResourceField? field) => field?.Link is { Path: var path } ? path[(path.LastIndexOf('/') + 1)..] : "bez nazwy";

    internal static T? TryRead<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
