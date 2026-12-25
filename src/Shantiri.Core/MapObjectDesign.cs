using System.Globalization;

namespace Shantiri.Core;

/// <summary>Typ wspólnego opisu obiektów mapy. Od niego zależy, co obiekt robi w grze.</summary>
/// <param name="Name">Typ z pliku, na przykład AdvMapSignShared.</param>
/// <param name="HasOwner">Obiekt można zająć. Ma wtedy osobny efekt.</param>
public sealed record MapObjectType(string Name, string Title, string About, bool HasOwner = false)
{
    /// <summary>
    /// Typy, których wygląd to jeden model wskazany w opisie. Bohater, miasto, potwór, artefakt i karawana biorą wygląd z innych plików,
    /// a stojak ma osobny komplet na każdy stan, więc szablonami nie są.
    /// </summary>
    // H5-Render: docs/pseudocode/adventure-scene.md §2, VA 00CE1940, 00452930, 004ED2B0, 004EF190, 008DF730, 008B2550 i 00CD5BE0
    public static IReadOnlyList<MapObjectType> All { get; } =
    [
        new("AdvMapSignShared", "Drogowskaz", "Bohater czyta na nim tekst. Sam tekst wpisuje się na mapie, osobno każdemu drogowskazowi."),
        new("AdvMapStaticShared", "Ozdoba", "Stoi na mapie i może zagradzać drogę. Nic więcej nie robi."),
        new("AdvMapBuildingShared", "Budynek", "Działa tak, jak każe pole Type, na przykład jak studnia albo świątynia."),
        new("AdvMapDwellingShared", "Siedlisko", "Można je zająć i werbować w nim stworzenia wybrane we właściwościach.", true),
        new("AdvMapMineShared", "Kopalnia", "Można ją zająć. Daje surowiec, który wskazuje pole Type.", true),
        new("AdvMapAbanMineShared", "Opuszczona kopalnia", "Pilnują jej strażnicy wybrani we właściwościach."),
        new("AdvMapTreasureShared", "Skarb", "Bohater zabiera go z mapy. Rodzaj i ilość wybiera się we właściwościach."),
        new("AdvMapShrineShared", "Kapliczka", "Uczy bohatera czaru z poziomu wpisanego we właściwościach."),
        new("AdvMapGarrisonShared", "Garnizon", "Można go zająć i zostawić w nim wojsko.", true),
        new("AdvMapDwarvenWarrenShared", "Krasnoludzka nora", "Można ją zająć.", true),
        new("AdvMapHillFortShared", "Fort na wzgórzu", "Ulepsza stworzenia."),
        new("AdvMapCartographerShared", "Kartograf", "Sprzedaje mapy, czyli odkrywa teren."),
        new("AdvMapPrisonShared", "Więzienie", "Trzyma bohatera, którego można uwolnić."),
        new("AdvMapSeerHutShared", "Chata jasnowidza", "Daje zadanie wpisane na mapie."),
        new("AdvMapSphinxShared", "Sfinks", "Zadaje zagadkę wpisaną na mapie."),
        new("AdvMapShipyardShared", "Stocznia", "Buduje statki."),
        new("AdvMapTentShared", "Namiot klucznika", "Daje klucz w kolorze wpisanym we właściwościach."),
    ];

    public static MapObjectType? Find(string? name) => All.FirstOrDefault(type => type.Name == name);

    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => $"{Title} ({Name})";
}

/// <summary>Miejsce na klocek, czyli pole opisu, które wskazuje inny plik.</summary>
/// <param name="Type">Typ obiektu, który tu pasuje.</param>
public sealed record MapObjectSlot(string Field, string Title, string Type, string About)
{
    public static MapObjectSlot Model { get; } = new("Model", "Model", "Model", "To, co widać na mapie.");

    // Obiekt mapy gra w kółko ruch idle00, a kopalnia, siedlisko, garnizon i nora bez właściciela idle01. H5-Render: docs/pseudocode/adventure-scene.md §2 i §4, VA 004B6400
    public static MapObjectSlot Animations { get; } = new("AnimSet", "Animacje", "AnimSet",
        "Zestaw ruchów. Obiekt powtarza na mapie ruch idle00. Zestaw musi pasować do kości modelu.");

    public static MapObjectSlot Effect { get; } = new("Effect", "Efekt", "Effect", "Cząsteczki i światła, które widać przy obiekcie przez cały czas.");

    public static MapObjectSlot OwnedEffect { get; } = new("EffectWhenOwned", "Efekt po zajęciu", "Effect", "Zastępuje zwykły efekt, gdy obiekt należy do gracza.");

