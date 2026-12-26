using System.IO.Compression;
using System.Text.Json;

namespace Shantiri.Core;

/// <summary>
/// Paczka: wybrane elementy biblioteki razem z etykietami i kompletami w jednym pliku. To archiwum ZIP z plikami .glb i spisem, więc w razie potrzeby
/// otworzy je też inny program.
/// </summary>
internal static class LibraryPack
{
    private const string ListName = "biblioteka.json", FileFolder = "pliki/";

    // Paczka bywa od kogoś innego, a spakowany plik może udawać mały.
    private const long MostList = 64 << 20, MostFile = 1L << 30;
    private const int MostItems = 10_000;

    private sealed record PackList(int Version, IReadOnlyList<PackItem> Items, IReadOnlyList<LibrarySet> Sets);

    private sealed record PackItem(string File, LibraryItem Item);

    /// <param name="getPath">Plik elementu na dysku.</param>
    public static void Write(string path, IReadOnlyList<LibraryItem> items, IReadOnlyList<LibrarySet> sets, Func<LibraryItem, string> getPath, JsonSerializerOptions json)
    {
        var temporary = path + ".tmp";
        try
        {
            using (var archive = new ZipArchive(File.Create(temporary), ZipArchiveMode.Create))
            {
                // To, co program przeczytał z pliku, po drugiej stronie przeczyta jeszcze raz.
                PackItem[] list = [.. items.Select((item, number) => new PackItem($"{FileFolder}{number + 1}.glb", item with { Facts = null, Stamp = "" }))];
                foreach (var (file, item) in list.Zip(items, (packed, item) => (packed.File, item)))
                    archive.CreateEntryFromFile(getPath(item), file, CompressionLevel.Fastest);
                using var stream = archive.CreateEntry(ListName).Open();
                JsonSerializer.Serialize(stream, new PackList(1, list, sets), json);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <param name="folder">Folder na rozpakowane pliki. Usuwa go ten, kto woła.</param>
    /// <returns>Rozpakowane pliki z etykietami i komplety. Znaczniki są z paczki.</returns>
    /// <exception cref="InvalidDataException">To nie jest paczka albo jest uszkodzona.</exception>
    public static (IReadOnlyList<(string Path, LibraryItem Item)> Items, IReadOnlyList<LibrarySet> Sets) Read(string path, string folder, JsonSerializerOptions json, List<string> problems)
    {
        using var archive = ZipFile.OpenRead(path);
        if (archive.GetEntry(ListName) is not { } entry)
            throw new InvalidDataException("To nie jest paczka biblioteki, bo nie ma w niej spisu elementów.");
        PackList? list;
        using (var content = new MemoryStream())
        {
            Copy(entry, content, MostList);
            try
            {
                list = JsonSerializer.Deserialize<PackList>(content.ToArray(), json);
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"Spis elementów w paczce jest uszkodzony. {e.Message}");
            }
        }
        if (list is not { Items: not null, Sets: not null } || list.Items.Count > MostItems)
            throw new InvalidDataException("Spis elementów w paczce jest uszkodzony.");
        Directory.CreateDirectory(folder);
        var items = new List<(string, LibraryItem)>();
        foreach (var (number, packed) in list.Items.Index())
        {
            var name = packed?.Item?.Name is { Length: > 0 } known ? known : $"element {number + 1}";
            if (packed is not { File: not null, Item: { Id.Length: > 0, Name.Length: > 0, Kind: not null, Faction: not null, Tags: not null } item } || archive.GetEntry(packed.File) is not { } file)
            {
                problems.Add($"{name}: w paczce brakuje pliku albo opisu.");
                continue;
            }
            try
            {
                // Nazwa na dysku powstaje tutaj, więc ścieżka z cudzej paczki nigdzie nie prowadzi.
                var target = Path.Combine(folder, $"{number + 1}.glb");
                using (var stream = File.Create(target))
                    Copy(file, stream, MostFile);
                if (!IsModel(target))
                    throw new InvalidDataException("To nie jest plik .glb.");
                items.Add((target, item));
            }
            catch (InvalidDataException e)
            {
                problems.Add($"{name}: {e.Message}");
            }
        }
        return (items, [.. list.Sets.Where(set => set is { Id.Length: > 0, Name.Length: > 0, Items: not null } && set.Items.All(item => item is { Item: not null }))]);
    }

    private static bool IsModel(string path)
    {
        Span<byte> start = stackalloc byte[4];
        using var file = File.OpenRead(path);
        return file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length && start.SequenceEqual("glTF"u8);
    }

    private static void Copy(ZipArchiveEntry entry, Stream target, long most)
    {
        using var source = entry.Open();
        var buffer = new byte[1 << 16];
        for (int count; (count = source.Read(buffer)) > 0; target.Write(buffer, 0, count))
            if ((most -= count) < 0)
                throw new InvalidDataException("Plik w paczce jest za duży.");
    }
}
