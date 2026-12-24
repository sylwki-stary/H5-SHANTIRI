using System.Globalization;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>
/// Znajduje wszystkie wyglądy obiektu, które zna gra: kolory graczy, etapy rozbudowy miasta, stany i obecność właściciela.
/// Każdy wygląd to ten sam obiekt z podmienionymi polami, więc dalej czyta się go tak, jak każdy inny.
/// </summary>
internal static class LookVariants
{
    /// <summary>Pole, którego nie ma w plikach gry. Podaje poziom wszystkich budynków sceny miasta zamiast poziomów z pliku.</summary>
    public const string BuildingLevel = "ShantiriBuildingLevel";

    // Obiekt mapy z samymi polami wyglądu. Typ kończy się tak, żeby czytał go ObjectLook.
    private const string PlainObject = "AdvMapLookShared";

    /// <returns>Pierwszy jest wygląd, który widać bez wybierania. Pusta lista, gdy obiekt ma tylko jeden.</returns>
    public static IReadOnlyList<ObjectVariant> Find(ResourceLibrary library, ResourceObject source)
    {
        IEnumerable<ObjectVariant> found = source.Type switch
        {
            "Character" => FindColours(source),
            "AdvMapTownShared" => FindTowns(library, source),
            "AdvMapStandShared" => source.Items("States").Select((state, index) => Create($"Stan {index + 1}{FileOf(SceneReader.Part(state, "Model"))}", state.Fields)),
            "ArenaDesc" => FindBuildings(library, source),
            _ when ObjectLook.IsKnown(source.Type) => ObjectLook.Find(library, source)?.Character is { } character ? FindColours(character, isOnMap: source.Type == "AdvMapHeroShared") : FindOwned(source),
            _ => [],
        };
        ObjectVariant[] variants = [.. found];
        return variants.Length > 1 ? variants : [];
    }

    // Lista ma model dla każdego gracza, a pierwszy jest bez gracza. H5-Render: docs/pseudocode/adventure-scene.md §2, VA 008DF730; docs/pseudocode/scenes-code.md
    private static IEnumerable<ObjectVariant> FindColours(ResourceObject character, bool isOnMap = false)
    {
        var colours = character.Items("ColourModels");
        if (!colours.Any(SceneReader.IsSet))
            yield break;
        // Postać otwarta osobno pokazuje swój model, a bohater ten, który ma na mapie bez gracza.
        if (!isOnMap || !SceneReader.IsSet(colours[0]))
            yield return new("Bez koloru gracza", character);
        for (var player = isOnMap ? 0 : 1; player < colours.Count; player++)
            if (SceneReader.IsSet(colours[player]))
                yield return new(player == 0 ? $"Bez gracza{FileOf(colours[player])}" : $"Gracz {player}{FileOf(colours[player])}",
                    character with { Fields = [colours[player] with { Name = "Model" }, .. character.Fields.Where(field => field.Name != "Model")] });
    }

    // Kolejność wyglądów: H5-Render: docs/pseudocode/towns.md §5, VA 00CCE500
    private static IEnumerable<ObjectVariant> FindTowns(ResourceLibrary library, ResourceObject town)
    {
        if (SceneReader.TryRead(() => library.ReadObject(town.Find("Exterior"))) is not { } exterior)
            return FindOwned(town);
        string[] walls = ["bez murów", "fort albo cytadela", "zamek"];
        ResourceField[] animations = exterior.Find("AnimSet") is { } set ? [set] : [];
        return exterior.Items("upgrades").Select((upgrade, index) => (upgrade, index)).Where(item => SceneReader.IsSet(SceneReader.Part(item.upgrade, "Model")))
            .Select(item => Create(item.index switch
            {
                < 3 => $"Miasto {walls[item.index]}",
                < 6 => $"Gildia magów, {walls[item.index - 3]}",
                < 9 => $"Ratusz poziomu 3, {walls[item.index - 6]}",
                9 => "Ratusz poziomu 4",
                _ => $"Wygląd {item.index + 1}",
            }, [.. item.upgrade.Fields.Where(field => field.Name != "AnimSet"), .. animations]));
    }

    private static IEnumerable<ObjectVariant> FindOwned(ResourceObject source)
    {
        var (free, owned) = (source.Find("Effect"), source.Find("EffectWhenOwned"));
        // Większość obiektów nie ma właściciela i to pole jest w nich puste.
        if (!SceneReader.IsSet(owned) || free?.Link?.Path == owned!.Link?.Path && owned.Link is not null)
            return [];
        return
        [
            new("Bez właściciela", source),
            new("Z właścicielem", source with { Fields = [owned with { Name = "Effect" }, .. source.Fields.Where(field => field.Name != "Effect")] }),
        ];
    }

    // H5-Render: docs/pseudocode/town-scene.md §3, VA 00A85DE0
    private static IEnumerable<ObjectVariant> FindBuildings(ResourceLibrary library, ResourceObject scene)
    {
        var levels = scene.Items("objects").Where(SceneReader.IsSet).Select(field => SceneReader.TryRead(() => library.ReadObject(field)))
            .Where(item => item is { Type: "ArenaModObject" } && item.Text("Name") != "grid").Select(item => item!.Items("upgrades").Count).DefaultIfEmpty(0).Max();
        if (levels < 2)
            yield break;
        yield return new("Budynki jak w pliku", scene);
        for (var level = 0; level < levels; level++)
            yield return new(level == levels - 1 ? "Budynki najwyższego poziomu" : $"Budynki do poziomu {level}",
                scene with { Fields = [.. scene.Fields, new(BuildingLevel, level.ToString(CultureInfo.InvariantCulture), [])] });
    }

    private static ObjectVariant Create(string name, IReadOnlyList<ResourceField> look) => new(name, new(PlainObject, default, null, look));

    private static string FileOf(ResourceField? field) => field?.Link?.File is { } file ? $": {file.ShortName}" : "";
}
