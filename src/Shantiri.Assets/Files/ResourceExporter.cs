using Shantiri.Core;

namespace Shantiri.Assets.Files;

/// <summary>Zapisuje na dysku kopie plików gry, rozpakowane i z ich datami.</summary>
internal static class ResourceExporter
{
    /// <summary>Nie nadpisuje niczego: gdy taki folder już jest, tworzy obok następny.</summary>
    /// <param name="files">Pliki z folderu <paramref name="folder"/> i jego podfolderów, każdy z wersją do zapisania.</param>
    public static CopySummary SaveFolder(ResourceLibrary library, IReadOnlyList<(ResourceFile File, ResourceVersion Version)> files, string folder, string target,
        IProgress<int>? progress, CancellationToken cancellation)
    {
        var name = folder.Length == 0 ? "Zasoby gry" : folder[(folder.LastIndexOf('/') + 1)..];
        var root = FindFree(Path.Combine(Path.GetFullPath(target), name));
        Directory.CreateDirectory(root);
        var (saved, problems) = (0, new List<string>());
        foreach (var (file, version) in files)
        {
            if (cancellation.IsCancellationRequested)
                break;
            try
            {
                // Archiwum może mieć w nazwie "..", a wtedy kopia trafiłaby poza wybrany folder.
                var path = Path.GetFullPath(Path.Combine(root, folder.Length == 0 ? file.Path : file.Path[(folder.Length + 1)..]));
                if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Ścieżka prowadzi poza wybrany folder.");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                SaveFile(library, file, version, path, FileMode.CreateNew);
                saved++;
                progress?.Report(saved);
            }
            catch (Exception e) when (e is InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException || e is IOException && !IsDiskFull(e))
            {
                problems.Add($"{file.Path}: {e.Message}");
            }
        }
        return new(root, saved, files.Count, problems);
    }

    public static void SaveFile(ResourceLibrary library, ResourceFile file, ResourceVersion version, string path, FileMode mode)
    {
        // Uszkodzony wpis ma się ujawnić, zanim powstanie plik.
        using (var from = library.Open(file, version))
        using (var to = new FileStream(path, mode, FileAccess.Write))
            from.CopyTo(to);
        // Po dacie gra wybiera wersję pliku, więc kopia zachowuje ją dla moda.
        if (version.Modified is { } modified)
            File.SetLastWriteTime(path, modified);
    }

    // ERROR_DISK_FULL i ERROR_HANDLE_DISK_FULL: następne pliki też się nie zmieszczą.
    private static bool IsDiskFull(Exception e) => (e.HResult & 0xFFFF) is 0x70 or 0x27;

    private static string FindFree(string path)
    {
        var free = path;
        for (var number = 2; Path.Exists(free); number++)
            free = $"{path} ({number})";
        return free;
    }
}
