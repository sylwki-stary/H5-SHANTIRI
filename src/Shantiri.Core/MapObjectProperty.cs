using System.Globalization;

namespace Shantiri.Core;

public enum MapObjectPropertyKind
{
    Flag,
    Number,

    /// <summary>Jedna nazwa z listy gry, na przykład stworzenie.</summary>
    Choice,

    /// <summary>Kilka takich nazw.</summary>
    Choices,

    /// <summary>Pole mapy względem obiektu.</summary>
    Tile,

    /// <summary>Złożona wartość, którą bierze się w całości od obiektu z gry.</summary>
    Example,
}

/// <summary>Pole pliku Shared, które ma prostą wartość, a nie wskazuje klocka.</summary>
/// <param name="Name">Nazwa pola w pliku.</param>
/// <param name="Initial">Wartość w czystym pliku. Taką nadaje polu gra, zanim odczyta plik.</param>
/// <param name="IsRequired">Bez tej wartości obiekt nie ma w grze sensu.</param>
public sealed record MapObjectProperty(string Name, string Title, MapObjectPropertyKind Kind, string About, string Initial = "", bool IsRequired = false)
{
    // Pola i ich wartości początkowe: H5-Render: research/evidence/RN140A-fields.csv (rejestr pól gry, VA 00902F80 i 00902CE0)
    private static readonly MapObjectProperty[] Common =
    [
        new("TerrainAligned", "Dopasowuje się do nierówności", MapObjectPropertyKind.Flag, "Model układa się na pochyłym gruncie.", "false"),
        new("WaterBased", "Stoi na wodzie", MapObjectPropertyKind.Flag, "Zaznacz, gdy obiekt pływa.", "false"),
        // H5-Render: docs/pseudocode/adventure-paths.md, VA 009D1C40
        new("FlyPassable", "Można nad nim przelecieć", MapObjectPropertyKind.Flag, "Bez tego także latający bohater musi go ominąć.", "true"),
        // H5-Render: docs/pseudocode/adventure-scene.md, VA 009990D0
        new("ApplyHeroTrace", "Widać na nim ślady bohatera", MapObjectPropertyKind.Flag, "Ślad kopyt układa się też na tym obiekcie.", "false"),
    ];

    // H5-Render: docs/pseudocode/adventure-owned.md, VA 00452320
    private static readonly MapObjectProperty Flag = new(MarkerField, "Miejsce flagi", MapObjectPropertyKind.Tile, "Pole, na którym staje flaga właściciela.");

    public const string MarkerField = "PossessionMarkerTile";

    /// <summary>Pola tego typu, od tych, które decydują o działaniu.</summary>
    public static IReadOnlyList<MapObjectProperty> For(MapObjectType type) => [.. Own(type.Name), .. type.HasOwner ? (MapObjectProperty[])[Flag] : [], .. Common];

    private static MapObjectProperty[] Own(string type) => type switch
    {
        "AdvMapBuildingShared" => [Type("Działanie", "Decyduje, co budynek robi w grze.")],
        "AdvMapMineShared" => [Type("Rodzaj kopalni", "Decyduje, jaki surowiec daje.")],
        "AdvMapTreasureShared" =>
        [
            Type("Rodzaj skarbu", "Decyduje, co dostaje bohater."),
            Number("MinResource", "Najmniejsza ilość"),
            Number("MaxResource", "Największa ilość"),
        ],
        "AdvMapDwellingShared" =>
        [
            Type("Rodzaj siedliska", "Rodzaj z listy gry."),
            new("creatures", "Stworzenia do werbunku", MapObjectPropertyKind.Choices, "Co tydzień gra losuje jedno z nich."),
            new("guards", "Strażnicy", MapObjectPropertyKind.Choices, "Pusta lista oznacza siedlisko bez straży."),
            new("RandomType", "Miasto przy losowaniu", MapObjectPropertyKind.Choice, "Znaczenie tego pola nie jest zbadane."),
        ],
        // H5-Render: docs/pseudocode/adventure-owned.md, VA 008B5840
        "AdvMapAbanMineShared" => [new("GuardsVariants", "Strażnicy", MapObjectPropertyKind.Example, "Zestawy straży z szansami. Bierze się je w całości z kopalni z gry.")],
        // H5-Render: docs/pseudocode/adventure-buildings.md, VA 00A80990
        "AdvMapShrineShared" =>
        [
            Number("Level", "Poziom czaru"),
            new("RunicMagic", "Uczy runy zamiast czaru", MapObjectPropertyKind.Flag, "", "false"),
            Number("MaxRunicMagicLevel", "Najwyższy poziom runy"),
        ],
        "AdvMapGarrisonShared" or "AdvMapHillFortShared" or "AdvMapCartographerShared" => [Type("Rodzaj", "Rodzaj z listy gry.")],
        "AdvMapTentShared" => [Type("Rodzaj", "Rodzaj z listy gry."), Number("Color", "Numer koloru klucza")],
        // H5-Render: docs/pseudocode/town-objects.md, VA 00C23A20
        "AdvMapShipyardShared" => [new(MarkerField, "Miejsce statku", MapObjectPropertyKind.Tile, "Pole wody, na którym staje zbudowany statek.")],
        _ => [],
    };

