using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// To, co poza modelem z bitwy pokazuje jednostkę: opis na mapie przygody i ikony. Szuka w górę od modelu, przez postać i wygląd stworzenia, do
/// samego stworzenia.
/// </summary>
/// <param name="game">Spis z powiązaniami.</param>
/// <param name="clean">Spis z <see cref="ModelExchange.FindOriginal"/>. Z niego są pliki przed zmianą.</param>
/// <param name="model">Model z bitwy.</param>
internal sealed class UnitFiles(ResourceLibrary game, ResourceLibrary clean, ResourceFile model)
{
    private const string Monster = "AdvMapMonsterShared";

    /// <summary>Przy mniejszej części wspólnych kości ruchy z mapy zniekształciłyby model z bitwy.</summary>
    // Zmierzone na Chłopie (48 z 48 kości) i Czarnym Smoku (106 ze 107).
    private const float SmallestShare = 0.9f;

    /// <summary>Większy obrazek wczytuje się w całości.</summary>
    private const int IconSize = 1024;

    // Gra bierze pierwszą, która jest: wybranej wielkości, a potem 128, 64, zwykłą i 32. Dlatego zmieniają się wszystkie, które ma jednostka.
    // H5-Render: docs/pseudocode/combat-army-functions.md, CreatureIcon, VA 004BCCA0
    private static readonly string[] IconFields = ["Icon", "Icon32", "Icon64", "Icon128"];

