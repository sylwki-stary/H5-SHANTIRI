namespace Shantiri.Core;

/// <summary>Ruch zapisany gdziekolwiek w obiekcie: w zestawie animacji, w efekcie albo w samym modelu.</summary>
/// <param name="Node">Miejsce w gałęzi klocka.</param>
/// <param name="Obstacle">Dlaczego gra nie odtworzy tego ruchu z tego miejsca. Puste, gdy odtworzy.</param>
public sealed record MapObjectMotion(BranchNode Node, string Obstacle)
{
    private const string Clip = "BasicSkelAnim";

    public string Name => Node.Link.File?.ShortName ?? "zapisany w pliku";
    public bool Plays => Obstacle.Length == 0;

    /// <summary>Ruch leży głębiej niż w samym zestawie animacji.</summary>
    public bool IsDeep => Node is not { Slot.Type: "AnimSet", Parent.Parent: null };

    /// <summary>Droga od klocka do ruchu, na przykład „Efekt, Model 1”.</summary>
    public string Place
    {
        get
        {
            var titles = new List<string>();
            for (var node = Node.Parent; node is not null; node = node.Parent)
                titles.Insert(0, node.Link.Title);
            return string.Join(", ", titles);
        }
    }

    /// <summary>Zbiera ruchy ze wszystkich klocków. Czyta pliki, więc wołaj poza wątkiem okna.</summary>
    /// <param name="library">Spis z plikami projektu.</param>
    public static IReadOnlyList<MapObjectMotion> Read(IResourceLibrary library, MapObjectDesign design) =>
    [
        .. MapObjectSlot.For(design.Type).Where(slot => slot.Type is "AnimSet" or "Model" or "Effect")
            .SelectMany(slot => BranchNode.Read(library, design, slot).All)
            .Where(node => node.Link.Type == Clip && (node.Link.IsInline || node.Link.File is not null))
            .Select(node => new MapObjectMotion(node, FindObstacle(node, design.Type))),
    ];

    private static string FindObstacle(BranchNode node, MapObjectType type) => node.Parent switch
    {
        // Obiekt powtarza jeden ruch z zestawu. H5-Render: docs/pseudocode/adventure-scene.md §2, VA 004B6400 i docs/pseudocode/adventure-owned.md, VA 00451F30
        { Link.Type: "AnimSet" } => IsIdle(node, type) ? "" : "obiekt na mapie powtarza tylko ruch idle00",
        // Model w efekcie ma własny odtwarzacz i gra ruch ze swojego pola. H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B766D0
        { Link.Type: "ModelInstance" } instance => HasSkeleton(instance) ? FindEffectObstacle(instance.Parent, type) : "model w efekcie nie ma szkieletu",
        // Ruch obiektu pochodzi tylko z zestawu, a modelu w efekcie tylko z pola SkelAnim. Listy w modelu i w szkielecie nie czyta żadne z tych miejsc.
        // H5-Render: docs/pseudocode/adventure-scene.md §2, VA 00CE1160, i docs/pseudocode/render.md §5, VA 008BB9C0
        _ => node.Slot.Type == "Model" ? "gra bierze ruch obiektu z klocka Animacje" : "model w efekcie bierze ruch z pola SkelAnim",
    };

    private static string FindEffectObstacle(BranchNode? effect, MapObjectType type) => effect switch
    {
        null or { Parent: null } => "", // Efekt obiektu gra cały czas.
        // Efekt ruchu gra razem z tym ruchem. H5-Render: docs/pseudocode/attachments.md §5, VA 00B1A260
        { Parent: { Link.Type: Clip, Parent.Link.Type: "AnimSet" } motion } => IsIdle(motion, type) ? "" : "gra tylko razem ze swoim ruchem z zestawu",
        // Dla modelu w efekcie gra bierze z ruchu same kości. H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B766D0
        _ => "efektu ruchu, który sam jest w efekcie, gra nie odtwarza",
    };

    private static bool IsIdle(BranchNode node, MapObjectType type) => node.Link.Title.EndsWith(" idle00", StringComparison.OrdinalIgnoreCase)
        || type.HasOwner && node.Link.Title.EndsWith(" idle01", StringComparison.OrdinalIgnoreCase);

    private static bool HasSkeleton(BranchNode instance) => instance.Links.FirstOrDefault(link => link.Link.Type == "Model")?.Links
        .Any(link => link.Link.Type == "Skeleton" && (link.Link.IsInline || link.Link.File is not null)) == true;
}

/// <summary>Ruch, który pasuje do modelu obiektu, ale gra nie weźmie go stamtąd, gdzie jest teraz.</summary>
/// <param name="Place">Gdzie jest, na przykład „w efekcie Partner5”.</param>
/// <param name="IsInModel">Jest w samym modelu, więc pokazuje go podgląd.</param>
public sealed record SpareMotion(ResourceFile Clip, string Place, bool IsInModel);
