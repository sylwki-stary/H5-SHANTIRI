using System.Text.Json;

namespace Shantiri.Core;

/// <summary>
/// Folder jednego projektu na dysku. Leżą w nim lokalne kopie plików gry i pliki zmienione w projekcie, pod tymi samymi ścieżkami co w grze, więc
/// można je otwierać w innych programach. Metody czytają i zapisują pliki, więc wołaj je poza wątkiem okna. Naraz działa jedna.
/// </summary>
public sealed class ProjectFolder(string folder)
{
    /// <summary>Tu trafiają zmienione pliki, których obiekt przestał używać. Program ich dalej nie czyta.</summary>
    public const string UnusedFolder = "_nieuzywane";

    // Program graficzny trzyma obok swoje pliki robocze, a do gry trafiają tylko te.
    private static readonly string[] Extensions = [".xdb", ".dds", ".tga", ".txt", ".lua", ".wav", ".ogg", ".mp3"];

    // Spis kopii bez zmian. Bez niego po aktualizacji moda stara kopia wyglądałaby jak zmiana użytkownika.
    private const string ListFile = "kopie.json";

    private readonly Lock _lock = new();
    private string _path = folder;

    // Zawartość pamięta tylko dla plików zmienionych w projekcie. Pozostałe są takie same jak w grze.
    private readonly Dictionary<string, (DateTime Time, long Size, byte[]? Content)> _known = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, Stamp> _listed = new(StringComparer.OrdinalIgnoreCase);
    private IResourceLibrary? _game;

    private sealed record Stamp(DateTime Time, long Size);

    public string Path => _path;

    /// <summary>Pliki, które mają teraz kopię w folderze, także te bez zmian.</summary>
    public IReadOnlySet<string> Copies { get; private set; } = new HashSet<string>();

    /// <summary>Z nich te, które są inne niż w grze.</summary>
    public IReadOnlyDictionary<string, byte[]> Files { get; private set; } = new Dictionary<string, byte[]>();

