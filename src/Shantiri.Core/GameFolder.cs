namespace Shantiri.Core;

/// <param name="Size">Rozmiar w bajtach.</param>
public sealed record GameFile(string Name, long Size);

/// <summary>Wynik sprawdzenia folderu gry. Sprawdzenie tylko listuje pliki: nie otwiera ich i niczego nie zmienia.</summary>
/// <param name="Archives">Archiwa PAK z katalogu data.</param>
/// <param name="Mods">Mody z katalogu UserMODs.</param>
/// <param name="Maps">Mapy z katalogu Maps, bez podkatalogów.</param>
/// <param name="Problem">Powód, dla którego folderu nie można użyć, albo null.</param>
public sealed record GameFolder(
    string Path, IReadOnlyList<GameFile> Archives, IReadOnlyList<GameFile> Mods, IReadOnlyList<GameFile> Maps, string? Problem)
{
    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive };

    public bool IsReady => Problem is null;

    // H5-Render: docs/engine/02-files.md, tabela rang: gra montuje data\*.pak, Maps/*.h5m, UserMODs/*.h5u i UserMODs/*.zip.
    public static GameFolder Check(string path)
    {
        try
        {
            if (!Directory.Exists(path))
                return Unusable(path, "Folder nie istnieje albo dysk jest niedostępny.");
            if (!Directory.EnumerateDirectories(path, "data", AnyCase).Any())
                return Unusable(path, "W tym folderze nie ma katalogu data. Wskaż główny folder Heroes V.");

            var archives = List(path, "data", ".pak");
            return archives.Count == 0
                ? Unusable(path, "W katalogu data nie ma archiwów PAK.")
                : new(path, archives, List(path, "UserMODs", ".h5u", ".zip"), List(path, "Maps", ".h5m"), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Unusable(path, $"Nie można odczytać folderu: {e.Message}");
        }
    }

    /// <summary>Czy ta ścieżka jest w folderze gry. Program zapisuje tam tylko mody z projektanta.</summary>
    public bool Contains(string path)
    {
        static string Clean(string path) => System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path)) + System.IO.Path.DirectorySeparatorChar;
        return Clean(path).StartsWith(Clean(Path), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Plik moda o tej nazwie w folderze gry albo null, gdy nazwa nie nadaje się na nazwę pliku.</summary>
    // H5-Render: docs/engine/02-files.md, tabela rang: gra czyta UserMODs/*.h5u.
    public string? FindModPath(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name[^1] == '.' || name.Any(c => c < ' ' || "<>:\"/\\|?*".Contains(c)))
            return null;
        var folder = new DirectoryInfo(Path).EnumerateDirectories("UserMODs", AnyCase).FirstOrDefault()?.FullName ?? System.IO.Path.Combine(Path, "UserMODs");
        return System.IO.Path.Combine(folder, name.EndsWith(".h5u", StringComparison.OrdinalIgnoreCase) ? name : name + ".h5u");
    }

    private static GameFolder Unusable(string path, string problem) => new(path, [], [], [], problem);

    private static IReadOnlyList<GameFile> List(string root, string directory, params string[] extensions) =>
    [
        .. new DirectoryInfo(root).EnumerateDirectories(directory, AnyCase)
            .SelectMany(found => found.EnumerateFiles())
            .Where(file => extensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
            .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .Select(file => new GameFile(file.Name, file.Length)),
    ];
}
