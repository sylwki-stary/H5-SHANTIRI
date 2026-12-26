namespace Shantiri.Core;

/// <summary>
/// To, co program pamięta o pracy użytkownika do następnego uruchomienia: otwarte obiekty, ostatnie i ulubione pliki, układ okna i przeglądarkę.
/// Pliki są zapisane ścieżką w grze, więc po zmianie folderu gry wskazują te same zasoby.
/// </summary>
public sealed record Workspace
{
    /// <summary>Każda karta trzyma w pamięci swój model, a mapa zajmuje jej dużo.</summary>
    public const int MaxTabs = 40;
    public const int MaxRecent = 100;

    /// <summary>Obiekty otwarte w kartach, w kolejności kart.</summary>
    public IReadOnlyList<string> Tabs { get; init; } = [];
    public string? CurrentTab { get; init; }

    /// <summary>Od ostatnio oglądanego.</summary>
    public IReadOnlyList<string> Recent { get; init; } = [];
    public IReadOnlyList<string> Favorites { get; init; } = [];

    /// <summary>Widok, w którym zamknięto program.</summary>
    public string? View { get; init; }
    public WindowPlace? Window { get; init; }

    /// <summary>Szerokości i wysokości paneli oraz kolumn.</summary>
    public IReadOnlyDictionary<string, double> Sizes { get; init; } = new Dictionary<string, double>();
    public BrowserState Browser { get; init; } = new();

    /// <summary>Pliki z edytora, z których użytkownik się wycofał, i data ich zapisu. Podgląd pokazuje wtedy oryginał, dopóki plik się nie zmieni.</summary>
    public IReadOnlyDictionary<string, DateTime> SetAside { get; init; } = new Dictionary<string, DateTime>();

    /// <summary>Otwiera kartę albo przechodzi do już otwartej. Gdy kart jest za dużo, zamyka najdawniej oglądaną.</summary>
    public Workspace Open(string path)
    {
        string[] recent = [path, .. Without(Recent, path).Take(MaxRecent - 1)];
        string[] tabs = Has(Tabs, path) ? [.. Tabs] : [.. Tabs, path];
        while (tabs.Length > MaxTabs)
            tabs = [.. Without(tabs, tabs.Where(tab => !Same(tab, path)).MaxBy(tab => Age(recent, tab))!)];
        return this with { Tabs = tabs, CurrentTab = tabs.First(tab => Same(tab, path)), Recent = recent };
    }

    /// <summary>Po zamknięciu bieżącej karty widać jej prawą sąsiadkę, a gdy jej nie ma, lewą.</summary>
    public Workspace Close(string path)
    {
        var index = Tabs.ToList().FindIndex(tab => Same(tab, path));
        if (index < 0)
            return this;
        string[] tabs = [.. Without(Tabs, path)];
        return this with { Tabs = tabs, CurrentTab = Same(CurrentTab, path) ? tabs.ElementAtOrDefault(Math.Min(index, tabs.Length - 1)) : CurrentTab };
    }

    public Workspace CloseOthers(string path) => this with { Tabs = [.. Tabs.Where(tab => Same(tab, path))], CurrentTab = path };

    public bool IsFavorite(string? path) => path is not null && Has(Favorites, path);

    public Workspace ToggleFavorite(string path) =>
        this with { Favorites = IsFavorite(path) ? [.. Without(Favorites, path)] : [.. Favorites, path] };

    // Gra nie rozróżnia wielkości liter w ścieżkach.
    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Has(IEnumerable<string> paths, string path) => paths.Contains(path, StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Without(IEnumerable<string> paths, string path) => paths.Where(other => !Same(other, path));

    private static int Age(string[] recent, string path) =>
        Array.FindIndex(recent, other => Same(other, path)) is >= 0 and var index ? index : int.MaxValue;
}

/// <summary>Położenie okna przed zmaksymalizowaniem.</summary>
public sealed record WindowPlace(double Left, double Top, double Width, double Height, bool IsMaximized);

/// <summary>Ostatnie miejsce, sortowanie i filtry przeglądarki. Szukanego tekstu tu nie ma: po starcie zwykle szuka się czegoś innego.</summary>
public sealed record BrowserState
{
    /// <summary>Nazwa źródła albo null, gdy cała gra.</summary>
    public string? Source { get; init; }
    public string Folder { get; init; } = "";
    public ResourceOrder Order { get; init; }
    public bool Descending { get; init; }
    public bool ShowsTiles { get; init; }
    public bool HidesInspector { get; init; }
    public ResourceKind? Kind { get; init; }
    public string? ObjectType { get; init; }
    public string? Extension { get; init; }
    public ResourceSize? Size { get; init; }
    public bool ManyVersions { get; init; }
    public bool MissingLinks { get; init; }
}
