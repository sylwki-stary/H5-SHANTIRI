using System.Globalization;
using System.IO.Compression;
using System.Text;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Mods;

/// <summary>Mod H5U, czyli zwykły ZIP. Program zmienia tylko te mody, które sam utworzył.</summary>
internal sealed class ModArchive
{
    // Po tym pliku program poznaje swój mod. Komentarza w ZIP być nie może: gra szuka spisu w ostatnich 22 bajtach.
    // H5-Render: docs/engine/02-files.md §2, VA 0047BEA0.
    internal const string Marker = "shantiri.txt";
    private const string ModelHeader = "Model: ";

    // Poprzednia postać pliku, który model z edytora zastąpił w tym samym modzie. Gra nie szuka niczego w tym folderze.
    private const string KeptFolder = "Shantiri/Przed/";

    private readonly string _path;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, uint>> _models = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="Time">Dotychczasowa data albo null, gdy plik jest nowy.</param>
    private sealed record Entry(uint? Time, Lazy<byte[]> Content);

    /// <exception cref="InvalidDataException">Pod tą ścieżką jest cudzy mod albo to w ogóle nie jest mod.</exception>
    public ModArchive(string path)
    {
        // Pliki gry są tylko do odczytu, a mod to osobny plik H5U.
        if (!path.EndsWith(".h5u", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Program zapisuje zmiany tylko w modach H5U, a {Path.GetFileName(path)} nim nie jest.");
        _path = path;
        if (!File.Exists(path))
            return;
        var entries = ZipArchiveReader.ReadEntries(path);
        if (!entries.Exists(entry => entry.Name == Marker))
            throw new InvalidDataException($"Mod {Path.GetFileName(path)} nie powstał w SHANTIRI, więc program go nie zmieni. Podaj inną nazwę.");
        foreach (var entry in entries.Where(entry => !entry.IsDirectory))
            _entries[entry.Name] = new(entry.DosTime, new(() => ZipArchiveReader.Open(path, entry.LocalHeader).ToArray()));
        ReadModels(Encoding.UTF8.GetString(_entries[Marker].Content.Value));
        _entries.Remove(Marker);
    }

    /// <exception cref="InvalidDataException">Pod tą ścieżką jest cudzy mod albo gra nie przyjęłaby nowych plików.</exception>
    public static void Save(string path, IReadOnlyDictionary<string, byte[]> files, IResourceLibrary library)
    {
        var archive = new ModArchive(path);
        foreach (var (name, content) in files)
            archive.Set(name, content);
        archive.Write(library);
    }

    /// <summary>Pliki, które zapisał model tego obiektu. Puste, gdy mod go nie ma.</summary>
    public IReadOnlyCollection<string> GetModelFiles(string root) => _models.GetValueOrDefault(root)?.Keys ?? (IReadOnlyCollection<string>)[];

    /// <summary>Wpisy, z których pochodzi obecna postać pliku.</summary>
    public IEnumerable<string> FindOwners(string name) => _models.Where(model => model.Value.TryGetValue(name, out var crc) && IsUnchanged(name, crc)).Select(model => model.Key);

    /// <summary>Zapisuje pliki modelu z edytora i pamięta, że należą do niego.</summary>
    /// <param name="isKept">Czy plik z poprzedniego zapisu tego modelu, którego nie ma wśród nowych, ma zostać.</param>
    public void SetModel(string root, IReadOnlyDictionary<string, byte[]> files, Func<string, byte[], bool> isKept)
    {
        var old = _models.GetValueOrDefault(root) ?? [];
        foreach (var (name, crc) in old.ToArray())
            if (!files.ContainsKey(name) && !(IsUnchanged(name, crc) && isKept(name, _entries[name].Content.Value)))
                RemoveFile(old, name);
        foreach (var (name, content) in files)
        {
            // Plik z projektanta wróci, gdy użytkownik wycofa model.
            if (!old.ContainsKey(name) && _entries.TryGetValue(name, out var known) && !_models.Values.Any(model => model.ContainsKey(name)))
                _entries[KeptFolder + name] = known with { Time = null };
            old[name] = Crc32.Get(content);
            Set(name, content);
        }
        _models[root] = old;
    }

    /// <summary>Pliki, które mają teraz postać z modelu z edytora, i ich poprzednia postać w tym modzie albo null, gdy jej nie było.</summary>
    public IEnumerable<(string Name, byte[]? Before)> FindModelFiles() =>
        from name in _models.Values.SelectMany(files => files.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
        where _models.Values.Any(files => files.TryGetValue(name, out var crc) && IsUnchanged(name, crc))
        select (name, _entries.GetValueOrDefault(KeptFolder + name)?.Content.Value);

    /// <summary>Czy model tego obiektu albo inny model z edytora zmienił któryś z tych plików.</summary>
    public bool HasModel(string root, IReadOnlySet<string> used) => _models.ContainsKey(root) || _models.Values.Any(files => files.Keys.Any(used.Contains));

    /// <param name="used">Pliki, z których składa się obiekt. Wracają także wtedy, gdy zapisał je model innego obiektu.</param>
    /// <returns>Pliki, które zniknęły albo wróciły do poprzedniej postaci.</returns>
    public IReadOnlyList<string> RemoveModel(string root, IReadOnlySet<string> used)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in _models.Values.SelectMany(files => files.Keys).Where(used.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase))
            foreach (var files in _models.Values.Where(files => files.ContainsKey(name)).ToArray())
            {
                // Dwa modele mogły zapisać to samo, a wtedy plik oddaje dopiero ostatni z nich.
                if (RemoveFile(files, name))
                    result.Add(name);
            }
        if (_models.Remove(root, out var own))
            result.UnionWith(own.Keys.ToArray().Where(name => RemoveFile(own, name)));
        return [.. result];
    }

    public bool Contains(string name) => _entries.ContainsKey(name);

    public void Set(string name, byte[] content) => _entries[name] = new(null, new(content));

    public void Remove(string name) => _entries.Remove(name);

    private bool RemoveFile(Dictionary<string, uint> files, string name)
    {
        files.Remove(name, out var crc);
        // Później zmienił go ktoś inny, na przykład projektant albo model innego obiektu.
        if (!IsUnchanged(name, crc) || _models.Values.Any(model => model != files && model.GetValueOrDefault(name) == crc))
            return false;
        _entries.Remove(name);
        if (_entries.Remove(KeptFolder + name, out var kept))
            _entries[name] = kept with { Time = null };
        return true;
    }

    private bool IsUnchanged(string name, uint crc) => _entries.TryGetValue(name, out var entry) && Crc32.Get(entry.Content.Value) == crc;

    /// <summary>Zapisuje mod. Bez żadnego pliku usuwa go z dysku.</summary>
    /// <exception cref="InvalidDataException">Gra nie przyjęłaby nowych plików.</exception>
    public void Write(IResourceLibrary library)
    {
        if (_entries.Count == 0)
        {
            File.Delete(_path);
            return;
        }
        var now = DateTime.Now;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        // Mod zmienia się dopiero wtedy, gdy cały nowy plik jest na dysku.
        var temporary = _path + ".tmp";
        try
        {
            using (var archive = new ZipArchive(File.Create(temporary), ZipArchiveMode.Create, leaveOpen: false, ZipArchiveReader.SystemAnsi))
            {
                Add(archive, Marker, now, Encoding.UTF8.GetBytes(DescribeModels()));
                foreach (var (name, entry) in _entries)
                    Add(archive, name, entry.Time is { } time ? ResourceVersion.ToDateTime(time) ?? now : FindTime(name), entry.Content.Value);
            }
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        // Wygrywa plik z nowszą datą, a przy równej ten wczytany wcześniej. H5-Render: docs/pseudocode/files.md §3, VA 009DEF50.
        DateTime FindTime(string name)
        {
            if (library.GetFile(name)?.Winner is not { } winner || GameFileReader.ToDosTime(now) > winner.DosTime)
                return now;
            // ZIP zapisuje czas co 2 sekundy.
            return winner.Modified?.AddSeconds(2) is { } time && GameFileReader.ToDosTime(time) > winner.DosTime
                ? time
                : throw new InvalidDataException($"Plik {name} z {winner.Source.Name} ma datę, od której nie da się zapisać nowszej, więc gra pominęłaby zmianę.");
        }
    }

    private string DescribeModels()
    {
        var text = new StringBuilder("Mod utworzony w programie SHANTIRI.\r\n");
        foreach (var (root, files) in _models.Where(model => model.Value.Count > 0))
        {
            text.Append("\r\n").Append(ModelHeader).Append(root).Append("\r\n");
            foreach (var (name, crc) in files)
                text.Append(CultureInfo.InvariantCulture, $"{crc:X8} {name}\r\n");
        }
        return text.ToString();
    }

    private void ReadModels(string text)
    {
        Dictionary<string, uint>? files = null;
        foreach (var line in text.Split('\n').Select(line => line.TrimEnd('\r')))
            if (line.StartsWith(ModelHeader, StringComparison.Ordinal))
                _models[line[ModelHeader.Length..]] = files = new(StringComparer.OrdinalIgnoreCase);
            else if (files is not null && line.Length > 9 && uint.TryParse(line.AsSpan(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var crc))
                files[line[9..]] = crc;
    }

    private static void Add(ZipArchive archive, string name, DateTime time, byte[] content)
    {
        var entry = archive.CreateEntry(name);
        entry.LastWriteTime = time;
        using var stream = entry.Open();
        stream.Write(content);
    }
}
