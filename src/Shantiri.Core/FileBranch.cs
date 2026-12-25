namespace Shantiri.Core;

/// <summary>Jedno miejsce w gałęzi klocka: odnośnik i wszystko, do czego dalej prowadzi.</summary>
public sealed class BranchNode
{
    /// <summary>Drzewo jest do oglądania, więc przy ogromnych zestawach animacji kończy się w tym miejscu. Kopii i zapisu to nie dotyczy.</summary>
    private const int MaxNodes = 4000;

    private BranchNode(MapObjectSlot slot, BranchNode? parent, ResourceFile? owner, FileLink link) => (Slot, Parent, Owner, Link) = (slot, parent, owner, link);

    public MapObjectSlot Slot { get; }
    public BranchNode? Parent { get; }

    /// <summary>Plik, w którym jest ten odnośnik. Null, gdy jest to plik Shared.</summary>
    public ResourceFile? Owner { get; }
    public FileLink Link { get; }
    public IReadOnlyList<BranchNode> Links { get; private set; } = [];

    /// <summary>Miejsce jest zapisane w środku pliku Shared, a tam program podmienia tylko całe klocki.</summary>
    public bool IsFixed { get; private init; }

    /// <summary>Dlaczego nie widać dalszych odnośników. Puste, gdy widać wszystkie.</summary>
    public string Problem { get; private set; } = "";

    /// <summary>Znacznik miejsca, ten sam po ponownym odczycie gałęzi.</summary>
    public string Id => Parent is null ? Slot.Field : $"{Parent.Id}>{Link.Place}";

    public bool CanChange => !IsFixed && Link.Type is not null;

    public IEnumerable<BranchNode> All => Links.SelectMany(node => node.All).Prepend(this);

    /// <summary>Czyta gałąź jednego klocka aż do końca. Działa długo, więc wołaj poza wątkiem okna.</summary>
    /// <param name="library">Spis z plikami projektu.</param>
    public static BranchNode Read(IResourceLibrary library, MapObjectDesign design, MapObjectSlot slot)
    {
        var known = new Dictionary<string, IReadOnlyList<FileLink>>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        var field = design.Current.Find(slot.Field);
        if (field?.Object is not null)
        {
            // Obiekt w środku pliku Shared. Klocek podmienia się w całości, a pliki, które wskazuje ten obiekt, są już zwykłe.
            var links = ReadFile(design.File, out var problem);
            var inline = links.FirstOrDefault(link => link.Field == slot.Field) ?? new("", slot.Field, slot.Title, slot.Type) { IsInline = true };
            var root = new BranchNode(slot, null, null, inline with { Title = slot.Title, Type = slot.Type }) { Problem = problem };
            Fill(root, inline.Links, design.File, isFixed: true);
            return root;
        }
        var path = field?.Link?.Path ?? "";
        var top = new BranchNode(slot, null, null, new("", slot.Field, slot.Title, slot.Type) { Path = path, File = path.Length == 0 ? null : library.GetFile(path) });
        Follow(top);
        return top;

        void Fill(BranchNode node, IReadOnlyList<FileLink> links, ResourceFile owner, bool isFixed)
        {
            var nodes = new List<BranchNode>();
            foreach (var link in links)
            {
                if (++count > MaxNodes)
                {
                    node.Problem = "Dalszych odnośników drzewo nie pokazuje, bo jest ich za dużo.";
                    break;
                }
                var child = new BranchNode(node.Slot, node, owner, link) { IsFixed = isFixed };
                nodes.Add(child);
                if (link.IsInline)
                    Fill(child, link.Links, owner, isFixed);
                else
                    Follow(child);
            }
            node.Links = nodes;
        }

        void Follow(BranchNode node)
        {
            if (node.Link.File is not { Extension: ".xdb" } file)
                return;
            for (var above = node.Parent; above is not null; above = above.Parent)
                if (above.Link.File == file)
                {
                    node.Problem = "Ten plik jest już wyżej w tej gałęzi.";
                    return;
                }
            var links = ReadFile(file, out var problem);
            node.Problem = problem;
            Fill(node, links, file, isFixed: false);
        }

        IReadOnlyList<FileLink> ReadFile(ResourceFile file, out string problem)
        {
            problem = "";
            if (known.TryGetValue(file.Path, out var links))
                return links;
            try
            {
                return known[file.Path] = library.ReadLinks(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problem = $"Nie da się odczytać tego pliku. {e.Message}";
                return [];
            }
        }
    }

    /// <summary>Wszystkie pliki, do których prowadzą te klocki, razem z plikami, których brakuje.</summary>
    public static IReadOnlySet<string> FindFiles(IResourceLibrary library, MapObjectDesign design, IEnumerable<MapObjectSlot> slots)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<FileLink>? inside = null;
        foreach (var slot in slots)
            if (design.Current.Find(slot.Field) is { } field)
                if (field.Object is not null)
                    Follow((inside ??= TryRead(design.File)).Where(link => link.Field == slot.Field));
                else if (field.Link is { } link)
                    Visit(link.Path);
        return found;

        void Follow(IEnumerable<FileLink> links)
        {
            foreach (var link in links)
                if (link.IsInline)
                    Follow(link.Links);
                else if (link.Path.Length > 0)
                    Visit(link.Path);
        }

        void Visit(string path)
        {
            if (found.Add(path) && library.GetFile(path) is { Extension: ".xdb" } file)
                Follow(TryRead(file));
        }

        IReadOnlyList<FileLink> TryRead(ResourceFile file)
        {
            try
            {
                return library.ReadLinks(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return []; // Przyczynę widać w drzewie.
            }
        }
    }
}
