namespace Shantiri.Core;

/// <summary>Czyta pliki gry. Implementuje go moduł Assets.</summary>
public interface IResourceReader
{
    /// <summary>Spisuje wszystkie pliki, które gra widzi w tym folderze. Działa długo, więc wołaj poza wątkiem okna.</summary>
    IResourceLibrary Load(GameFolder game, CancellationToken cancellation);
}

/// <summary>Niezmienny spis plików gry. Można go używać z wielu wątków.</summary>
public interface IResourceLibrary
{
    /// <summary>Archiwa i katalog z plikami luzem, w kolejności, w jakiej wczytuje je gra.</summary>
    IReadOnlyList<ResourceSource> Sources { get; }

    /// <summary>Wszystkie pliki, każdy raz, bez względu na liczbę wersji.</summary>
    IReadOnlyList<ResourceFile> Files { get; }

    /// <summary>Archiwa, których nie udało się odczytać, razem z przyczyną.</summary>
    IReadOnlyList<string> Problems { get; }

    /// <summary>Nazwy podfolderów.</summary>
    /// <param name="source">Tylko foldery z tego źródła albo null, gdy ze wszystkich.</param>
    IReadOnlyList<string> GetFolders(ResourceSource? source, string folder);

    ResourceResult Find(ResourceQuery query, CancellationToken cancellation = default);

    /// <summary>Otwiera zawartość jednej wersji pliku, tylko do odczytu.</summary>
    /// <exception cref="InvalidDataException">Gra także nie odczytałaby tego pliku.</exception>
    Stream Open(ResourceFile file, ResourceVersion version);
}

public enum ResourceSourceKind
{
    /// <summary>Archiwum PAK z katalogu data.</summary>
    Archive,

    /// <summary>Mod, mapa, kampania albo ustawienie pojedynku.</summary>
    Extra,

    /// <summary>Pliki leżące bezpośrednio w katalogu data.</summary>
    LooseFiles,
}

/// <param name="Path">Ścieżka archiwum albo katalogu na dysku.</param>
public sealed record ResourceSource(string Name, string Path, ResourceSourceKind Kind);

/// <param name="DosTime">Data zapisana jak w ZIP. Gra porównuje właśnie tę liczbę.</param>
/// <param name="Position">Położenie w archiwum. Dla plików luzem nie ma znaczenia.</param>
public sealed record ResourceVersion(ResourceSource Source, uint DosTime, long Size, long Position = 0)
{
    /// <summary>Data dla człowieka albo null, gdy zapis jest nieprawidłowy.</summary>
    public DateTime? Modified
    {
        get
        {
            var (date, time) = (DosTime >> 16, DosTime & 0xFFFF);
            var text = $"{1980 + (date >> 9)}-{date >> 5 & 15}-{date & 31} {time >> 11}:{time >> 5 & 63}:{(time & 31) * 2}";
            return DateTime.TryParseExact(text, "yyyy-M-d H:m:s", null, 0, out var modified) ? modified : null;
        }
    }
}

/// <param name="Path">Ścieżka w grze, z ukośnikami /.</param>
/// <param name="Versions">Wersje od wygrywającej. Zawsze jest co najmniej jedna.</param>
public sealed record ResourceFile(string Path, ResourceKind Kind, IReadOnlyList<ResourceVersion> Versions)
{
    public string Name { get; } = System.IO.Path.GetFileName(Path);
    public string Folder { get; } = Path.Contains('/') ? Path[..Path.LastIndexOf('/')] : "";

    /// <summary>Rozszerzenie małymi literami, z kropką, albo pusty tekst.</summary>
    public string Extension { get; } = System.IO.Path.GetExtension(Path).ToLowerInvariant();

    /// <summary>Wersja, którą wczyta gra.</summary>
    public ResourceVersion Winner => Versions[0];
}

/// <summary>Rodzaj zasobu rozpoznany po nazwie, bez czytania zawartości.</summary>
public enum ResourceKind
{
    Model,
    Geometry,
    Texture,
    Material,
    Skeleton,
    Animation,
    Effect,
    Particles,
    Light,
    Sound,
    Interface,
    Text,
    Script,
    Data,
    Other,
}

public enum ResourceSize
{
    Small,
    Medium,
    Large,
}

public enum ResourceOrder
{
    Name,
    Kind,
    Source,
    Versions,
    Size,
}

/// <summary>Miejsce i filtry. Bez tekstu i filtrów wynikiem jest zawartość folderu, inaczej pliki także z podfolderów.</summary>
public sealed record ResourceQuery
{
    /// <summary>Pokazuje tylko pliki, które mają wersję w tym źródle.</summary>
    public ResourceSource? Source { get; init; }
    public string Folder { get; init; } = "";

    /// <summary>Szuka w całym źródle zamiast w folderze i podfolderach.</summary>
    public bool WholeSource { get; init; }

    /// <summary>Słowa oddzielone spacją. Każde musi być w ścieżce.</summary>
    public string Text { get; init; } = "";
    public ResourceKind? Kind { get; init; }
    public string? Extension { get; init; }

    /// <summary>Źródło wygrywającej wersji.</summary>
    public ResourceSource? Winner { get; init; }
    public ResourceSize? Size { get; init; }
    public bool ManyVersions { get; init; }

    public ResourceOrder Order { get; init; }
    public bool Descending { get; init; }

    public bool HasFilters => Kind is not null || Extension is not null || Winner is not null || Size is not null || ManyVersions;
    public bool IsSearch => HasFilters || !string.IsNullOrWhiteSpace(Text);

    public static ResourceSize SizeOf(long bytes) =>
        bytes < 10 * 1024 ? ResourceSize.Small : bytes < 300 * 1024 ? ResourceSize.Medium : ResourceSize.Large;
}

/// <summary>Wynik zapytania. Liczby przy filtrach mówią, ile plików zostanie po wybraniu danej wartości.</summary>
/// <param name="Folders">Podfoldery, tylko przy zwykłym przeglądaniu.</param>
/// <param name="SearchedCount">Liczba plików w przeszukanym miejscu, przed filtrami.</param>
public sealed record ResourceResult(
    IReadOnlyList<string> Folders,
    IReadOnlyList<ResourceFile> Files,
    int SearchedCount,
    IReadOnlyDictionary<ResourceKind, int> Kinds,
    IReadOnlyDictionary<string, int> Extensions,
    IReadOnlyDictionary<ResourceSource, int> Winners,
    IReadOnlyDictionary<ResourceSize, int> Sizes);
