using Shantiri.Assets.Database;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>
/// Przenosi zmienione pliki pod nowe ścieżki, żeby inne obiekty zostały przy starych. Obiekt zostaje na miejscu, a wszystko po drodze do zmiany
/// dostaje kopię. Dla nowego obiektu kopię dostaje także on sam.
/// </summary>
internal sealed class ModelMover
{
    private readonly Dictionary<string, byte[]> _files;
    private readonly Dictionary<string, string> _moves = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Po przeniesieniu: z dawnej ścieżki na nową. Są tu też pliki, które zostały na miejscu, ale mają nową zawartość.</summary>
    public IReadOnlyDictionary<string, string> Moves => _moves;

    private readonly Dictionary<string, HashSet<string>> _links;
    private readonly string _root;

    /// <param name="original">Wszystkie pliki modelu z gry.</param>
    /// <param name="changed">Zmienione i nowe pliki.</param>
    public ModelMover(IReadOnlyDictionary<string, byte[]> original, IReadOnlyDictionary<string, byte[]> changed, string root)
    {
        _root = root;
        _files = new(original, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, content) in changed)
            _files[path] = content;
        _links = _files.Keys.Where(IsXdb).ToDictionary(path => path, path => FindLinks(path).Select(link => link.Target).ToHashSet(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
        Changed = [.. changed.Keys];
    }

    private string[] Changed { get; }

    /// <summary>Pliki, do których nie prowadzi żadna droga od obiektu, na przykład animacje postaci, gdy zmienia się sam jej model.</summary>
    public IReadOnlyList<string> Unreachable { get; private set; } = [];

    /// <param name="folder">Folder na kopie.</param>
    /// <param name="newRoot">Ścieżka nowego obiektu albo null, gdy obiekt zostaje na miejscu.</param>
    /// <param name="own">Pliki, których już teraz używa tylko ten obiekt. Zostają na miejscu, chyba że powstaje nowy.</param>
    /// <param name="taken">Ścieżki w folderze, których kopie nie mogą zająć.</param>
    /// <param name="kept">Pliki, które mają zostać pod swoimi ścieżkami także po zmianie, czyli dla wszystkich obiektów.</param>
    public IReadOnlyDictionary<string, byte[]> Move(string folder, string? newRoot, IReadOnlySet<string> own, IEnumerable<string>? taken = null, IReadOnlySet<string>? kept = null)
    {
        var reachable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Reach(_root);
        Unreachable = [.. Changed.Where(path => !reachable.Contains(path))];

        var moved = Changed.Where(path => reachable.Contains(path) && !IsKept(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (newRoot is not null)
            moved.Add(_root);
        // Plik, który wskazuje na przeniesiony, sam też się zmienia, więc i on musi dostać kopię.
        while (_links.Where(file => reachable.Contains(file.Key) && !moved.Contains(file.Key) && file.Key != _root && file.Value.Overlaps(moved)).Select(file => file.Key).ToArray() is { Length: > 0 } next)
            moved.UnionWith(next);
        if (newRoot is null)
            moved.Remove(_root);

        var used = new HashSet<string>(taken ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var path in moved.Order(StringComparer.OrdinalIgnoreCase))
            _moves[path] = path.Equals(_root, StringComparison.OrdinalIgnoreCase) ? newRoot! : IsKept(path) || newRoot is null && own.Contains(path) ? path : FindPath(path, folder, used);
        foreach (var path in Changed.Where(path => reachable.Contains(path) && IsKept(path)))
            _moves[path] = path;
        var written = Changed.Concat(moved).Append(_root).Distinct(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in written)
            if (_files.TryGetValue(path, out var content) && (path != _root || _moves.ContainsKey(path) || Changed.Contains(path, StringComparer.OrdinalIgnoreCase) || _links[path].Overlaps(moved)))
                result[_moves.GetValueOrDefault(path, path)] = IsXdb(path) ? Redirect(path, content) : content;
        return result;

        bool IsKept(string path) => kept?.Contains(path) == true;

        void Reach(string path)
        {
            if (!_files.ContainsKey(path) || !reachable.Add(path))
                return;
            foreach (var target in _links.GetValueOrDefault(path) ?? [])
                Reach(target);
        }
    }

    private static string FindPath(string path, string folder, HashSet<string> used)
    {
        var parts = path.Split('/');
        // W katalogu bin nazwą pliku jest identyfikator.
        if (parts is ["bin" or "Bin", var kind, _])
            return $"bin/{kind}/{ModelEdits.CreateId($"{folder}|{path}")}";
        var name = ModelEdits.Clean(parts[^1]);
        var end = name.IndexOf('.') is > 0 and var dot ? dot : name.Length;
        for (var number = 1; ; number++)
            if (used.Add($"{folder}/{name[..end]}{(number == 1 ? "" : $"_{number}")}{name[end..]}"))
                return $"{folder}/{name[..end]}{(number == 1 ? "" : $"_{number}")}{name[end..]}";
    }

    private byte[] Redirect(string path, byte[] content)
    {
        var text = new XdbText(CreateFile(path), content);
        foreach (var (node, parent, target, fragment) in FindLinks(text))
            if (_moves.TryGetValue(target, out var place) && !place.Equals(target, StringComparison.OrdinalIgnoreCase))
                if (node.Href is { Length: > 0 })
                    text.SetHref(node, $"/{place}{fragment}");
                else
                    text.SetChild(parent, node, $"<{node.Name}>{place[(place.LastIndexOf('/') + 1)..]}</{node.Name}>");
        var isMoved = _moves.TryGetValue(path, out var newPath) && Folder(newPath) != Folder(path);
        return text.Write(keepsFolder: !isMoved);
    }

    private IEnumerable<(XmlNode Node, XmlNode Parent, string Target, string Fragment)> FindLinks(string path) => FindLinks(new XdbText(CreateFile(path), _files[path]));

    private IEnumerable<(XmlNode Node, XmlNode Parent, string Target, string Fragment)> FindLinks(XdbText text)
    {
        return Visit(text.Root);

        IEnumerable<(XmlNode, XmlNode, string, string)> Visit(XmlNode parent)
        {
            foreach (var node in parent.Children)
            {
                if (node.Href is { Length: > 0 } href && !ObjectReader.IsSourcePath(node.Name) && ObjectReader.GetInlineType(node) is null)
                {
                    var (target, _, fragment) = text.Split(href);
                    if (target.Length > 0)
                        yield return (node, parent, target, fragment);
                }
                else if (node.Name == "uid" && Guid.TryParse(node.Text.Trim(), out var id) && _files.Keys.FirstOrDefault(path => IsBinary(path, id)) is { } binary)
                    yield return (node, parent, binary, "");
                foreach (var found in Visit(node))
                    yield return found;
            }
        }
    }

    private static bool IsBinary(string path, Guid id) => path.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/" + id.ToString("D"), StringComparison.OrdinalIgnoreCase);

    private static bool IsXdb(string path) => path.EndsWith(".xdb", StringComparison.OrdinalIgnoreCase);

    private static string Folder(string path) => path[..Math.Max(0, path.LastIndexOf('/'))];

    private static ResourceFile CreateFile(string path) => new(path, ResourceKind.Other, []);
}