    // H5-Render: docs/pseudocode/adventure-object-base.md, VA 004B5740
    public static MapObjectSlot VisitSound { get; } = new("SoundEffect", "Dźwięk wizyty", "Sound", "Gra, gdy bohater odwiedza obiekt.");

    // H5-Render: docs/pseudocode/sound.md, VA 00818450
    public static MapObjectSlot PlaceSound { get; } = new("AdventureSoundEffect", "Dźwięk otoczenia", "Sound",
        "Słychać go stale w pobliżu obiektu. Gra go pomija, gdy animacja obiektu ma własny dźwięk.");

    public static MapObjectSlot Icon { get; } = new("Icon128", "Ikona", "Texture", "Obrazek obiektu w oknach gry.");

    public static IReadOnlyList<MapObjectSlot> For(MapObjectType type) =>
        [Model, Animations, Effect, .. type.HasOwner ? (MapObjectSlot[])[OwnedEffect] : [], VisitSound, PlaceSound, Icon];

    /// <summary>Pierwsze miejsce, do którego pasuje plik, albo null.</summary>
    public static MapObjectSlot? Find(MapObjectType type, ResourceFile? file) => file is null ? null : For(type).FirstOrDefault(slot => slot.Type == file.ObjectType);
}

/// <summary>Pole mapy względem obiektu, który stoi na polu (0, 0) i nie jest obrócony.</summary>
public readonly record struct MapTile(int X, int Y)
{
    public static IReadOnlyList<MapTile> Read(ResourceField? list) => [.. (list?.Fields ?? []).Select(item => new MapTile(Number(item, "x"), Number(item, "y")))];

    public ResourceField ToField() => new("Item", "", [new("x", Text(X), []), new("y", Text(Y), [])]);

    private static int Number(ResourceField item, string name) =>
        float.TryParse(item.Fields.FirstOrDefault(part => part.Name == name)?.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? (int)number : 0;

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Do czego służy pole mapy pod obiektem.</summary>
public enum MapTileUse
{
    Free,

    /// <summary>Nikt tędy nie przejdzie.</summary>
    Blocked,

    /// <summary>Z tego pola bohater odwiedza obiekt.</summary>
    Entry,
}

/// <param name="IsFit">Naprawia to <see cref="MapObjectDesign.Fit"/>.</param>
public sealed record MapObjectProblem(string Text, bool IsBlocking, bool IsFit = false);

/// <summary>Jak używa modelu obiekt z gry.</summary>
/// <param name="Source">Plik tego obiektu.</param>
/// <param name="Animations">Zestaw animacji albo null, gdy obiekt się nie rusza.</param>
/// <param name="Holes">Pola, na których grunt rysuje sam model.</param>
public sealed record ModelUse(ResourceFile Source, ResourceFile? Animations, IReadOnlyList<MapTile> Holes)
{
    public IReadOnlyList<MapTile> Blocked { get; init; } = [];
    public IReadOnlyList<MapTile> Entries { get; init; } = [];
}

/// <summary>Obiekt z klocków, odczytany do podglądu.</summary>
/// <param name="Mismatch">Dlaczego animacja nie porusza modelem. Puste, gdy porusza albo gdy jej nie ma.</param>
/// <param name="Use">Obiekt z gry z tym samym modelem albo null.</param>
/// <param name="Problem">Dlaczego modelu nie da się pokazać. Puste, gdy się da.</param>
public sealed record MapObjectLook(ModelContent? Model, IReadOnlyList<ModelAnimation> Animations, string Mismatch, ModelUse? Use, string Problem)
{
    /// <summary>Wszystkie ruchy obiektu, także te z głębi efektu i modelu.</summary>
    public IReadOnlyList<MapObjectMotion> Motions { get; init; } = [];

    /// <summary>Ruch, z którego da się zrobić brakujący zestaw animacji, albo null.</summary>
    public SpareMotion? Spare { get; init; }
}

/// <summary>
/// Własny obiekt mapy: szablon z gry z podmienionymi klockami. Jest niezmienny, a każda zmiana daje nowy opis, więc cofanie to powrót
/// do poprzedniego. Pola, których nie zmieniono, są tymi samymi obiektami co w szablonie i zapis ich nie rusza.
/// </summary>
/// <param name="File">Plik szablonu albo własnego obiektu.</param>
/// <param name="Template">Obiekt odczytany z tego pliku.</param>
/// <param name="Current">Ten sam obiekt po zmianach.</param>
public sealed record MapObjectDesign(ResourceFile File, ResourceObject Template, ResourceObject Current)
{
    /// <summary>Folder obiektów z projektanta. Każdy ma w nim własny podfolder.</summary>
    public const string Folder = "MapObjects/Shantiri";

    public const string BlockedField = "blockedTiles", EntryField = "activeTiles", HoleField = "holeTiles";
    public const string TextsField = "messagesFileRef";

    /// <summary>Nazwa i opis z pliku. Zapis tworzy nowe teksty tylko wtedy, gdy się zmieniły.</summary>
    public (string Name, string Description) OldTexts { get; init; } = ("", "");
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>Nazwa projektu. Od niej powstaje nazwa nowego pliku. Bez projektu powstaje od <see cref="Name"/>.</summary>
    public string FileName { get; init; } = "";

    /// <summary>
    /// Pliki projektu, które są inne niż w grze albo których gra nie ma, według ścieżek. Zastępują pliki gry tylko w tym projekcie, a zapis do moda
    /// tworzy z nich osobne pliki tego obiektu albo, przy <see cref="KeepsPaths"/>, zmienia je dla wszystkich.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]> Files { get; init; } = NoFiles;

    /// <summary>
    /// Zmienione pliki gry trafiają do moda pod tymi samymi ścieżkami, więc zmiana dotyczy każdego obiektu, który ich używa. Bez tego obiekt
    /// dostaje własne kopie. Pliki gry na dysku zostają bez zmian w obu przypadkach.
    /// </summary>
    public bool KeepsPaths { get; init; }

    private static readonly IReadOnlyDictionary<string, byte[]> NoFiles = new Dictionary<string, byte[]>();

    /// <summary>Szablonem jest czysty plik, którego gra nie ma.</summary>
    public bool IsBlank { get; init; }

    /// <summary>Obiekt z projektanta, który zapis zmieni. Bez tego zapis tworzy nowy.</summary>
    public bool IsOwn => IsOwnFile(File);

    public MapObjectType Type => MapObjectType.Find(Template.Type)!;

    public IReadOnlyList<MapTile> Blocked => MapTile.Read(Current.Find(BlockedField));
    public IReadOnlyList<MapTile> Entries => MapTile.Read(Current.Find(EntryField));

    /// <summary>Pola, na których grunt rysuje sam model.</summary>
    public IReadOnlyList<MapTile> Holes => MapTile.Read(Current.Find(HoleField));

    public bool IsChanged => ChangedFields.Any() || (Name, Description) != OldTexts || Files.Count > 0;

    /// <summary>Pola inne niż w szablonie.</summary>
    public IEnumerable<ResourceField> ChangedFields => Current.Fields.Where(item => !Template.Fields.Any(old => ReferenceEquals(old, item)));

    public static bool IsOwnFile(ResourceFile file) =>
        MapObjectType.Find(file.ObjectType) is not null && file.Path.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Otwiera szablon albo własny obiekt. Czyta pliki, więc wołaj poza wątkiem okna.</summary>
    /// <exception cref="InvalidDataException">Plik nie jest szablonem.</exception>
    public static MapObjectDesign Open(IResourceLibrary library, ResourceFile file)
    {
        var source = library.ReadObject(file);
        if (MapObjectType.Find(source.Type) is null)
            throw new InvalidDataException($"Obiekt typu {source.Type} nie może być szablonem.");
        var texts = (ReadText(library, source, 0), ReadText(library, source, 1));
        // Nowy obiekt zaczyna bez nazwy, bo od niej zależy nazwa pliku.
        return new(file, source, source) { OldTexts = texts, Name = IsOwnFile(file) ? texts.Item1 : "", Description = texts.Item2 };
    }

    /// <summary>Tekst obiektu: pierwszy to nazwa, a drugi opis. Pusty, gdy go nie ma.</summary>
    // H5-Render: docs/pseudocode/adventure-buildings.md, VA 00CE14D0
    public static string ReadText(IResourceLibrary library, ResourceObject source, int index)
    {
        if (source.Find(TextsField)?.Fields.ElementAtOrDefault(index)?.Link?.File is not { Extension: ".txt" } file)
            return "";
        try
        {
            return library.ReadContent(file) is TextContent content ? content.Text.Trim() : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return "";
        }
    }

    /// <summary>Wstawia klocek albo go wyjmuje.</summary>
    public MapObjectDesign SetBlock(MapObjectSlot slot, ResourceFile? file)
    {
        var old = Template.Find(slot.Field);
        var isOld = file is null ? !IsSet(old) : old?.Link is { ObjectId: null } link && link.File == file;
        return isOld ? Reset(slot.Field) : SetField(CreateLink(slot.Field, file, slot.Type));
    }

    /// <summary>
    /// Podmienia plik w dowolnym miejscu gałęzi. Odnośnik poza plikiem Shared trafia do lokalnej kopii pliku, w którym jest zapisany.
    /// Potem trzeba jeszcze raz wywołać <see cref="Attach"/>.
    /// </summary>
    /// <param name="library">Spis z plikami projektu.</param>
    /// <param name="game">Spis bez plików projektu.</param>
    public MapObjectDesign SetLink(IResourceLibrary library, IResourceLibrary game, BranchNode node, ResourceFile? file)
    {
        if (node.Parent is null)
            return SetBlock(node.Slot, file);
        // Gałąź mogła powstać przed poprzednią zmianą tego samego pliku.
        if (!node.CanChange || node.Owner is null || library.GetFile(node.Owner.Path) is not { } owner)
            throw new InvalidDataException("Tego miejsca nie da się podmienić.");
        return SetFiles(game, new Dictionary<string, byte[]?> { [owner.Path] = library.ReplaceLink(owner, node.Link.Place, file, node.Link.Type!) });
    }

    /// <summary>Podpina plik z dysku. Dalej tak jak <see cref="SetLink"/>.</summary>
    public MapObjectDesign Insert(IResourceLibrary library, IResourceLibrary game, BranchNode node, ImportedFile import)
    {
        var added = SetFiles(game, import.Files.ToDictionary(file => file.Key, file => (byte[]?)file.Value));
        var fresh = library.WithFiles(import.Files);
        return added.SetLink(fresh, game, node, fresh.GetFile(import.Path));
    }

    /// <summary>Zmienione pliki, które zna gra, a nie należą do tego obiektu. Mogą ich używać też inne obiekty.</summary>
    public IReadOnlyList<string> FindSharedFiles(IResourceLibrary game) =>
        [.. Files.Keys.Where(path => game.GetFile(path) is not null && !(IsOwn && path.StartsWith(File.Folder + "/", StringComparison.OrdinalIgnoreCase))).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Plik znowu ma być taki jak w grze, także wtedy, gdy zmienił go już mod z SHANTIRI.</summary>
    public MapObjectDesign RestoreFile(IResourceLibrary game, string path) =>
        SetFiles(game, [new(path, game.GetFile(path) is { } file && game.FindOriginal(file) is { } original ? game.ReadBytes(file with { Chosen = original }) : null)]);

    /// <summary>Zmienia pliki projektu. Taki sam jak w grze przestaje być zmianą.</summary>
    /// <param name="files">Nowa zawartość albo null, gdy projekt ma już nie mieć tego pliku.</param>
    public MapObjectDesign SetFiles(IResourceLibrary game, IEnumerable<KeyValuePair<string, byte[]?>> files)
    {
        var result = new Dictionary<string, byte[]>(Files, StringComparer.OrdinalIgnoreCase);
        var isChanged = false;
        foreach (var (path, content) in files)
        {
            var isOld = content is null || game.GetFile(path) is { } file && game.ReadBytes(file).AsSpan().SequenceEqual(content);
            if (isOld ? !result.Remove(path) : result.TryGetValue(path, out var known) && known.AsSpan().SequenceEqual(content))
                continue;
            isChanged = true;
            if (!isOld)
                result[path] = content!;
        }
        return isChanged ? this with { Files = result } : this;
    }

    /// <summary>Nakłada pliki projektu na spis gry i przenosi na niego wszystkie odnośniki.</summary>
    /// <param name="known">Spis z tymi samymi plikami projektu, jeśli już powstał.</param>
    /// <returns>Spis, z którego trzeba czytać ten obiekt.</returns>
    public (MapObjectDesign Design, IResourceLibrary Library) Attach(IResourceLibrary game, IResourceLibrary? known = null)
    {
        var library = known ?? (Files.Count == 0 ? game : game.WithFiles(Files));
        // Zmienione pole poznaje się po tym, że jest innym obiektem niż w szablonie, więc wspólne pola muszą takie zostać.
        var moved = new Dictionary<ResourceField, ResourceField>(ReferenceEqualityComparer.Instance);
        var (template, current) = (MoveObject(Template), MoveObject(Current));
        return (ReferenceEquals(template, Template) && ReferenceEquals(current, Current) ? this : this with { Template = template, Current = current }, library);

        ResourceObject MoveObject(ResourceObject source)
        {
            var fields = MoveFields(source.Fields);
            return ReferenceEquals(fields, source.Fields) ? source : source with { Fields = fields };
        }

        IReadOnlyList<ResourceField> MoveFields(IReadOnlyList<ResourceField> fields)
        {
            var result = fields.Select(Move).ToArray();
            return result.Zip(fields).All(pair => ReferenceEquals(pair.First, pair.Second)) ? fields : result;
        }

        ResourceField Move(ResourceField field)
        {
            if (moved.TryGetValue(field, out var known))
                return known;
            var link = field.Link;
            if (link is not null && library.GetFile(link.Path) is var file && !ReferenceEquals(file, link.File))
                link = link with { File = file, IsMissing = file is null };
            var fields = MoveFields(field.Fields);
            var inline = field.Object is null ? null : MoveObject(field.Object);
            return moved[field] = ReferenceEquals(link, field.Link) && ReferenceEquals(fields, field.Fields) && ReferenceEquals(inline, field.Object)
                ? field : field with { Link = link, Fields = fields, Object = inline };
        }
    }

    /// <summary>Zmienia pole o prostej wartości. Wartość z szablonu przywraca jego pole.</summary>
    public MapObjectDesign SetProperty(ResourceField field) =>
        MapObjectProperty.AreSame(field, Template.Find(field.Name)) ? Reset(field.Name) : MapObjectProperty.AreSame(field, Current.Find(field.Name)) ? this : SetField(field);

    // Wejście wygrywa z polem zajętym na tym samym miejscu, więc pole ma jedno przeznaczenie. H5-Render: docs/pseudocode/world-code.md, VA 009952D0
    public MapObjectDesign SetTile(MapTile tile, MapTileUse use) =>
        SetTiles(BlockedField, Change(Blocked, tile, use == MapTileUse.Blocked)).SetTiles(EntryField, Change(Entries, tile, use == MapTileUse.Entry));

    public MapTileUse GetTile(MapTile tile) => Entries.Contains(tile) ? MapTileUse.Entry : Blocked.Contains(tile) ? MapTileUse.Blocked : MapTileUse.Free;

    /// <summary>
    /// Bierze animacje i dziury w gruncie od obiektu z gry, który ma ten sam model. Gdy takiego nie ma, zostaje model bez ruchu na zwykłym gruncie.
    /// </summary>
    public MapObjectDesign Fit(ModelUse? use) => HasGameModel ? Reset(MapObjectSlot.Animations.Field).Reset(HoleField)
        : SetBlock(MapObjectSlot.Animations, use?.Animations).SetTiles(HoleField, use?.Holes ?? []);

    /// <summary>
    /// Robi z jednego ruchu zestaw animacji obiektu. Obiekt bez właściciela powtarza idle01, więc zestaw obiektu, który można zająć, ma obie nazwy.
    /// </summary>
    /// <param name="library">Spis z plikami projektu.</param>
    /// <param name="game">Spis bez plików projektu.</param>
    public MapObjectDesign UseMotion(IResourceLibrary library, IResourceLibrary game, ResourceFile clip)
    {
        var import = library.CreateAnimationSet(clip, Type.HasOwner ? ["idle00", "idle01"] : ["idle00"]);
        return SetFiles(game, import.Files.ToDictionary(file => file.Key, file => (byte[]?)file.Value))
            .SetBlock(MapObjectSlot.Animations, library.WithFiles(import.Files).GetFile(import.Path));
    }

    /// <summary>Bierze pola zajęte od obiektu z gry, a wejścia tylko wtedy, gdy tamten je ma.</summary>
    public MapObjectDesign TakeTiles(ModelUse use) =>
        SetTiles(BlockedField, use.Blocked).SetTiles(EntryField, use.Entries.Count > 0 ? use.Entries : [.. Entries.Except(use.Blocked)]);

    /// <summary>Przenosi zmiany na obiekt odczytany z nowego spisu plików.</summary>
    /// <param name="fresh">Wynik <see cref="Open"/> dla tego samego pliku.</param>
    public MapObjectDesign MoveTo(MapObjectDesign fresh, IResourceLibrary library) => fresh.Restore(ToSaved(), library) with { FileName = FileName, Files = Files };

    /// <summary>Same zmiany, do zapisania w projekcie.</summary>
    public SavedDesign ToSaved() => new(Name, Description, [.. ChangedFields.Select(SavedField.From)]);

    /// <summary>Nakłada zapisane zmiany na szablon.</summary>
    public MapObjectDesign Restore(SavedDesign saved, IResourceLibrary library) =>
        saved.Fields.Aggregate(this with { Name = saved.Name, Description = saved.Description }, (design, field) => design.SetProperty(field.Read(library)));

    private MapObjectDesign SetTiles(string field, IReadOnlyList<MapTile> tiles) => tiles.SequenceEqual(MapTile.Read(Template.Find(field)))
        ? Reset(field) : SetField(new(field, "", [.. tiles.Select(tile => tile.ToField())]));

    /// <param name="look">Wynik <see cref="ReadLook"/> albo null, gdy jeszcze go nie ma.</param>
    public IReadOnlyList<MapObjectProblem> FindProblems(MapObjectLook? look)
    {
        var problems = new List<MapObjectProblem>();
        if (Name.Trim().Length == 0)
            problems.Add(new("Wpisz nazwę obiektu.", true));
        foreach (var property in MapObjectProperty.For(Type))
            if (property.IsRequired && Current.Find(property.Name) is null or { Text: "" })
                problems.Add(new($"Wybierz we właściwościach: {property.Title.ToLowerInvariant()}.", true));
        // H5-Render: docs/pseudocode/adventure-object-base.md, VA 00CA6460 i 00AFA3A0 (obiekt bez wejścia)
        if (Entries.Count == 0 && (IsBlank ? Type.Name != "AdvMapStaticShared" : MapTile.Read(Template.Find(EntryField)).Count > 0))
            problems.Add(new("Obiekt nie ma wejścia, więc bohater go nie odwiedzi. Zaznacz co najmniej jedno pole wejścia.", true));
        else if (Entries.Count > 0 && !Entries.Any(CanReach))
            problems.Add(new("Wszystkie pola wokół wejścia są zajęte, więc bohater do niego nie dojdzie.", false));

        var hasModel = IsSet(Current.Find(MapObjectSlot.Model.Field));
        if (!hasModel && !IsSet(Current.Find(MapObjectSlot.Effect.Field)))
            problems.Add(new("Obiekt nie ma modelu ani efektu, więc na mapie go nie widać.", false));
        foreach (var slot in MapObjectSlot.For(Type))
            if (Current.Find(slot.Field)?.Link is { IsMissing: true } link)
                problems.Add(new($"{slot.Title}: gra nie ma pliku {link.Path}.", false));
        if (look is null || !hasModel)
            return problems;
        // Model i animacje prosto z szablonu są takie, jak w grze, więc nie ma czego poprawiać.
        var isOriginal = HasGameModel && IsSame(MapObjectSlot.Animations);
        var hasSet = IsSet(Current.Find(MapObjectSlot.Animations.Field));
        if (look.Mismatch.Length > 0 && !isOriginal)
            problems.Add(new($"Animacje nie pasują do modelu. {look.Mismatch}", false, IsFit: true));
        else if (!isOriginal && !hasSet && look.Use is { Animations: { } known } use)
            problems.Add(new($"Obiekt stoi bez ruchu, choć w grze ten model ma animacje: {known.ShortName} w obiekcie {use.Source.ShortName}.", false, IsFit: true));
        else if (!hasSet && look.Spare is { IsInModel: true } inner)
            problems.Add(new($"Ruch {inner.Clip.ShortName} jest zapisany tylko w modelu. Podgląd go pokazuje, ale według badań gra bierze ruch obiektu z klocka Animacje. Przycisk zrobi z niego ten klocek.", false, IsFit: true));
        else if (!isOriginal && !hasSet && look.Spare is { } spare)
            problems.Add(new($"Model stoi bez ruchu, choć w grze rusza się {spare.Place}. Przycisk zrobi z ruchu {spare.Clip.ShortName} klocek Animacje.", false, IsFit: true));
        // H5-Render: docs/pseudocode/adventure-scene.md §2, VA 004B6400
        else if (!isOriginal && hasSet && look.Animations.Count > 0 && FindIdle(look.Animations) is null)
            problems.Add(new($"Ten zestaw nie ma ruchu idle00, więc model będzie stał na mapie bez ruchu.{(look.Motions.Any(motion => motion.Plays) ? " Rusza się tylko efekt." : "")}", false));
        // Kopii modelu z folderu obiektu nie używa żaden obiekt z gry, więc nie ma z czym porównać. Dziurę dostała razem z oryginałem.
        if (look.Use is null && IsOwn && Current.Find(MapObjectSlot.Model.Field)?.Link is { } own && own.Path.StartsWith(File.Folder + "/", StringComparison.OrdinalIgnoreCase))
            return problems;
        // Dziura należy do modelu, bo to on rysuje w niej grunt. Z innym modelem zostaje pod obiektem pusta.
        var holes = HasGameModel ? MapTile.Read(Template.Find(HoleField)) : look.Use?.Holes ?? [];
        if (!holes.ToHashSet().SetEquals(Holes))
            problems.Add(new(holes.Count == 0 ? "Szablon wycina w gruncie dziurę pod swój model. Pod tym modelem będzie ją widać."
                : "Ten model sam rysuje pod sobą grunt, a obiekt ma na niego dziurę w innym miejscu albo wcale.", false, IsFit: true));
        return problems;

        bool CanReach(MapTile entry)
        {
            for (var x = -1; x <= 1; x++)
                for (var y = -1; y <= 1; y++)
                    if (GetTile(new(entry.X + x, entry.Y + y)) == MapTileUse.Free)
                        return true;
            return false;
        }
    }

    /// <summary>Czyta wygląd złożonego obiektu. Działa długo, więc wołaj poza wątkiem okna.</summary>
    /// <param name="isOwned">Obiekt należy do gracza, więc ma drugi efekt.</param>
    public MapObjectLook ReadLook(IResourceLibrary library, bool isOwned = false)
    {
        var shown = isOwned ? SetField(new(MapObjectSlot.Effect.Field, "", [])
        {
            Link = Current.Find(MapObjectSlot.OwnedEffect.Field)?.Link, Object = Current.Find(MapObjectSlot.OwnedEffect.Field)?.Object,
        }).Current : Current;
        var use = Current.Find(MapObjectSlot.Model.Field)?.Link is { ObjectId: null, File: { } file } ? FindUse(library, file) : null;
        var motions = MapObjectMotion.Read(library, this);
        var spare = FindSpare(library, motions, use);
        try
        {
            if (library.ReadModel(File, shown) is not { } model)
                return new(null, [], "", use, "Wstaw model albo efekt, żeby zobaczyć obiekt.") { Motions = motions };
            var animations = library.FindAnimations(File, shown);
            return new(model, animations, FindMismatch(library, model, animations), use, "") { Motions = motions, Spare = spare };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(null, [], "", use, $"Nie da się pokazać tego obiektu. {e.Message}") { Motions = motions, Spare = spare };
        }
    }

    /// <summary>Ruch, który obiekt powtarza na mapie, albo null, gdy zestaw go nie ma.</summary>
    // H5-Render: docs/pseudocode/adventure-scene.md §2, VA 004B6400, a obiekty z właścicielem: docs/pseudocode/adventure-owned.md, VA 00451F30
    /// <param name="isFree">Obiekt, który można zająć, nie ma jeszcze właściciela.</param>
    public static ModelAnimation? FindIdle(IReadOnlyList<ModelAnimation> animations, bool isFree = false)
    {
        return (isFree ? Find("idle01") : null) ?? Find("idle00");

        ModelAnimation? Find(string name) => animations.FirstOrDefault(animation => animation.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private string FindMismatch(IResourceLibrary library, ModelContent model, IReadOnlyList<ModelAnimation> animations)
    {
        if (!IsSet(Current.Find(MapObjectSlot.Animations.Field)) || (FindIdle(animations) ?? animations.FirstOrDefault()) is not { } animation)
            return "";
        try
        {
            return string.Join(' ', library.ReadAnimation(animation).FindMismatch(model, animation));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return ""; // To nie sprawa dopasowania. Przyczynę podaje odtwarzacz.
        }
    }

    /// <summary>
    /// Szuka ruchu dla obiektu bez zestawu animacji: najpierw w samym modelu i jego szkielecie, a potem w efektach, które poruszają tym modelem.
    /// Zestaw innego obiektu z gry jest pewniejszy, więc przy nim nie szuka.
    /// </summary>
    private SpareMotion? FindSpare(IResourceLibrary library, IReadOnlyList<MapObjectMotion> motions, ModelUse? use)
    {
        if (IsSet(Current.Find(MapObjectSlot.Animations.Field)) || use?.Animations is not null || Current.Find(MapObjectSlot.Model.Field)?.Link is not { ObjectId: null, File: { } model })
            return null;
        // Szkielet postaci wymienia też ataki, więc ruch spoczynku ma pierwszeństwo.
        if (motions.Where(motion => motion.Node.Slot == MapObjectSlot.Model).Select(motion => motion.Node.Link.File).OfType<ResourceFile>()
            .OrderByDescending(file => file.ShortName.Contains("idle00", StringComparison.OrdinalIgnoreCase)).FirstOrDefault() is { } inner)
            return new(inner, "w samym modelu", IsInModel: true);
        if (motions.Any(motion => motion.Plays))
            return null; // Obiekt porusza się swoim efektem, więc model stoi celowo.
        foreach (var file in library.GetUsers(model).Where(file => file.ObjectType is "Effect" or "ModelInstance"))
            try
            {
                var source = library.ReadObject(file);
                var instances = file.ObjectType == "ModelInstance" ? [source] : (source.Find("Models")?.Fields ?? []).Select(item => item.Object).OfType<ResourceObject>();
                if (instances.FirstOrDefault(item => item.Find("Model")?.Link is { ObjectId: null } link && link.File == model)?.Find("SkelAnim")?.Link is { ObjectId: null, File: { } clip })
                    return new(clip, $"w efekcie {file.ShortName}", IsInModel: false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Zepsuty plik niczego nie podpowie.
            }
        return null;
    }

    /// <summary>Szuka obiektu z gry, który stoi na mapie z tym modelem: najpierw obiektu mapy, a potem postaci.</summary>
    private static ModelUse? FindUse(IResourceLibrary library, ResourceFile model)
    {
        var uses = new List<ModelUse>();
        foreach (var file in library.GetUsers(model).Where(file => !IsOwnFile(file) && (MapObjectType.Find(file.ObjectType) is not null || file.ObjectType == "Character")))
            try
            {
                var source = library.ReadObject(file);
                if (source.Find(MapObjectSlot.Model.Field)?.Link is not { ObjectId: null } link || link.File != model)
                    continue;
                var set = source.Find(source.Type == "Character" ? "AdvMapAnimSet" : MapObjectSlot.Animations.Field);
                // Zestawu zapisanego w środku innego pliku nie da się wskazać.
                if (set?.Object is null && set?.Link?.ObjectId is null)
                    uses.Add(new(file, set?.Link?.File, MapTile.Read(source.Find(HoleField)))
                    {
                        Blocked = MapTile.Read(source.Find(BlockedField)),
                        Entries = MapTile.Read(source.Find(EntryField)),
                    });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Zepsuty plik niczego nie podpowie.
            }
        // Gdy obiekty różnią się między sobą, wygrywa najczęstszy zestaw.
        return uses.GroupBy(use => (IsCharacter: use.Source.ObjectType == "Character", use.Animations?.Path, Holes: string.Join(' ', use.Holes)))
            .OrderBy(same => same.Key.IsCharacter).ThenByDescending(same => same.Key.Path is not null).ThenByDescending(same => same.Count()).FirstOrDefault()?.First();
    }

    private static IReadOnlyList<MapTile> Change(IReadOnlyList<MapTile> tiles, MapTile tile, bool isIn) =>
        tiles.Contains(tile) == isIn ? tiles : isIn ? [.. tiles, tile] : [.. tiles.Where(item => item != tile)];

    /// <summary>Czy pole prowadzi do obiektu.</summary>
    private static bool IsSet(ResourceField? field) => field is { Object: not null } or { Link: not null };

    /// <summary>Obiekt ma model szablonu z gry.</summary>
    private bool HasGameModel => !IsOwn && IsSame(MapObjectSlot.Model);

    private bool IsSame(MapObjectSlot slot) => ReferenceEquals(Current.Find(slot.Field), Template.Find(slot.Field));

    private static ResourceField CreateLink(string name, ResourceFile? file, string type) =>
        file is null ? new(name, "", []) : new(name, file.Path, []) { Link = new(file.Path, file, null, false) { Fragment = $"#xpointer(/{type})" } };

    /// <summary>Przywraca pole z szablonu.</summary>
    private MapObjectDesign Reset(string name) => Template.Find(name) is { } old ? SetField(old)
        : this with { Current = Current with { Fields = [.. Current.Fields.Where(field => field.Name != name)] } };

    private MapObjectDesign SetField(ResourceField field) => this with
    {
        Current = Current with
        {
            Fields = Current.Find(field.Name) is { } old ? [.. Current.Fields.Select(item => ReferenceEquals(item, old) ? field : item)] : [.. Current.Fields, field],
        },
    };
}

/// <summary>Pliki własnego obiektu.</summary>
/// <param name="Path">Opis obiektu. Tę ścieżkę zapisuje mapa, więc po pierwszym zapisie się nie zmienia.</param>
/// <param name="NeededMods">Inne mody, z których są klocki.</param>
public sealed record MapObjectFiles(string Path, IReadOnlyDictionary<string, byte[]> Files, IReadOnlyList<string> NeededMods)
{
    /// <summary>Pliki z dalszej części gałęzi, które obiekt dostał na własność: z dawnej ścieżki na tę w modzie.</summary>
    public IReadOnlyDictionary<string, string> Moves { get; init; } = new Dictionary<string, string>();
}
