using System.Text.Json;

namespace Shantiri.Core;

/// <summary>Zestawy części na dysku. Każdy ma własny folder z opisem i plikami .glb części, więc można go skopiować albo komuś dać.</summary>
public sealed class ModelKitStore(string folder)
{
    private const string FileName = "zestaw.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Czyta zestawy z dysku. Nieczytelny pomija i podaje przyczynę, a jego plików nie rusza.</summary>
    public IReadOnlyList<ModelKit> Load(out IReadOnlyList<string> problems)
    {
        var (kits, errors) = (new List<ModelKit>(), new List<string>());
        problems = errors;
        if (!Directory.Exists(folder))
            return kits;
        foreach (var path in Directory.EnumerateFiles(folder, FileName, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 }).Order(StringComparer.CurrentCultureIgnoreCase))
        {
            var name = Path.GetFileName(Path.GetDirectoryName(path)!);
            try
            {
                var kit = JsonSerializer.Deserialize<ModelKit>(File.ReadAllText(path), Json) ?? throw new JsonException("Plik jest pusty.");
                if (kit is not { Name: not null, Model: not null, Slots: not null, Cut: not null, Parts: not null, Variants: not null, Look: { Choices: not null, Additions: not null } }
                    || kit.Cut.Any(slot => slot >= kit.Slots.Count))
                    throw new JsonException("W opisie zestawu brakuje danych.");
                kits.Add(kit with { Folder = name });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                errors.Add($"Nie odczytano zestawu części {name}. {e.Message}");
            }
        }
        return kits;
    }

    /// <summary>
    /// Usuwa tekstury, dźwięki i wcześniejsze wersje części z biblioteki, których zestaw już nie używa. Podczas pracy zostają, bo może do nich wrócić „Cofnij”, więc wołaj to tylko przy starcie programu, gdy historia jest pusta.
    /// </summary>
    public void RemoveOldTextures(ModelKit kit)
    {
        foreach (var file in Directory.EnumerateFiles(GetFolder(kit)).Select(Path.GetFileName).OfType<string>()
            .Where(file => KitTexture.IsNameOf(file) || KitSound.IsNameOf(file) || KitSource.IsNameOf(file)).Except(kit.Files, StringComparer.OrdinalIgnoreCase).ToArray())
            try
            {
                DeleteFile(kit, file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Plik jest otwarty w innym programie. Zniknie następnym razem.
            }
    }

    /// <summary>Daje nowemu zestawowi folder i zapisuje go.</summary>
    /// <param name="copy">Wersja modelu, od której zaczyna, albo null, gdy to oryginał z gry.</param>
    public ModelKit Add(ModelKit kit, ModelCopy? copy = null)
    {
        var name = Clean(kit.Name, "Zestaw");
        var free = name;
        for (var number = 2; Directory.Exists(Path.Combine(folder, free)); number++)
            free = $"{name} {number}";
        kit = kit with { Folder = free };
        if (copy is not null)
            WriteCopy(kit, copy);
        Save(kit);
        return kit;
    }

    /// <summary>Zapisuje w zestawie wersję modelu z moda. Taką, która już tam jest, zostawia.</summary>
    public void WriteCopy(ModelKit kit, ModelCopy copy)
    {
        if (!File.Exists(Path.Combine(GetFolder(kit), copy.Name)))
            WriteFile(kit, copy.Name, copy.Content);
    }

    /// <summary>Nazwa pliku dla nowej części, której nie ma jeszcze w folderze zestawu.</summary>
    public string FindFreeFile(ModelKit kit, string part)
    {
        var name = Clean(part, "Część");
        var free = $"{name}.glb";
        for (var number = 2; File.Exists(Path.Combine(GetFolder(kit), free)); number++)
            free = $"{name} {number}.glb";
        return free;
    }

    /// <summary>Zapisuje plik nowej części w folderze zestawu i dopisuje ją do opisu. Sam opis trafia na dysk dopiero przez <see cref="Save"/>.</summary>
    /// <param name="slot">Miejsce części albo null, gdy to dodatek.</param>
    /// <param name="group">Grupa dodatku.</param>
    public ModelKit AddPart(ModelKit kit, string name, string? slot, int triangles, byte[] content, out KitPart part, string? group = null)
    {
        name = kit.FindFreeName(name);
        part = new(ModelKit.CreateId(), name, slot, FindFreeFile(kit, name), triangles) { Group = group };
        WriteFile(kit, part.File, content);
        return kit with { Parts = [.. kit.Parts, part] };
    }

    /// <summary>Tak samo dodaje część z biblioteki. Zestaw pamięta, z którego jest elementu.</summary>
    public ModelKit AddPart(ModelKit kit, LibraryPiece piece, KitSource source, out KitPart part)
    {
        var name = kit.FindFreeName(piece.Name);
        part = new(ModelKit.CreateId(), name, piece.Slot, WriteVersion(kit, name, piece.Content), piece.Triangles) { Group = piece.Group, Source = source };
        return kit with { Parts = [.. kit.Parts, part] };
    }

    /// <summary>Zapisuje w zestawie plik części z biblioteki. Taki, który już tam jest, zostawia.</summary>
    /// <returns>Nazwa pliku.</returns>
    public string WriteVersion(ModelKit kit, string part, byte[] content)
    {
        var file = KitSource.CreateName(part, content);
        if (!File.Exists(Path.Combine(GetFolder(kit), file)))
            WriteFile(kit, file, content);
        return file;
    }

    /// <summary>Zapisuje w zestawie teksturę części. Taką, która już tam jest, zostawia.</summary>
    public KitTexture AddTexture(ModelKit kit, string material, byte[] content)
    {
        var texture = new KitTexture(material, KitTexture.CreateName(material, content));
        if (!File.Exists(Path.Combine(GetFolder(kit), texture.File)))
            WriteFile(kit, texture.File, content);
        return texture;
    }

    /// <summary>Zapisuje w zestawie nagranie dla animacji. Takie, które już tam jest, zostawia.</summary>
    public KitSound AddSound(ModelKit kit, string name, byte[] content)
    {
        var sound = new KitSound(name, File: KitSound.CreateName(name, content));
        if (!File.Exists(Path.Combine(GetFolder(kit), sound.File)))
            WriteFile(kit, sound.File, content);
        return sound;
    }

    /// <summary>Część na to samo miejsce, której plik ma dokładnie taką treść, albo null.</summary>
    public KitPart? FindSame(ModelKit kit, string? slot, byte[] content) => kit.Parts.FirstOrDefault(part =>
        part.Slot == slot && part.File.Length > 0 && new FileInfo(Path.Combine(GetFolder(kit), part.File)) is { Exists: true } file && file.Length == content.Length && File.ReadAllBytes(file.FullName).AsSpan().SequenceEqual(content));

    /// <summary>Nazwa, którą przyjmie dysk.</summary>
    public static string Clean(string name, string empty) =>
        new string([.. name.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c)]).Trim(' ', '.') is { Length: > 0 } clean ? clean : empty;

    public void Save(ModelKit kit) => WriteFile(kit, FileName, JsonSerializer.SerializeToUtf8Bytes(kit, Json));

    public string GetFolder(ModelKit kit) => Path.Combine(folder, kit.Folder);

    /// <summary>Zapisuje plik części. Najpierw powstaje obok, więc przerwany zapis nie niszczy poprzedniego.</summary>
    public void WriteFile(ModelKit kit, string name, byte[] content)
    {
        Directory.CreateDirectory(GetFolder(kit));
        var path = Path.Combine(GetFolder(kit), name);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }

    public void DeleteFile(ModelKit kit, string name) => File.Delete(Path.Combine(GetFolder(kit), name));

    /// <summary>Usuwa zestaw razem z jego częściami. Modele zapisane w modach zostają.</summary>
    public void Remove(ModelKit kit)
    {
        // Folder mógł zawierać też pliki użytkownika, więc znikają tylko te, które zna zestaw.
        if (Directory.Exists(GetFolder(kit)))
            RemoveOldTextures(kit);
        foreach (var name in kit.Files.Append(FileName))
            DeleteFile(kit, name);
        if (Directory.Exists(GetFolder(kit)) && !Directory.EnumerateFileSystemEntries(GetFolder(kit)).Any())
            Directory.Delete(GetFolder(kit));
    }
}
