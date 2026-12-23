using Shantiri.Core;

namespace Shantiri.Assets.Files;

/// <summary>Składa jeden spis plików z archiwów gry, modów i plików luzem, według reguł silnika.</summary>
public sealed class GameFileReader : IResourceReader
{
    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0 };

    // Głębokość ogranicza zapętlone dowiązania katalogów.
    private static readonly EnumerationOptions AllLevels = new()
    {
        RecurseSubdirectories = true, MaxRecursionDepth = 64, AttributesToSkip = 0, IgnoreInaccessible = true,
    };

    // H5-Render: docs/pseudocode/files.md, VA 00C8BD00 i 009E0560: najpierw data\*.pak, potem maski gracza w tej kolejności.
    private static readonly (string Directory, string Extension, ResourceSourceKind Kind)[] Masks =
    [
        ("data", ".pak", ResourceSourceKind.Archive),
        ("Maps", ".h5m", ResourceSourceKind.Extra),
        ("DuelPresets", ".h5p", ResourceSourceKind.Extra),
        ("UserCampaigns", ".h5c", ResourceSourceKind.Extra),
        ("UserMODs", ".h5u", ResourceSourceKind.Extra),
        ("UserMODs", ".zip", ResourceSourceKind.Extra),
    ];

    public IResourceLibrary Load(GameFolder game, CancellationToken cancellation)
    {
        var sources = new List<ResourceSource>();
        var problems = new List<string>();
        var versions = new Dictionary<string, List<ResourceVersion>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (directory, extension, kind) in Masks)
            foreach (var archive in FindArchives(game.Path, directory, extension))
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    var entries = ZipArchiveReader.ReadEntries(archive.FullName);
                    var source = new ResourceSource(archive.Name, archive.FullName, kind);
                    sources.Add(source);
                    foreach (var entry in entries)
                        // Gra pomija katalogi i puste pliki, a rozmiar czyta jako liczbę ze znakiem (VA 009DF790).
                        if (!entry.IsDirectory && (int)entry.Size > 0)
                            Add(versions, entry.Name.Replace('\\', '/'), new(source, entry.DosTime, entry.Size, entry.LocalHeader));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    problems.Add($"Pominięto {archive.Name}: {e.Message}");
                }
            }

        foreach (var data in new DirectoryInfo(game.Path).EnumerateDirectories("data", AnyCase))
            AddLooseFiles(data, sources, versions, cancellation);

        return new ResourceLibrary(sources, problems, versions.Select(file => CreateFile(file.Key, file.Value)));
    }

    // Kolejność ma znaczenie tylko przy równych datach. Gra bierze ją z systemu plików, a NTFS podaje nazwy alfabetycznie.
    private static IEnumerable<FileInfo> FindArchives(string root, string directory, string extension) =>
        new DirectoryInfo(root).EnumerateDirectories(directory, AnyCase)
            .SelectMany(found => found.EnumerateFiles("*", AnyCase))
            .Where(file => file.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase);

    // H5-Render: docs/pseudocode/files.md, VA 009DFD20: plik luzem wygrywa tylko z nowszą datą. Dlatego dodajemy go na końcu.
    // Założenie: samych archiwów PAK z katalogu data nie pokazujemy jako zasobów, choć gra mogłaby je tak otworzyć.
    private static void AddLooseFiles(
        DirectoryInfo data, List<ResourceSource> sources, Dictionary<string, List<ResourceVersion>> versions, CancellationToken cancellation)
    {
        var source = new ResourceSource("Pliki luzem w data", data.FullName, ResourceSourceKind.LooseFiles);
        var any = false;
        foreach (var file in data.EnumerateFiles("*", AllLevels))
        {
            cancellation.ThrowIfCancellationRequested();
            var path = Path.GetRelativePath(data.FullName, file.FullName).Replace('\\', '/');
            if (!path.Contains('/') && file.Extension.Equals(".pak", StringComparison.OrdinalIgnoreCase))
                continue;
            Add(versions, path, new(source, ToDosTime(file.LastWriteTime), file.Length));
            any = true;
        }
        if (any)
            sources.Add(source);
    }

    private static void Add(Dictionary<string, List<ResourceVersion>> versions, string path, ResourceVersion version)
    {
        if (versions.TryGetValue(path, out var known))
            known.Add(version);
        else
            versions.Add(path, [version]);
    }

    // H5-Render: docs/pseudocode/files.md, VA 009DEF50. Różne rangi rozstrzygają tylko wtedy, gdy żadna nie jest równa -1.
    // Archiwa PAK mają rangę 0, a cała reszta -1, więc zawsze decyduje nowsza data. Przy remisie zostaje wersja wczytana wcześniej,
    // co zapewnia stabilne sortowanie.
    private static ResourceFile CreateFile(string path, List<ResourceVersion> versions) =>
        new(path, ResourceKinds.FromPath(path), versions.Count == 1 ? versions : [.. versions.OrderByDescending(version => version.DosTime)]);

    // Założenie: badania podają czas lokalny z dokładnością do 2 s, ale nie kierunek zaokrąglenia. Przyjmujemy w dół.
    internal static uint ToDosTime(DateTime local) => local.Year is < 1980 or > 2107
        ? 0
        : (uint)((local.Year - 1980) << 25 | local.Month << 21 | local.Day << 16 | local.Hour << 11 | local.Minute << 5 | local.Second / 2);
}