    private readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase) { model.Path };

    /// <summary>Okno pyta o jednostkę i o wspólne ruchy z dwóch wątków, a szukanie zbiera <see cref="_own"/>, więc może trwać tylko jedno.</summary>
    public KitUnits Found
    {
        get
        {
            lock (_own)
                return field ??= Find();
        }
    }

    /// <summary>Plik należy do tej jednostki.</summary>
    public bool IsOwn(string path) => Found is not null && _own.Contains(path);

    private KitUnits Find()
    {
        if (!game.HasLinks)
            return KitUnits.None;
        var (visuals, creatures) = (new List<ResourceObject>(), new List<ResourceObject>());
        foreach (var user in game.GetUsers(model).Where(user => user.ObjectType == "Character"))
            foreach (var look in game.GetUsers(user).Where(file => file.ObjectType == "CreatureVisual"))
            {
                Add(look, visuals);
                foreach (var creature in game.GetUsers(look).Where(file => file.ObjectType == "Creature"))
                    Add(creature, creatures);
            }
        return new([.. creatures.Select(FindMap).OfType<KitMapUnit>().DistinctBy(map => map.File.Path)], [.. visuals.SelectMany(FindIcons).DistinctBy(icon => icon.File.Path)]);

        // Powiązania bywają inne niż w oryginale, bo mod mógł już coś zmienić, a postać może wskazywać ten model tylko w kolorach gracza.
        void Add(ResourceFile file, List<ResourceObject> found)
        {
            if (!_own.Contains(file.Path) && clean.GetFile(file.Path) is { } known && SceneReader.TryRead(() => clean.ReadObject(known)) is { } source
                && string.Equals(ObjectLook.Find(clean, source)?.Model?.Link?.File?.Path, model.Path, StringComparison.OrdinalIgnoreCase))
            {
                _own.Add(file.Path);
                found.Add(source);
            }
        }
    }

    // Bez własnego modelu mapa bierze model z bitwy. H5-Render: docs/pseudocode/adventure-monsters.md, RefreshLook, VA 004EF190
    private KitMapUnit? FindMap(ResourceObject creature)
    {
        if (creature.Find("MonsterShared")?.Link?.File is not { } file || SceneReader.TryRead(() => clean.ReadObject(file)) is not { Type: Monster } monster)
            return null;
        _own.Add(file.Path);
        if (monster.Find("Model") is not { } own || !SceneReader.IsSet(own) || own.Link is { File: { } known, ObjectId: null } && known.Path.Equals(model.Path, StringComparison.OrdinalIgnoreCase))
            // Opis z własnym modelem musi mieć też własne ruchy, bo badania nie mówią, czy gra weźmie wtedy ruchy z bitwy.
            return new(file, KitMapFit.Same) { CanSimplify = monster.Find("AnimSet") is { } moves && SceneReader.IsSet(moves) };
        if (FindSkeleton(clean.ReadObject(clean.GetFile(model.Path)!)) is not { } bones)
            return new(file, KitMapFit.OtherBones);
        // Zestaw animacji mapy powstał dla szkieletu jej modelu.
        var match = SceneReader.TryRead(() => clean.ReadObject(own)) is { } simple && FindSkeleton(simple) is { } from ? new BoneMatch(from, bones) : null;
        return match is not null && match.Shared >= SmallestShare * bones.Bones.Count ? new(file, KitMapFit.Fits, match.Scale) : new(file, KitMapFit.OtherBones);
    }

    private SkeletonContent? FindSkeleton(ResourceObject source) =>
        SceneReader.TryRead(() => clean.ReadObject(source.Find("Skeleton"))?.ContentFile is { } file ? clean.Read(file, GrannyReader.ReadSkeleton) : null);

    private IEnumerable<KitGameIcon> FindIcons(ResourceObject visual)
    {
        foreach (var file in IconFields.Select(name => visual.Find(name)?.Link?.File).OfType<ResourceFile>().DistinctBy(file => file.Path))
        {
            if (SceneReader.TryRead(() => clean.ReadObject(file)) is not { } texture || clean.FindTexture(texture) is not { } image)
                continue;
            if (SceneReader.TryRead(() => clean.Read(image, bytes => DdsReader.Read(bytes, IconSize))) is not { } content || content.Width != content.Height || content.Image.Width != content.Width)
                continue; // Ujęcie jest kwadratowe, więc innego obrazka nie zastąpi.
            var users = game.GetUsers(image).SelectMany(game.GetUsers).Select(user => user.Path).Where(path => !_own.Contains(path)).Distinct(StringComparer.OrdinalIgnoreCase);
            yield return new(image, content.Image, [.. users.Order(StringComparer.OrdinalIgnoreCase)]);
        }
    }

    /// <summary>Dokłada do modelu z bitwy opisy z mapy przygody i nowe ikony.</summary>
    /// <param name="isOnMap">Jednostka na mapie ma dostać model z bitwy.</param>
    /// <param name="limit">Najwięcej trójkątów na mapie. Gęstszy model trafia tam w uproszczonej kopii. Null oznacza, że nie ma granicy.</param>
    public ModelImport AddTo(ModelImport import, bool isOnMap, int? limit, Func<int, TextureImage>? drawIcon)
    {
        var added = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        // Bez zmian w modelu mapa zostaje przy swoim, prostszym.
        KitMapUnit[] maps = import.Files.Count == 0 ? [] : [.. Found.Maps.Where(map => map.Fit == KitMapFit.Fits ? isOnMap : map.CanSimplify)];
        var simple = maps.Length > 0 && limit is { } most ? MapModel.Create((ResourceLibrary)import.Library, model, most) : null;
        foreach (var map in maps.Where(map => map.Fit == KitMapFit.Fits || simple is not null))
        {
            var text = clean.Read(clean.GetFile(map.File.Path)!, bytes => new XdbText(map.File, bytes));
            new ObjectText(text, text.Root).SetLink("Model", simple is null ? model.Path : MapModel.FindPath(model.Path), "Model");
            added[map.File.Path] = text.Write(keepsFolder: true);
        }
        if (added.Count > 0)
            foreach (var (path, content) in simple ?? new Dictionary<string, byte[]>())
                added[path] = content;
        var users = import.Users.Where(path => !_own.Contains(path));
        if (drawIcon is not null)
            foreach (var icon in Found.Icons)
            {
                added[icon.File.Path] = DdsWriter.Replace(clean.Read(clean.GetFile(icon.File.Path)!, bytes => bytes), drawIcon(icon.Image.Width));
                users = users.Concat(icon.Users);
            }
        if (added.Count == 0)
            return import;
        var files = import.Files.Concat(added).ToDictionary(StringComparer.OrdinalIgnoreCase);
        return import with
        {
            Library = ((ResourceLibrary)import.Library).WithFiles(added),
            Files = files,
            Users = [.. users.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
            IsInGame = files.All(file => ModelExchange.IsSame(game, file.Key, file.Value)),
        };
    }
}
