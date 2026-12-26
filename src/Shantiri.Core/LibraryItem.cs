using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Rodzaj elementu z biblioteki. Od niego zależy, gdzie w jednostce trafi rzecz, której żadna kość nie porusza.</summary>
public sealed record LibraryKind(string Id, string Name)
{
    public const string Model = "model", Head = "head", Torso = "torso", Arms = "arms", Legs = "legs", Weapon = "weapon", Shield = "shield", Headwear = "headwear",
        Shoulders = "shoulders", Back = "back", Belt = "belt", Ornament = "ornament", Other = "other";

    public static IReadOnlyList<LibraryKind> All { get; } =
    [
        new(Model, "Cały model"), new(Head, "Głowa"), new(Torso, "Tułów"), new(Arms, "Ręce"), new(Legs, "Nogi"), new(Weapon, "Broń"), new(Shield, "Tarcza"),
        new(Headwear, "Nakrycie głowy"), new(Shoulders, "Na ramiona"), new(Back, "Na plecy"), new(Belt, "Do pasa"), new(Ornament, "Ozdoba"), new(Other, "Inne"),
    ];

    // Nazwy plików bywają polskie i angielskie, a polskie bez znaków. Dokładniejsze słowa są wcześniej, bo „headband” zawiera „head”.
    private static readonly (string Kind, string[] Words)[] Names =
    [
        (Shield, ["shield", "tarcza", "puklerz", "buckler"]),
        (Headwear, ["helm", "hełm", "_hat", "kapelusz", "czapk", "czepek", "kaptur", "hood", "crown", "koron", "headband", "opask", "mask"]),
        (Shoulders, ["shoulder", "pauldron", "naramiennik"]),
        (Weapon, [.. BoneNames.WeaponWords.Where(word => word is not ("bow" or "axe")), "miecz", "topor", "topór", "luk_", "łuk", "włóczni", "wloczni", "widly", "widły", "maczug", "buzdygan", "sztylet",
            "noz_", "nóż", "kosa", "_cep", "_kij", "_lask", "młot", "mlot", "kusza", "crossbow", "axe", "bow_", "_bow"]),
        (Back, ["cape", "cloak", "peleryn", "plaszcz", "płaszcz", "backpack", "plecak", "quiver", "kolczan", "kołczan", "wing", "skrzyd"]),
        (Belt, ["belt", "pouch", "sakiewk", "sakwa", "pas_", "torba"]),
        (Head, ["head", "glowa", "głowa", "_face", "twarz", "hair", "wlosy", "włosy", "beard", "broda"]),
        (Legs, ["legs", "nogi", "boots", "buty", "pants", "spodnie", "trousers"]),
        (Arms, ["arms", "rece", "ręce", "ramiona", "glove", "rekawic", "rękawic", "bracer", "karwasz"]),
        (Torso, ["torso", "tulow", "tułów", "tunik", "tunic", "chest", "breastplate", "napiersnik", "napierśnik", "kaftan", "pancerz", "armor", "armour"]),
        (Ornament, ["ornament", "ozdob", "medal", "amulet", "badge", "emblem", "feather", "pioro", "pióro", "_gem", "klejnot"]),
    ];

    /// <summary>Rodzaj części z zestawu.</summary>
    /// <param name="slot">Znacznik i nazwa miejsca, w którym część stoi, albo null, gdy to dodatek.</param>
    /// <param name="group">Znacznik grupy dodatku.</param>
    public static string FromPart(KitSlot? slot, string? group, string name) => slot switch
    {
        null when Guess(name) is { } guessed and not (Head or Torso or Arms or Legs) => guessed,
        null => group switch { KitGroup.Head => Headwear, KitGroup.Shoulders => Shoulders, KitGroup.Back => Back, KitGroup.Belt => Belt, _ => Ornament },
        { Id: Head or Torso or Legs } => slot.Id,
        { Id: "arm-left" or "arm-right" } => Arms,
        { Id: "wings" or "tail" } => Back,
        _ => Guess(slot.Name) ?? Guess(name) ?? Other,
    };

    /// <summary>Rodzaj z tym znacznikiem. Nieznany trafia do innych.</summary>
    public static LibraryKind Find(string? id) => All.FirstOrDefault(kind => kind.Id == id) ?? All[^1];

    /// <summary>Rodzaj, na który wskazuje nazwa pliku albo siatki, albo null.</summary>
    public static string? Guess(string name)
    {
        // Podkreślenia na końcach pozwalają odróżnić całe krótkie słowo, na przykład „pas”, od środka innego.
        var text = $"_{name.ToLowerInvariant().Replace(' ', '_').Replace('-', '_').Replace('.', '_').Replace("elbow", "", StringComparison.Ordinal)}_"; // Łokieć (elbow) ma w środku łuk (bow).
        return Names.FirstOrDefault(entry => entry.Words.Any(word => text.Contains(word, StringComparison.Ordinal))).Kind;
    }

    public override string ToString() => Name;
}

/// <summary>Kość szkieletu z pliku. Tyle wystarcza, żeby porównać go ze szkieletami jednostek bez ponownego czytania pliku.</summary>
/// <param name="Parent">Numer kości nadrzędnej albo -1.</param>
/// <param name="X">Miejsce kości, gdy siatkę z nią połączono, w osiach gry.</param>
public sealed record LibraryBone(string Name, int Parent, float X, float Y, float Z);

/// <summary>To, co program przeczytał z pliku .glb.</summary>
/// <param name="Textures">Rozmiary tekstur, na przykład 512×512.</param>
/// <param name="Bones">Szkielet z pliku. Pusty, gdy plik go nie ma.</param>
/// <param name="Width">Wymiary w jednostkach z pliku.</param>
/// <param name="Kind">Rodzaj, który program proponuje według nazw i kości.</param>
public sealed record LibraryFacts(int Triangles, IReadOnlyList<string> Textures, IReadOnlyList<LibraryBone> Bones, float Width, float Depth, float Height, string Kind);

