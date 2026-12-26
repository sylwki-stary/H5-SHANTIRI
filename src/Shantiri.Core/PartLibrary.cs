using System.Text.Json;

namespace Shantiri.Core;

/// <summary>
/// Biblioteka części: pliki .glb w folderze programu, wspólne dla wszystkich zestawów. Etykiety elementu leżą obok niego w pliku .json, więc element
/// można skopiować razem z nimi. Plik wrzucony do folderu ręcznie też staje się elementem.
/// </summary>
public sealed class PartLibrary(string folder)
{
    private const string Extension = ".glb", LabelsExtension = ".json", PictureFolder = ".miniatury";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // Pliki kopiuje się w tle, a etykiety zmienia w oknie, więc każda zmiana tworzy nową listę.
    private readonly Lock _lock = new();
    private IReadOnlyList<LibraryItem> _items = [];

    /// <summary>Zmieniły się elementy albo ich etykiety. Zgłasza to wątek, który je zmienił.</summary>
    public event Action? Changed;

    public string Folder => folder;
    public IReadOnlyList<LibraryItem> Items => _items;

    /// <summary>Czyta folder od nowa. Element z nieczytelnym opisem pomija i podaje przyczynę, a jego plików nie rusza.</summary>
    public IReadOnlyList<string> Load()
    {
        var (items, problems) = (new List<LibraryItem>(), new List<string>());
        if (Directory.Exists(folder))
            foreach (var path in Directory.EnumerateFiles(folder, $"*{Extension}", SearchOption.AllDirectories).Order(StringComparer.CurrentCultureIgnoreCase))
            {
                var file = Path.GetRelativePath(folder, path);
                try
                {
                    var labels = Path.ChangeExtension(path, LabelsExtension);
                    var item = File.Exists(labels) ? JsonSerializer.Deserialize<LibraryItem>(File.ReadAllText(labels), Json) : Create(path);
                    if (item is not { Id.Length: > 0, Name: not null, Kind: not null, Faction: not null, Tags: not null })
                        throw new JsonException("W opisie elementu brakuje danych.");
                    // Skopiowany razem z opisem element ma ten sam znacznik, a musi mieć własny.
                    if (items.Any(known => known.Id == item.Id))
                        item = item with { Id = CreateId() };
                    var isSame = item.Facts is { Textures: not null, Bones: not null, Kind: not null } && item.Stamp == FindStamp(path);
                    items.Add(item with { File = file, Facts = isSame ? item.Facts : null });
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
                {
                    problems.Add($"Nie odczytano elementu biblioteki {file}. {e.Message}");
                }
            }
        lock (_lock)
            _items = items;
        Changed?.Invoke();
        return problems;
    }

    /// <summary>Kopiuje plik do biblioteki.</summary>
    /// <param name="tag">Etykieta nowego elementu, na przykład nazwa folderu, z którego jest plik, albo null.</param>
    /// <param name="isNew">Fałsz, gdy taki sam plik już w niej był.</param>
    public LibraryItem Add(string source, string? tag, out bool isNew)
    {
        if (FindSame(source) is { } same)
        {
            isNew = false;
            return same;
        }
        Directory.CreateDirectory(folder);
        var name = ModelKitStore.Clean(Path.GetFileNameWithoutExtension(source), "Element");
        var free = name;
        for (var number = 2; File.Exists(GetPath(free + Extension)) || File.Exists(GetPath(free + LabelsExtension)); number++)
            free = $"{name} {number}";
        var path = GetPath(free + Extension);
        var temporary = path + ".tmp";
        File.Copy(source, temporary, overwrite: true);
        File.SetAttributes(temporary, FileAttributes.Normal);
        File.Move(temporary, path);
        var item = Create(path) with { File = free + Extension, Tags = tag is { Length: > 0 } ? [tag] : [] };
        Write(item);
        lock (_lock)
            _items = [.. _items, item];
        isNew = true;
        Changed?.Invoke();
        return item;
    }

    /// <summary>Zastępuje plik elementu nowszą wersją. Znacznik i etykiety zostają, więc zestawy wiedzą, że to nadal ten sam element.</summary>
    /// <returns>Fałsz, gdy to ten sam plik.</returns>
    public bool Replace(LibraryItem item, string source)
    {
        var path = GetPath(item.File);
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) || File.Exists(path) && new FileInfo(source).Length == new FileInfo(path).Length
            && File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(path)))
            return false;
        var temporary = path + ".tmp";
        File.Copy(source, temporary, overwrite: true);
        File.SetAttributes(temporary, FileAttributes.Normal);
        // Kopia ma czas zapisu oryginału. Tu ma być widać, że to inna wersja, także gdy ktoś wraca do starszego pliku.
        File.SetLastWriteTimeUtc(temporary, DateTime.UtcNow);
        File.Move(temporary, path, overwrite: true);
        lock (_lock)
            _items = [.. _items.Select(known => known.Id == item.Id ? known with { Facts = null } : known)];
        Changed?.Invoke();
        return true;
    }

    /// <summary>Zapisuje etykiety elementu. Usuniętego w tym czasie nie przywraca.</summary>
    public void Save(LibraryItem item)
    {
        if (!_items.Any(known => known.Id == item.Id))
            return;
        Write(item);
        lock (_lock)
            _items = [.. _items.Select(known => known.Id == item.Id ? item : known)];
        Changed?.Invoke();
    }

    /// <summary>Dopisuje to, co jest w pliku. Etykiety, które ktoś już ustawił, zostają.</summary>
    /// <param name="stamp">Wersja pliku sprzed odczytu.</param>
    public void SetFacts(string id, LibraryFacts facts, string stamp)
    {
        if (_items.FirstOrDefault(item => item.Id == id) is { } item)
            Save(item with { Facts = facts, Stamp = stamp, Kind = item.Stamp.Length == 0 && item.Kind == LibraryKind.Other ? facts.Kind : item.Kind });
    }

    /// <summary>Usuwa plik elementu razem z etykietami. Zestawy mają własne kopie, więc nic w nich nie znika.</summary>
    public void Remove(LibraryItem item)
    {
        File.Delete(GetPath(item.File));
        File.Delete(GetPath(Path.ChangeExtension(item.File, LabelsExtension)));
        if (Directory.Exists(Path.Combine(folder, PictureFolder)))
            foreach (var picture in Directory.EnumerateFiles(Path.Combine(folder, PictureFolder), $"{item.Id}-*.png"))
                File.Delete(picture);
        lock (_lock)
            _items = [.. _items.Where(known => known.Id != item.Id)];
        Changed?.Invoke();
    }

    public string GetPath(LibraryItem item) => GetPath(item.File);

    /// <summary>Obrazek elementu na kafelek. Każda wersja pliku ma własny.</summary>
    public string GetPicture(string id, string stamp) => Path.Combine(folder, PictureFolder, $"{id}-{stamp}.png");

    public void WritePicture(string id, string stamp, byte[] content)
    {
        var path = GetPicture(id, stamp);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        foreach (var old in Directory.EnumerateFiles(Path.GetDirectoryName(path)!, $"{id}-*.png"))
            File.Delete(old);
        File.WriteAllBytes(path, content);
    }

    /// <summary>Znak wersji pliku: jego długość i czas zapisu.</summary>
    public static string FindStamp(string path) => new FileInfo(path) is { Exists: true } file ? $"{file.Length:x}-{file.LastWriteTimeUtc.Ticks:x}" : "";

    private string GetPath(string file) => Path.Combine(folder, file);

    private LibraryItem? FindSame(string source)
    {
        var length = new FileInfo(source).Length;
        var same = _items.Where(item => new FileInfo(GetPath(item)) is { Exists: true } file && file.Length == length).ToArray();
        if (same.Length == 0)
            return null;
        var content = File.ReadAllBytes(source);
        return same.FirstOrDefault(item => File.ReadAllBytes(GetPath(item)).AsSpan().SequenceEqual(content));
    }

    private static LibraryItem Create(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return new(CreateId(), name.Replace('_', ' ')) { Added = DateTime.UtcNow };
    }

    private static string CreateId() => Guid.NewGuid().ToString("N")[..12];

    private void Write(LibraryItem item)
    {
        var path = GetPath(Path.ChangeExtension(item.File, LabelsExtension));
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(item, Json));
        File.Move(temporary, path, overwrite: true);
    }
}