    /// <summary>Odczytuje to, co od ostatniego razu zmieniło się na dysku.</summary>
    /// <returns>Nowe zawartości, a null przy plikach, które zniknęły albo są znów takie jak w grze.</returns>
    public IReadOnlyDictionary<string, byte[]?> Scan(IResourceLibrary game)
    {
        lock (_lock)
        {
            var isNewGame = _game != game;
            if (_game is null)
                ReadList();
            _game = game;
            var changes = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in FindFiles().ToArray())
            {
                var name = System.IO.Path.GetRelativePath(_path, file.FullName).Replace('\\', '/');
                found.Add(name);
                var isUntouched = _known.TryGetValue(name, out var known) && known.Time == file.LastWriteTimeUtc && known.Size == file.Length;
                if (isUntouched && (known.Content is not null || !isNewGame))
                    continue;
                var content = File.ReadAllBytes(file.FullName);
                var original = game.GetFile(name) is { } source ? game.ReadBytes(source) : null;
                var isSame = original.AsSpan().SequenceEqual(content) && original is not null;
                if (isUntouched && !isSame && original is not null)
                {
                    WriteFile(name, original, isChanged: false); // W grze jest już nowsza wersja, a tej kopii nikt nie zmieniał.
                    continue;
                }
                if (isSame ? known.Content is not null : known.Content is null || !known.Content.AsSpan().SequenceEqual(content))
                    changes[name] = isSame ? null : content;
                _known[name] = (file.LastWriteTimeUtc, file.Length, isSame ? null : content);
            }
            foreach (var gone in _known.Keys.Where(name => !found.Contains(name)).ToArray())
            {
                if (_known[gone].Content is not null)
                    changes[gone] = null;
                _known.Remove(gone);
            }
            Finish();
            return changes;
        }
    }

    /// <summary>
    /// Doprowadza folder do stanu projektu. Pliku, który od ostatniego odczytu zmienił inny program, nie rusza.
    /// </summary>
    /// <param name="files">Pliki zmienione w projekcie.</param>
    /// <param name="wanted">Pliki gry, które mają mieć kopię.</param>
    /// <param name="used">Wszystkie pliki, do których prowadzi obiekt. Kopie innych, o ile są bez zmian, znikają.</param>
    public void Write(IResourceLibrary game, IReadOnlyDictionary<string, byte[]> files, IEnumerable<string> wanted, IReadOnlySet<string> used)
    {
        lock (_lock)
        {
            foreach (var (name, content) in files)
                if (!_known.TryGetValue(name, out var known) || known.Content is null || !ReferenceEquals(known.Content, content) && !known.Content.AsSpan().SequenceEqual(content))
                    WriteFile(name, content, isChanged: true);
            foreach (var (name, known) in _known.ToArray())
                if (!files.ContainsKey(name) && (known.Content is not null || !used.Contains(name)))
                    if (used.Contains(name) && game.GetFile(name) is { } original)
                        WriteFile(name, game.ReadBytes(original), isChanged: false);
                    else
                        Remove(name);
            foreach (var name in wanted)
                if (!files.ContainsKey(name) && !_known.ContainsKey(name) && game.GetFile(name) is { } original)
                    WriteFile(name, game.ReadBytes(original), isChanged: false);
            Finish();
        }
    }

    /// <summary>Po zapisie do moda układa pliki tak, jak są w modzie. Zmienione pliki, których obiekt nie używa, odkłada na bok.</summary>
    public void Settle(MapObjectFiles saved)
    {
        lock (_lock)
        {
            foreach (var (name, known) in _known.ToArray())
                if (saved.Moves.TryGetValue(name, out var place))
                {
                    if (!place.Equals(name, StringComparison.OrdinalIgnoreCase))
                        Remove(name);
                }
                else if (known.Content is not null && IsUntouched(name, known))
                {
                    var target = Locate($"{UnusedFolder}/{name}");
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                    File.Move(Locate(name), target, overwrite: true);
                    _known.Remove(name);
                }
            foreach (var place in saved.Moves.Values)
                WriteFile(place, saved.Files[place], isChanged: false);
            Finish();
        }
    }

    /// <summary>Zmienia nazwę folderu. Gdy inny program coś w nim trzyma, zostaje stara.</summary>
    public bool TryMove(string path)
    {
        lock (_lock)
            try
            {
                if (Directory.Exists(_path))
                    Directory.Move(_path, path);
                _path = path;
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
    }

    /// <summary>Usuwa pliki projektu. Cudzych, na przykład roboczych plików programu graficznego, nie rusza.</summary>
    public void Delete()
    {
        lock (_lock)
        {
            if (!Directory.Exists(_path))
                return;
            foreach (var file in FindFiles(withUnused: true).ToArray())
                file.Delete();
            File.Delete(System.IO.Path.Combine(_path, ListFile));
            foreach (var folder in Directory.GetDirectories(_path, "*", SearchOption.AllDirectories).OrderByDescending(folder => folder.Length).Append(_path))
                if (!Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            _known.Clear();
            _listed.Clear();
        }
    }

    private void ReadList()
    {
        try
        {
            if (JsonSerializer.Deserialize<Dictionary<string, Stamp>>(File.ReadAllText(System.IO.Path.Combine(_path, ListFile))) is { } listed)
                _listed = new(listed, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return; // Kopie zostaną porównane z grą.
        }
        foreach (var (name, stamp) in _listed)
            _known.TryAdd(name, (stamp.Time, stamp.Size, null));
    }

    private void Finish()
    {
        Copies = _known.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Files = _known.Where(item => item.Value.Content is not null).ToDictionary(item => item.Key, item => item.Value.Content!, StringComparer.OrdinalIgnoreCase);
        SaveList();
    }

    private void SaveList()
    {
        var listed = _known.Where(item => item.Value.Content is null).ToDictionary(item => item.Key, item => new Stamp(item.Value.Time, item.Value.Size), StringComparer.OrdinalIgnoreCase);
        if (listed.Count == _listed.Count && listed.All(item => _listed.TryGetValue(item.Key, out var old) && old == item.Value))
            return;
        _listed = listed;
        Directory.CreateDirectory(_path);
        File.WriteAllText(System.IO.Path.Combine(_path, ListFile), JsonSerializer.Serialize(listed));
    }

    private IEnumerable<FileInfo> FindFiles(bool withUnused = false) => !Directory.Exists(_path) ? [] :
        new DirectoryInfo(_path).EnumerateFiles("*", SearchOption.AllDirectories).Where(file =>
        {
            var name = System.IO.Path.GetRelativePath(_path, file.FullName).Replace('\\', '/');
            return (withUnused || !name.StartsWith(UnusedFolder + "/", StringComparison.OrdinalIgnoreCase))
                && (Extensions.Contains(file.Extension.ToLowerInvariant()) || name.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) || name.StartsWith($"{UnusedFolder}/bin/", StringComparison.OrdinalIgnoreCase));
        });

    private void WriteFile(string name, byte[] content, bool isChanged)
    {
        var file = new FileInfo(Locate(name));
        if (file.Exists && !(_known.TryGetValue(name, out var known) && IsUntouched(name, known)))
            return; // Zmienił go inny program. Weźmie to następny odczyt.
        file.Directory!.Create();
        File.WriteAllBytes(file.FullName, content);
        file.Refresh();
        _known[name] = (file.LastWriteTimeUtc, file.Length, isChanged ? content : null);
    }

    private void Remove(string name)
    {
        if (!_known.TryGetValue(name, out var known) || !IsUntouched(name, known))
            return;
        var file = new FileInfo(Locate(name));
        file.Delete();
        _known.Remove(name);
        for (var folder = file.Directory!; folder.FullName.Length > System.IO.Path.GetFullPath(_path).Length && !folder.EnumerateFileSystemInfos().Any(); folder = folder.Parent!)
            folder.Delete();
    }

    private bool IsUntouched(string name, (DateTime Time, long Size, byte[]? Content) known) =>
        new FileInfo(Locate(name)) is { Exists: true } file ? file.LastWriteTimeUtc == known.Time && file.Length == known.Size : false;

    /// <summary>Ścieżki pochodzą też z cudzych plików XDB, więc nie mogą wyjść poza folder projektu.</summary>
    private string Locate(string name)
    {
        var root = System.IO.Path.GetFullPath(_path) + System.IO.Path.DirectorySeparatorChar;
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, name));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : throw new InvalidDataException($"Ścieżka {name} wychodzi poza folder projektu.");
    }
}
