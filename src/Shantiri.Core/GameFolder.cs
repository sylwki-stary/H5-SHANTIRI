namespace Shantiri.Core;

/// <summary>Wynik sprawdzenia folderu gry. Sprawdzenie tylko listuje pliki i niczego w folderze nie zmienia.</summary>
/// <param name="Archives">Nazwy archiwów PAK z katalogu data.</param>
/// <param name="Problem">Powód, dla którego folderu nie można użyć, albo null.</param>
public sealed record GameFolder(string Path, IReadOnlyList<string> Archives, string? Problem)
{
    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive };

    public bool IsReady => Problem is null;

    // H5-Render: docs/engine/02-files.md, tabela rang: gra montuje archiwa data\*.pak.
    public static GameFolder Check(string path)
    {
        try
        {
            if (!Directory.Exists(path))
                return new(path, [], "Folder nie istnieje albo dysk jest niedostępny.");

            var data = Directory.EnumerateDirectories(path, "data", AnyCase).FirstOrDefault();
            if (data is null)
                return new(path, [], "W tym folderze nie ma katalogu data. Wskaż główny folder Heroes V.");

            string[] archives = [.. Directory.EnumerateFiles(data, "*.pak", AnyCase)
                .Select(file => System.IO.Path.GetFileName(file))
                .Order(StringComparer.OrdinalIgnoreCase)];
            return new(path, archives, archives.Length == 0 ? "W katalogu data nie ma archiwów PAK." : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(path, [], $"Nie można odczytać folderu: {e.Message}");
        }
    }
}
