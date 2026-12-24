using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <summary>Wygląd obiektu mapy. Jeden wygląd ma zwykle wiele obiektów.</summary>
/// <param name="Ground">Części, które układają się na gruncie albo są jego kawałkiem.</param>
/// <param name="Model">Pozostałe części albo null, gdy ich nie ma.</param>
/// <param name="Motion">Ruch modelu w pętli albo null, gdy model stoi.</param>
/// <param name="Effect">Efekt przy obiekcie albo null.</param>
internal sealed record MapLook(IReadOnlyList<ModelPart> Ground, ModelContent? Model, AnimationContent? Motion, SceneActor? Effect);

/// <summary>Znajduje wygląd obiektów mapy: model, ruch i efekt.</summary>
// H5-Render: docs/pseudocode/adventure-scene.md §2, VA 00CE1160
internal sealed class MapLooks(ResourceLibrary library, ModelReader models)
{
    private readonly Dictionary<string, MapLook?> _looks = new(StringComparer.OrdinalIgnoreCase);
    private readonly EffectReader _effects = new(library);
    private readonly SceneReader _scenes = new(library);
    private readonly HashSet<string> _problems = [];

    public IEnumerable<string> Problems => _problems.Concat(_effects.Problems).Concat(_scenes.Problems);

    /// <param name="source">Obiekt z listy mapy.</param>
    /// <param name="shared">Jego wspólny opis.</param>
    /// <param name="key">Odróżnia wspólny opis od innych.</param>
    /// <returns>Null, gdy obiekt nie ma nic do pokazania.</returns>
    public MapLook? Read(ResourceObject source, ResourceObject shared, string key)
    {
        var owner = FindOwner(source);
        var town = shared.Type == "AdvMapTownShared" ? FindTownLook(source) : 0;
        key = $"{key}|{owner}|{town}";
        if (!_looks.TryGetValue(key, out var look))
            _looks.Add(key, look = Create(shared, owner, town));
        return look;
    }

    private MapLook? Create(ResourceObject shared, int owner, int town)
    {
        var (model, animations, effect) = shared.Type switch
        {
            "AdvMapHeroShared" => FindHero(shared, owner),
            "AdvMapTownShared" => FindTown(shared, town),
            // Skrypt mapy może zmienić stan. Podgląd pokazuje pierwszy. H5-Render: docs/pseudocode/adventure-scene.md §2, VA 008B2550
            "AdvMapStandShared" when shared.Items("States").FirstOrDefault() is { } state =>
                (SceneReader.Part(state, "Model"), SceneReader.Part(state, "AnimSet"), SceneReader.Part(state, "Effect")),
            // Obiekt z właścicielem ma inny efekt niż wolny. H5-Render: docs/pseudocode/adventure-scene.md §2, VA 00452930
            _ => (shared.Find("Model"), shared.Find("AnimSet"), owner > 0 ? shared.Find("EffectWhenOwned") : shared.Find("Effect")),
        };
        // Obiekt, którego całym wyglądem jest efekt, wskazuje model bez siatek.
        var content = SceneReader.IsSet(model) ? SceneReader.TryRead(() => library.ReadObject(model) is { } found ? models.Read(SceneReader.FileOf(model), found, allowsEmpty: true) : null) : null;
        var isEmpty = content is { Parts.Count: 0 };
        if (isEmpty)
            content = null;
        var motion = content?.Skeleton is null || content.Parts.All(part => part.Mesh.Skin.Length == 0) ? null : _scenes.ReadIdle(animations);
        ModelPart[] ground = [.. (content?.Parts ?? []).Where(part => part.Material.IsGround || part.Material.LiesOnGround)];
        if (ground.Length > 0)
            content = ground.Length == content!.Parts.Count ? null : content with { Parts = [.. content.Parts.Except(ground)] };
        var effects = _effects.Read(effect);
        if (content is null && !isEmpty && ground.Length == 0 && effects is not null && SceneReader.IsSet(model))
            _problems.Add($"Obiekt pokazuje sam efekt, bo nie odczytano modelu: {SceneReader.FileOf(model)}.");
        return content is null && !isEmpty && ground.Length == 0 && effects is null ? null
            : new(ground, content is null ? null : content with { Problems = [] }, motion, effects is null ? null : CreateActor(effects));
    }

    /// <summary>Sam efekt, na przykład pogoda albo rozbryzg fali. Null, gdy gra nie ma takiego pliku.</summary>
    public SceneActor? ReadEffect(ResourceField? field) => _effects.Read(field) is { } effect ? CreateActor(effect) : null;

    /// <summary>Ptaki nad mapą: model i klipy, z których gra losuje jeden dla każdego ptaka.</summary>
    // H5-Render: docs/pseudocode/part-classes.md §6, VA 00A9AF90
    public (ModelContent Model, IReadOnlyList<AnimationContent> Motions)? ReadBirds(ResourceObject source)
    {
        var field = source.Find("Model");
        return SceneReader.TryRead(() => library.ReadObject(field) is { } found ? models.Read(SceneReader.FileOf(field), found) : null) is { } model
            ? (model with { Problems = [] }, _scenes.ReadMotions(source.Find("AnimSet"))) : null;
    }

    private static SceneActor CreateActor(EffectContent effect) => new(Empty, MapReader.Animation with { Effect = effect });

    private static ModelContent Empty { get; } = new("", [], default, default, []);

    // H5-Render: docs/pseudocode/adventure-scene.md §2, VA 008DF730; docs/pseudocode/adventure-object-base.md, VA 008BAE00
    private (ResourceField?, ResourceField?, ResourceField?) FindHero(ResourceObject shared, int owner)
    {
        if (library.ReadObject(shared.Find("HeroCharacterAdventure")) is not { } character)
            return (shared.Find("Model"), shared.Find("AnimSet"), shared.Find("Effect"));
        var colour = character.Items("ColourModels").ElementAtOrDefault(owner);
        return (SceneReader.IsSet(colour) ? colour : character.Find("Model"), character.Find("AdvMapAnimSet"), null);
    }

    private (ResourceField?, ResourceField?, ResourceField?) FindTown(ResourceObject shared, int look)
    {
        if (library.ReadObject(shared.Find("Exterior")) is not { } exterior)
            return (shared.Find("Model"), shared.Find("AnimSet"), shared.Find("Effect"));
        var upgrades = exterior.Items("upgrades");
        var upgrade = upgrades.ElementAtOrDefault(look) ?? upgrades.LastOrDefault();
        return upgrade is null ? default : (SceneReader.Part(upgrade, "Model"), exterior.Find("AnimSet"), SceneReader.Part(upgrade, "Effect"));
    }

    /// <summary>Miasto wygląda tak, jak każą mury, ratusz i gildia magów, z którymi zaczyna grę.</summary>
    // H5-Render: docs/pseudocode/towns.md §5, VA 00CCE500; docs/pseudocode/town-functions.md, VA 00CD6460 (poziomy początkowe)
    internal static int FindTownLook(ResourceObject town)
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
    private static int FindOwner(ResourceObject source) =>
        source.Text("PlayerID") is ['P', 'L', 'A', 'Y', 'E', 'R', '_', .. var number] && int.TryParse(number, out var player) ? player : 0;
}