/// <summary>Element biblioteki: plik .glb i jego etykiety.</summary>
/// <param name="Name">Nazwa dla użytkownika. Plik może mieć inną.</param>
public sealed record LibraryItem(string Id, string Name)
{
    /// <summary>Ścieżka pliku względem folderu biblioteki.</summary>
    [JsonIgnore]
    public string File { get; init; } = "";

    /// <summary>Znacznik z <see cref="LibraryKind"/>.</summary>
    public string Kind { get; init; } = LibraryKind.Other;

    /// <summary>Jednostki, do których pasuje. Pusta lista to element uniwersalny, a null oznacza, że program żadnej nie znalazł albo jeszcze nie szukał.</summary>
    public IReadOnlyList<string>? Units { get; init; }

    /// <summary>Nazwa frakcji albo pusty tekst.</summary>
    public string Faction { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = [];
    public bool IsFavorite { get; init; }
    public DateTime Added { get; init; }

    /// <summary>Materiał, który dostanie część w zestawie. Plik .glb nie zna połysku ani odbić z gry.</summary>
    public KitFinish Finish { get; init; } = KitFinish.Original;

    /// <summary>Wersja pliku, z której są <see cref="Facts"/>. Po zmianie pliku program czyta go od nowa, a etykiety zostają.</summary>
    public string Stamp { get; init; } = "";

    /// <summary>Null, gdy pliku jeszcze nie przeczytano.</summary>
    public LibraryFacts? Facts { get; init; }

    [JsonIgnore]
    public bool IsUniversal => Units is { Count: 0 };

    /// <summary>Część ciała zgina się razem z nim, więc bez pasującego szkieletu trafi do jednostki tylko jako sztywny dodatek.</summary>
    [JsonIgnore]
    public bool IsBody => Kind is LibraryKind.Model or LibraryKind.Head or LibraryKind.Torso or LibraryKind.Arms or LibraryKind.Legs;

    /// <summary>Czy pokazać element, gdy szuka się rzeczy dla tej jednostki.</summary>
    /// <param name="unit">Nazwa modelu jednostki, na przykład Peasant.</param>
    /// <param name="isFitting">Szkielet z pliku pasuje do jednostki.</param>
    public bool Suits(string unit, bool isFitting) => isFitting || (Units is null ? !IsBody : IsUniversal || Units.Contains(unit, StringComparer.OrdinalIgnoreCase));

    /// <summary>Uzupełnia etykiety, których nikt jeszcze nie ustawił.</summary>
    public LibraryItem With(LibraryUnits found) => Units is not null ? this : this with
    {
        Units = found.Names.Count > 0 ? found.Names : IsBody ? null : [],
        Faction = Faction.Length > 0 ? Faction : found.Faction,
    };

    /// <summary>Czy pasuje do wyszukiwanego tekstu. Każde słowo musi być w nazwie albo w którejś etykiecie.</summary>
    public bool Matches(string text)
    {
        var known = string.Join('\n', [Name, File, LibraryKind.Find(Kind).Name, Faction, .. Tags, .. Units ?? []]);
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => known.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Etykiety wpisane po przecinku, bez powtórzeń.</summary>
    public static IReadOnlyList<string> ReadLabels(string text) =>
        [.. text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.CurrentCultureIgnoreCase)];
}

/// <summary>Plik .glb odczytany bez żadnej jednostki.</summary>
/// <param name="Model">Model do podglądu, w układzie gry.</param>
/// <param name="Problem">Co przeszkodzi w użyciu albo pusty tekst.</param>
public sealed record LibraryAsset(LibraryFacts Facts, ModelContent Model, string Problem);

/// <summary>Jednostki z gry, których szkielet pasuje do pliku.</summary>
/// <param name="Faction">Frakcja najlepiej pasującej albo pusty tekst.</param>
public sealed record LibraryUnits(IReadOnlyList<string> Names, string Faction);

/// <summary>Część zestawu przygotowana dla biblioteki.</summary>
/// <param name="Content">Plik .glb.</param>
/// <param name="Kind">Znacznik z <see cref="LibraryKind"/>.</param>
/// <param name="Finish">Materiał, którego plik nie przechowa.</param>
public sealed record PartCopy(byte[] Content, string Kind, KitFinish Finish, int Triangles);

/// <summary>Część przygotowana z pliku z biblioteki.</summary>
/// <param name="Slot">Miejsce w zestawie albo null, gdy to dodatek.</param>
/// <param name="Group">Grupa dodatku albo null.</param>
/// <param name="EdgePoints">Ile punktów ma krawędź cięcia. Zero, gdy część żadnej nie ma.</param>
/// <param name="OpenPoints">Ile z nich nie ma odpowiednika w części, więc zostałaby tam szpara.</param>
/// <param name="Content">Część gotowa do zapisania w folderze zestawu.</param>
public sealed record LibraryPiece(string Name, string? Slot, string? Group, int Triangles, int EdgePoints, int OpenPoints, IReadOnlyList<ImportNote> Notes, byte[] Content)
{
    /// <summary>Która to część pliku: znacznik miejsca zestawu, a dla osobnej rzeczy jej nazwa. Pusty, gdy cały plik jest jedną częścią. Nowa wersja pliku ma te same.</summary>
    public string Key { get; init; } = "";

    /// <summary>Przeszkoda, przez którą części nie da się dodać, albo pusty tekst.</summary>
    public string Problem => string.Join(' ', Notes.Where(note => note.IsProblem).Select(note => note.Text));
}
