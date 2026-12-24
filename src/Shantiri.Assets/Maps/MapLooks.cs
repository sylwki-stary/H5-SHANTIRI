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
        var owner = ObjectLook.FindOwner(source);
        var town = shared.Type == "AdvMapTownShared" ? ObjectLook.FindTownLook(source) : 0;
        key = $"{key}|{owner}|{town}";
        if (!_looks.TryGetValue(key, out var look))
            _looks.Add(key, look = Create(shared, owner, town));
        return look;
    }

    private MapLook? Create(ResourceObject shared, int owner, int town)
    {
        var (model, animations, effect) = ObjectLook.Find(library, shared, owner, town);
        // Niewidzialny budynek, na przykład miejsce zdarzenia, nie podaje ani modelu, ani efektu.
        if (!SceneReader.IsSet(model) && !SceneReader.IsSet(effect))
            return new([], null, null, null);
        // Obiekt, którego całym wyglądem jest efekt, wskazuje model bez siatek.
        var content = SceneReader.IsSet(model) ? SceneReader.TryRead(() => library.ReadObject(model) is { } found ? models.Read(SceneReader.FileOf(model), found, allowsEmpty: true) : null) : null;
        var isEmpty = content is { Parts.Count: 0 };
        if (isEmpty)
            content = null;
        var motion = content?.Skeleton is null || content.Parts.All(part => part.Mesh.Skin.Length == 0) ? null : _scenes.ReadIdle(animations, FindClip(shared.Type, owner));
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

    /// <summary>Kopalnia, siedlisko i garnizon mają osobny ruch, dopóki nikt ich nie zajął.</summary>
    // H5-Render: docs/pseudocode/adventure-owned.md §1, VA 00451F30 (klipy); wstęp i VA 00452930 (które obiekty mają właściciela)
    private static string FindClip(string type, int owner) =>
        owner == 0 && type is ("AdvMapMineShared" or "AdvMapDwellingShared" or "AdvMapGarrisonShared" or "AdvMapDwarvenWarrenShared") ? "idle01" : SceneReader.Idle;
}
