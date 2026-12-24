using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Wygląd obiektu, który sam nie jest modelem: obiektu mapy, bohatera, miasta albo stworzenia.</summary>
/// <param name="Animations">Zestaw, z którym obiekt stoi na mapie.</param>
/// <param name="Effect">Efekt, który gra przy obiekcie cały czas.</param>
// H5-Render: docs/pseudocode/adventure-scene.md §2, VA 00CE1160
internal sealed record ObjectLook(ResourceField? Model, ResourceField? Animations, ResourceField? Effect)
{
    /// <summary>Postać, z której pochodzi model. Ma też ruchy z areny.</summary>
    public ResourceObject? Character { get; init; }

    /// <summary>Czy obiekt tego typu ma wygląd opisany inaczej niż samym polem Model.</summary>
    public static bool IsKnown(string? type) => type is "Creature" or "CreatureVisual" || IsMapObject(type);

    /// <summary>Wspólny opis obiektów mapy, na przykład AdvMapMineShared.</summary>
    public static bool IsMapObject(string? type) => type is not null && type.StartsWith("AdvMap", StringComparison.Ordinal) && type.EndsWith("Shared", StringComparison.Ordinal);

    /// <summary>Wygląd obiektu otwartego osobno. Null, gdy to obiekt innego rodzaju.</summary>
    public static ObjectLook? Find(ResourceLibrary library, ResourceObject source)
    {
        // Obiekt z listy mapy zna swojego właściciela i budynki, a resztę bierze ze wspólnego opisu.
        if (source.Type.StartsWith("AdvMap", StringComparison.Ordinal) && SceneReader.IsSet(source.Find("Shared")))
            return SceneReader.TryRead(() => library.ReadObject(source.Find("Shared"))) is { } shared ? Find(library, shared, FindOwner(source), FindTownLook(source)) : null;
        return IsKnown(source.Type) ? Find(library, source, 0, 0) : null;
    }

    /// <param name="shared">Wspólny opis obiektu mapy, stworzenie albo jego wygląd.</param>
    /// <param name="owner">Numer gracza albo zero, gdy obiekt nie ma właściciela.</param>
    /// <param name="town">Wynik <see cref="FindTownLook"/>.</param>
    public static ObjectLook Find(ResourceLibrary library, ResourceObject shared, int owner, int town) => shared.Type switch
    {
        "AdvMapHeroShared" => FromCharacter(library, shared.Find("HeroCharacterAdventure"), owner) ?? Direct(shared, owner),
        "AdvMapTownShared" => FindTown(library, shared, town, owner),
        // Skrypt mapy może zmienić stan. Podgląd pokazuje pierwszy. H5-Render: docs/pseudocode/adventure-scene.md §2, VA 008B2550
        "AdvMapStandShared" when shared.Items("States").FirstOrDefault() is { } state =>
            new(SceneReader.Part(state, "Model"), SceneReader.Part(state, "AnimSet"), SceneReader.Part(state, "Effect")),
        // Na mapie i na arenie stworzenie ma inny opis. Osobno widać to z areny, bo ma ono wszystkie ruchy.
        "Creature" => (Read(library, shared.Find("Visual")) is { } visual ? FromCharacter(library, visual.Find("AnimCharacter"), 0) : null)
            ?? (Read(library, shared.Find("MonsterShared")) is { } monster ? Direct(monster, 0) : new(null, null, null)),
        "CreatureVisual" => FromCharacter(library, shared.Find("AnimCharacter"), 0) ?? new(null, null, null),
        _ => Direct(shared, owner),
    };

    /// <summary>Model bez żadnej siatki albo brak modelu: gra pokazuje wtedy sam efekt.</summary>
    public bool IsOnlyEffect(ResourceLibrary library) => SceneReader.IsSet(Effect)
        && (!SceneReader.IsSet(Model) || Read(library, Model) is { } model && Read(library, model.Find("Geometry")) is { } geometry && geometry.Find("NumMeshes") is { Text: "0" });

    // Obiekt z właścicielem ma inny efekt niż wolny. H5-Render: docs/pseudocode/adventure-scene.md §2, VA 00452930
    private static ObjectLook Direct(ResourceObject shared, int owner) =>
        new(shared.Find("Model"), shared.Find("AnimSet"), owner > 0 ? shared.Find("EffectWhenOwned") : shared.Find("Effect"));

    // H5-Render: docs/pseudocode/adventure-scene.md §2, VA 008DF730; docs/pseudocode/adventure-object-base.md, VA 008BAE00
    private static ObjectLook? FromCharacter(ResourceLibrary library, ResourceField? field, int owner)
    {
        if (Read(library, field) is not { } character)
            return null;
        var colour = character.Items("ColourModels").ElementAtOrDefault(owner);
        return new(SceneReader.IsSet(colour) ? colour : character.Find("Model"), character.Find("AdvMapAnimSet"), null) { Character = character };
    }

    private static ObjectLook FindTown(ResourceLibrary library, ResourceObject shared, int look, int owner)
    {
        if (Read(library, shared.Find("Exterior")) is not { } exterior)
            return Direct(shared, owner);
        var upgrades = exterior.Items("upgrades");
        return (upgrades.ElementAtOrDefault(look) ?? upgrades.LastOrDefault()) is { } upgrade
            ? new(SceneReader.Part(upgrade, "Model"), exterior.Find("AnimSet"), SceneReader.Part(upgrade, "Effect")) : new(null, null, null);
    }

    /// <summary>Miasto wygląda tak, jak każą mury, ratusz i gildia magów, z którymi zaczyna grę.</summary>
    // H5-Render: docs/pseudocode/towns.md §5, VA 00CCE500; docs/pseudocode/town-functions.md, VA 00CD6460 (poziomy początkowe)
    public static int FindTownLook(ResourceObject town)
    {
        var walls = Level("TB_FORT") switch { 0 => 0, < 3 => 1, _ => 2 };
        return Math.Max(1, Level("TB_TOWN_HALL")) switch
        {
            >= 4 => 9,
            3 => 6 + walls,
            _ => walls + (Level("TB_MAGIC_GUILD") > 0 ? 3 : 0),
        };

        // Poziom jest zapisany słowem, na przykład BLD_UPG_2. Bez poziomu budynku nie ma.
        int Level(string type) => town.Items("buildings").FirstOrDefault(item => SceneReader.Part(item, "Type")?.Text == type) is { } building
            && SceneReader.Part(building, "InitialUpgrade")?.Text is [.., var digit] && char.IsAsciiDigit(digit) ? digit - '0' : 0;
    }

    /// <summary>Numer gracza albo zero, gdy obiekt nie ma właściciela.</summary>
    public static int FindOwner(ResourceObject source) =>
        source.Text("PlayerID") is ['P', 'L', 'A', 'Y', 'E', 'R', '_', .. var number] && int.TryParse(number, out var player) ? player : 0;

    private static ResourceObject? Read(ResourceLibrary library, ResourceField? field) => SceneReader.TryRead(() => library.ReadObject(field));
}
