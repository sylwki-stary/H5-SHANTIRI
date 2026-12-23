using System.Collections.Concurrent;
using Shantiri.Core;

namespace Shantiri.Assets.Database;

/// <summary>Typy wszystkich plików XDB i odwołania między plikami, w obie strony.</summary>
internal sealed class LinkIndex
{
    private readonly ConcurrentDictionary<string, string> _types = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string[]> _missing = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _users = new(StringComparer.OrdinalIgnoreCase);

    private LinkIndex()
    {
    }

    public string? GetObjectType(ResourceFile file) => _types.GetValueOrDefault(file.Path);

    /// <summary>Ścieżki w kolejności alfabetycznej.</summary>
    public IReadOnlyList<string> GetUsers(ResourceFile file) => _users.TryGetValue(file.Path, out var users) ? users : [];

    public IReadOnlyList<string> GetMissing(ResourceFile file) => _missing.GetValueOrDefault(file.Path) ?? [];

    public static LinkIndex Create(IResourceLibrary library, CancellationToken cancellation)
    {
        var index = new LinkIndex();
        var files = library.Files.Where(file => file.Extension == ".xdb").ToArray();
        var targets = new string[files.Length][];
        // Jeden rdzeń zostaje dla okna.
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        Parallel.For(0, files.Length, options, i => targets[i] = index.ReadFile(library, files[i]));

        for (var i = 0; i < files.Length; i++)
            foreach (var target in targets[i])
            {
                if (!index._users.TryGetValue(target, out var users))
                    index._users.Add(target, users = []);
                users.Add(files[i].Path);
            }
        return index;
    }

    /// <summary>Zapamiętuje typ i braki pliku, a zwraca ścieżki plików, do których się odwołuje.</summary>
    private string[] ReadFile(IResourceLibrary library, ResourceFile file)
    {
        ResourceObject root;
        try
        {
            root = library.ReadObject(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return []; // Przyczynę zobaczy ten, kto otworzy plik.
        }

        _types[file.Path] = string.Intern(root.Type);
        var links = new List<ResourceLink>();
        Collect(root.Fields, links);
        if (links.Exists(link => link.IsMissing))
            _missing[file.Path] = Distinct(links.Where(link => link.IsMissing));
        return Distinct(links.Where(link => link.File is not null && link.File != file));
    }

    private static string[] Distinct(IEnumerable<ResourceLink> links) =>
        [.. links.Select(link => link.Path).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static void Collect(IReadOnlyList<ResourceField> fields, List<ResourceLink> links)
    {
        foreach (var field in fields)
        {
            if (field.Link is not null)
                links.Add(field.Link);
            Collect(field.Object?.Fields ?? field.Fields, links);
        }
    }
}