    private static MapObjectProperty Type(string title, string about) => new("Type", title, MapObjectPropertyKind.Choice, about, IsRequired: true);

    private static MapObjectProperty Number(string name, string title) => new(name, title, MapObjectPropertyKind.Number, "", "0");

    public ResourceField CreateField(IEnumerable<string> values) => new(Name, "", [.. values.Select(value => new ResourceField("Item", value, []))]);

    public ResourceField CreateField(string value) => new(Name, value, []);

    public ResourceField CreateField(MapTile tile) => tile.ToField() with { Name = Name };

    public static IReadOnlyList<string> ReadValues(ResourceField? list) => [.. (list?.Fields ?? []).Select(item => item.Text)];

    /// <summary>Czy to ta sama wartość, bez względu na to, z którego pliku jest.</summary>
    public static bool AreSame(ResourceField? a, ResourceField? b) => ReferenceEquals(a, b) || a is not null && b is not null
        && (a.Name, a.Text, a.Link?.Path, a.Link?.Fragment, a.Fields.Count) == (b.Name, b.Text, b.Link?.Path, b.Link?.Fragment, b.Fields.Count)
        && ReferenceEquals(a.Object, b.Object) && a.Fields.Zip(b.Fields).All(pair => AreSame(pair.First, pair.Second));

    /// <summary>Wartości tego pola, które mają obiekty z gry, razem z pierwszym takim obiektem. Czyta wszystkie pliki tego typu, więc wołaj poza wątkiem okna.</summary>
    public IReadOnlyList<PropertyExample> FindExamples(IReadOnlyList<MapObjectExample> objects)
    {
        var found = new List<PropertyExample>();
        foreach (var (name, source) in objects)
        {
            if (source.Find(Name) is not { } field)
                continue;
            foreach (var value in Kind == MapObjectPropertyKind.Choices ? field.Fields : [field])
                if ((Kind == MapObjectPropertyKind.Example ? value.Fields.Count > 0 : value.Text.Length > 0) && !found.Any(known => AreSame(known.Value, value)))
                    found.Add(new(value, name));
        }
        return found;
    }
}

/// <param name="Source">Nazwa obiektu, który ma tę wartość.</param>
public sealed record PropertyExample(ResourceField Value, string Source);

/// <summary>Obiekt z gry, z którego biorą się podpowiedzi.</summary>
public sealed record MapObjectExample(string Name, ResourceObject Source)
{
    /// <summary>Wszystkie obiekty tego typu, z nazwami z gry. Pliki zepsute pomija.</summary>
    public static IReadOnlyList<MapObjectExample> Read(IResourceLibrary library, string type) =>
        [.. library.Files.Where(file => file.ObjectType == type && !MapObjectDesign.IsOwnFile(file)).AsParallel().AsOrdered().Select(file => Read(library, file)).OfType<MapObjectExample>()];

    private static MapObjectExample? Read(IResourceLibrary library, ResourceFile file)
    {
        try
        {
            var source = library.ReadObject(file);
            return new(MapObjectDesign.ReadText(library, source, 0) is { Length: > 0 } name ? name.ReplaceLineEndings(" ") : file.ShortName, source);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}

/// <summary>Czysty plik Shared, który nie pochodzi od żadnego obiektu z gry.</summary>
public static class BlankMapObject
{
    // Pola wspólne wszystkim typom, w kolejności z gry. Pole, którego nie ma w pliku, dostałoby wartość domyślną z types.xml.
    // H5-Render: research/evidence/RN140A-fields.csv i docs/pseudocode/xdb.md
    private static readonly string[] Before = ["Model", "AnimSet", MapObjectDesign.BlockedField, MapObjectDesign.HoleField, MapObjectDesign.EntryField, "passableTiles"];
    private static readonly string[] After = ["Effect", "EffectWhenOwned", MapObjectDesign.TextsField, "SoundEffect", "AdventureSoundEffect", "RazedStatic", "Icon128"];

    public static MapObjectDesign Create(MapObjectType type)
    {
        var properties = MapObjectProperty.For(type);
        ResourceField[] fields =
        [
            .. Before.Select(name => new ResourceField(name, "", [])),
            .. properties.Any(property => property.Name == MapObjectProperty.MarkerField) ? (ResourceField[])[] : [new MapTile(0, 0).ToField() with { Name = MapObjectProperty.MarkerField }],
            .. After.Select(name => new ResourceField(name, "", [])),
            .. properties.Select(property => property.Kind == MapObjectPropertyKind.Tile ? property.CreateField(new MapTile(0, 0)) : property.CreateField(property.Initial)),
        ];
        var source = new ResourceObject(type.Name, ResourceKind.Other, null, fields);
        // Pliku nie ma ani w grze, ani na dysku. Leży w głównym folderze, więc nic w nim nie jest względne.
        var version = new ResourceVersion(new("Nowy obiekt", "", ResourceSourceKind.LooseFiles), 0, 0);
        return new(new ResourceFile($"Nowy.({type.Name}).xdb", ResourceKind.Other, [version]) { ObjectType = type.Name }, source, source) { IsBlank = true };
    }
}
