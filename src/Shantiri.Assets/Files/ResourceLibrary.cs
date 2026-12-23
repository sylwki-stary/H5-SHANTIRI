using Shantiri.Core;

namespace Shantiri.Assets.Files;

internal sealed class ResourceLibrary : IResourceLibrary
{
    private readonly ResourceFile[] _files;
    private readonly Dictionary<string, string[]> _allFolders;
    private readonly Dictionary<ResourceSource, Dictionary<string, string[]>> _foldersBySource;

    public ResourceLibrary(IReadOnlyList<ResourceSource> sources, IReadOnlyList<string> problems, IEnumerable<ResourceFile> files)
    {
        Sources = sources;
        Problems = problems;
        _files = [.. files.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)];
        _allFolders = IndexFolders(_files.Select(file => file.Folder));
        _foldersBySource = _files
            .SelectMany(file => file.Versions.Select(version => (version.Source, file.Folder)))
            .GroupBy(entry => entry.Source, entry => entry.Folder)
            .ToDictionary(group => group.Key, IndexFolders);
    }

    public IReadOnlyList<ResourceSource> Sources { get; }
    public IReadOnlyList<ResourceFile> Files => _files;
    public IReadOnlyList<string> Problems { get; }

    public IReadOnlyList<string> GetFolders(ResourceSource? source, string folder)
    {
        var index = source is null ? _allFolders : _foldersBySource.GetValueOrDefault(source);
        return index?.GetValueOrDefault(folder) ?? [];
    }

    public ResourceResult Find(ResourceQuery query, CancellationToken cancellation = default)
    {
        var files = new List<ResourceFile>();
        var kinds = new Dictionary<ResourceKind, int>();
        var extensions = new Dictionary<string, int>();
        var winners = new Dictionary<ResourceSource, int>();
        var sizes = new Dictionary<ResourceSize, int>();
        var words = query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var searched = 0;

        foreach (var file in _files)
        {
            cancellation.ThrowIfCancellationRequested();
            if (query.Source is { } source && !file.Versions.Any(version => version.Source == source))
                continue;
            if (!query.WholeSource && !IsInside(file.Folder, query.Folder))
                continue;
            searched++;
            if (query.ManyVersions && file.Versions.Count < 2)
                continue;
            if (!words.All(word => file.Path.Contains(word, StringComparison.OrdinalIgnoreCase)))
                continue;

            var size = ResourceQuery.SizeOf(file.Winner.Size);
            var kindFits = query.Kind is null || query.Kind == file.Kind;
            var extensionFits = query.Extension is null || query.Extension == file.Extension;
            var winnerFits = query.Winner is null || query.Winner == file.Winner.Source;
            var sizeFits = query.Size is null || query.Size == size;

            // Przy każdym filtrze liczymy pliki, które przeszły pozostałe. Dzięki temu widać, co da jego zmiana.
            if (extensionFits && winnerFits && sizeFits)
                Count(kinds, file.Kind);
            if (kindFits && winnerFits && sizeFits)
                Count(extensions, file.Extension);
            if (kindFits && extensionFits && sizeFits)
                Count(winners, file.Winner.Source);
            if (kindFits && extensionFits && winnerFits)
                Count(sizes, size);

            if (kindFits && extensionFits && winnerFits && sizeFits
                && (query.IsSearch || file.Folder.Equals(query.Folder, StringComparison.OrdinalIgnoreCase)))
                files.Add(file);
        }

        var folders = query.IsSearch ? [] : GetFolders(query.Source, query.Folder);
        return new(folders, Sort(files, query), searched, kinds, extensions, winners, sizes);
    }

    public Stream Open(ResourceFile file, ResourceVersion version) => version.Source.Kind == ResourceSourceKind.LooseFiles
        ? File.OpenRead(Path.Combine(version.Source.Path, file.Path))
        : ZipArchiveReader.Open(version.Source.Path, version.Position);

    private static bool IsInside(string folder, string parent) =>
        parent.Length == 0
        || (folder.StartsWith(parent, StringComparison.OrdinalIgnoreCase) && (folder.Length == parent.Length || folder[parent.Length] == '/'));

    private static void Count<T>(Dictionary<T, int> counts, T value) where T : notnull =>
        counts[value] = counts.GetValueOrDefault(value) + 1;

    private static IReadOnlyList<ResourceFile> Sort(List<ResourceFile> files, ResourceQuery query)
    {
        IOrderedEnumerable<ResourceFile> By<T>(Func<ResourceFile, T> key, IComparer<T>? comparer = null) =>
            query.Descending ? files.OrderByDescending(key, comparer) : files.OrderBy(key, comparer);

        var sorted = query.Order switch
        {
            ResourceOrder.Kind => By(file => file.Kind),
            ResourceOrder.Source => By(file => file.Winner.Source.Name, StringComparer.OrdinalIgnoreCase),
            ResourceOrder.Versions => By(file => file.Versions.Count),
            ResourceOrder.Size => By(file => file.Winner.Size),
            _ => By(file => file.Name, StringComparer.OrdinalIgnoreCase),
        };
        return query.Order == ResourceOrder.Name ? [.. sorted] : [.. sorted.ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Dla każdego folderu zbiera nazwy jego podfolderów, także tych, w których nie ma bezpośrednio plików.</summary>
    private static Dictionary<string, string[]> IndexFolders(IEnumerable<string> folders)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in folders)
            for (var folder = start; folder.Length > 0 && known.Add(folder);)
            {
                var slash = folder.LastIndexOf('/');
                var parent = slash < 0 ? "" : folder[..slash];
                if (!children.TryGetValue(parent, out var names))
                    children.Add(parent, names = []);
                names.Add(folder[(slash + 1)..]);
                folder = parent;
            }
        return children.ToDictionary(
            entry => entry.Key, entry => entry.Value.Order(StringComparer.OrdinalIgnoreCase).ToArray(), StringComparer.OrdinalIgnoreCase);
    }
}
