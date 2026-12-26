using System.Text.Json;

namespace Shantiri.Core;

/// <summary>
/// Biblioteka części: pliki .glb w folderze programu, wspólne dla wszystkich zestawów. Etykiety elementu leżą obok niego w pliku .json, więc element
/// można skopiować razem z nimi. Plik wrzucony do folderu ręcznie też staje się elementem.
/// </summary>
public sealed class PartLibrary(string folder)
{
    /// <summary>Rozszerzenie pliku z paczką.</summary>
    public const string PackExtension = ".biblioteka";

    private const string Extension = ".glb", LabelsExtension = ".json", PictureFolder = ".miniatury", SetsFile = "komplety.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // Pliki kopiuje się w tle, a etykiety zmienia w oknie, więc każda zmiana tworzy nową listę.
    private readonly Lock _lock = new();
    private IReadOnlyList<LibraryItem> _items = [];
    private IReadOnlyList<LibrarySet> _sets = [];

    /// <summary>Zmieniły się elementy, ich etykiety albo komplety. Zgłasza to wątek, który je zmienił.</summary>
    public event Action? Changed;

    public string Folder => folder;
    public IReadOnlyList<LibraryItem> Items => _items;

    /// <summary>Komplety według nazwy.</summary>
    public IReadOnlyList<LibrarySet> Sets => _sets;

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
                    if (item is not { Id.Length: > 0, Name: not null, Kind: not null, Faction: not null, Tags: not null, Finish: not null })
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
        var sets = ReadSets(problems);
        lock (_lock)
            (_items, _sets) = (items, sets);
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
        isNew = true;
        return Put(Path.GetFileNameWithoutExtension(source), temporary => File.Copy(source, temporary, overwrite: true), item => item with { Tags = tag is { Length: > 0 } ? [tag] : [] });
    }

    /// <summary>Zapisuje w bibliotece plik, który przygotował program.</summary>
    /// <param name="label">Uzupełnia etykiety nowego elementu.</param>
    /// <param name="isNew">Fałsz, gdy taki sam plik już w niej był. Jego etykiety zostają.</param>
    public LibraryItem Add(string name, byte[] content, Func<LibraryItem, LibraryItem> label, out bool isNew)
    {
        var same = _items.FirstOrDefault(item => new FileInfo(GetPath(item)) is { Exists: true } file && file.Length == content.Length && File.ReadAllBytes(file.FullName).AsSpan().SequenceEqual(content));
        isNew = same is null;
        return same ?? Put(name, temporary => File.WriteAllBytes(temporary, content), label);
    }

    private LibraryItem Put(string name, Action<string> write, Func<LibraryItem, LibraryItem> label)
    {
        Directory.CreateDirectory(folder);
        name = ModelKitStore.Clean(name, "Element");
        var free = name;
        for (var number = 2; File.Exists(GetPath(free + Extension)) || File.Exists(GetPath(free + LabelsExtension)); number++)
            free = $"{name} {number}";
        var path = GetPath(free + Extension);
        var temporary = path + ".tmp";
        write(temporary);
        File.SetAttributes(temporary, FileAttributes.Normal);
        File.Move(temporary, path);
        var item = label(Create(path)) with { File = free + Extension };
        Write(item);
        lock (_lock)
            _items = [.. _items, item];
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
        // Komplet bez jednego elementu nadal się przydaje, a pusty nie.
        if (_sets.Any(set => set.Items.Any(known => known.Item == item.Id)))
            WriteSets([.. _sets.Select(set => set.Keep(id => id != item.Id)).OfType<LibrarySet>()]);
        Changed?.Invoke();
    }

    // Komplety

    /// <summary>Zapisuje komplet. Istniejący o tej nazwie zastępuje.</summary>
    public LibrarySet SaveSet(string name, IReadOnlyList<LibrarySetItem> items)
    {
        name = name.Trim();
        var set = new LibrarySet(_sets.FirstOrDefault(known => known.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))?.Id ?? CreateId(), name, items);
        WriteSets([.. _sets.Where(known => known.Id != set.Id), set]);
        Changed?.Invoke();
        return set;
    }

    /// <returns>Fałsz, gdy ta nazwa jest już zajęta albo pusta.</returns>
    public bool RenameSet(string id, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || _sets.Any(set => set.Id != id && set.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)))
            return false;
        WriteSets([.. _sets.Select(set => set.Id == id ? set with { Name = name } : set)]);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Usuwa sam komplet. Jego elementy zostają w bibliotece.</summary>
    public void RemoveSet(string id)
    {
        WriteSets([.. _sets.Where(set => set.Id != id)]);
        Changed?.Invoke();
    }

    /// <summary>Komplet bez elementów, których nie ma, zostaje w pliku. Mogły zniknąć tylko na chwilę, na przykład z odłączonego dysku.</summary>
    private IReadOnlyList<LibrarySet> ReadSets(List<string> problems)
    {
        var path = GetPath(SetsFile);
        _areSetsBroken = false;
        if (!File.Exists(path))
            return [];
        try
        {
            return JsonSerializer.Deserialize<LibrarySet[]>(File.ReadAllText(path), Json) is { } sets && sets.All(set => set is { Id: not null, Name: not null, Items: not null } && set.Items.All(item => item is { Item: not null }))
                ? sets : throw new JsonException("W opisie kompletu brakuje danych.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            problems.Add($"Nie odczytano kompletów z pliku {path}. {e.Message}");
            _areSetsBroken = true;
            return [];
        }
    }

    private bool _areSetsBroken; // Następny zapis zastąpiłby nieczytelny plik, więc najpierw odkłada go na bok.

    private void WriteSets(IReadOnlyList<LibrarySet> sets)
    {
        Directory.CreateDirectory(folder);
        var path = GetPath(SetsFile);
        if (_areSetsBroken && File.Exists(path))
            File.Move(path, path + ".uszkodzone", overwrite: true);
        _areSetsBroken = false;
        sets = [.. sets.OrderBy(set => set.Name, StringComparer.CurrentCultureIgnoreCase)];
        WriteWhole(path, JsonSerializer.SerializeToUtf8Bytes(sets, Json));
        lock (_lock)
            _sets = sets;
    }

    // Paczki

    /// <summary>Zapisuje elementy razem z etykietami w jednym pliku. Komplet trafia do niego wtedy, gdy są w nim wszystkie jego elementy.</summary>
    /// <returns>Ile kompletów jest w paczce.</returns>
    public int WritePack(string path, IReadOnlyList<LibraryItem> items)
    {
        var ids = items.Select(item => item.Id).ToHashSet();
        LibrarySet[] sets = [.. _sets.Where(set => set.Items.All(item => ids.Contains(item.Item)))];
        LibraryPack.Write(path, items, sets, GetPath, Json);
        return sets.Length;
    }

    /// <summary>Dokłada do biblioteki elementy z paczki. Tych, które już w niej są, nie zmienia, także ich etykiet.</summary>
    /// <exception cref="InvalidDataException">To nie jest paczka albo jest uszkodzona.</exception>
    public LibraryPackResult ReadPack(string path)
    {
        var unpacked = Path.Combine(Path.GetTempPath(), $"SHANTIRI-paczka-{CreateId()}");
        var problems = new List<string>();
        try
        {
            var (items, sets) = LibraryPack.Read(path, unpacked, Json, problems);
            var (added, known, places, changed) = (new List<string>(), new List<string>(), new Dictionary<string, string>(), 0);
            foreach (var (file, labels) in items)
            {
                var item = FindSame(file);
                if (item is not null)
                    known.Add(item.Id);
                else
                {
                    // Ten sam znacznik zostaje, żeby zestawy i następna paczka wiedziały, że to ten sam element.
                    var isTaken = _items.Any(other => other.Id == labels.Id);
                    changed += isTaken ? 1 : 0;
                    // Rodzaj jest już wybrany, a program zgaduje go tylko przy pliku bez wersji.
                    item = Put(labels.Name, temporary => File.Copy(file, temporary, overwrite: true),
                        _ => labels with { Id = isTaken ? CreateId() : labels.Id, Added = DateTime.UtcNow, Facts = null, Stamp = "paczka", Finish = labels.Finish ?? KitFinish.Original });
                    added.Add(item.Id);
                }
                places.TryAdd(labels.Id, item.Id);
            }
            var names = new List<string>();
            foreach (var packed in sets)
                if (packed.Keep(places.ContainsKey) is { } set)
                {
                    LibrarySetItem[] parts = [.. set.Items.Select(item => item with { Item = places[item.Item] })];
                    if (_sets.Any(other => other.Name.Equals(set.Name, StringComparison.CurrentCultureIgnoreCase) && other.HasSame(parts)))
                        continue;
                    var name = set.Name.Trim();
                    for (var number = 2; _sets.Any(other => other.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)); number++)
                        name = $"{set.Name.Trim()} {number}";
                    names.Add(SaveSet(name, parts).Name);
                }
            return new(added, known, changed, names, problems);
        }
        finally
        {
            if (Directory.Exists(unpacked))
                Directory.Delete(unpacked, recursive: true);
        }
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
        WriteWhole(GetPath(Path.ChangeExtension(item.File, LabelsExtension)), JsonSerializer.SerializeToUtf8Bytes(item, Json));
    }

    /// <summary>Najpierw zapisuje obok, więc przerwany zapis nie niszczy poprzedniego pliku.</summary>
    private static void WriteWhole(string path, byte[] content)
    {
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }
}
