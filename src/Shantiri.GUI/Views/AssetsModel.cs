using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Miejsce w przeglądarce: całość gry (Source równe null) albo jedno źródło, i folder w nim.</summary>
internal sealed record ResourceLocation(ResourceSource? Source, string Folder)
{
    public static string RootName(ResourceSource? source) => source?.Name ?? "Zasoby gry";

    public string Name => Folder.Length == 0 ? RootName(Source) : Folder[(Folder.LastIndexOf('/') + 1)..];

    public ResourceLocation? Parent => Folder.Length == 0 ? null
        : this with { Folder = Folder.Contains('/') ? Folder[..Folder.LastIndexOf('/')] : "" };

    public ResourceLocation Child(string name) => this with { Folder = Folder.Length == 0 ? name : $"{Folder}/{name}" };

    /// <summary>Droga od korzenia do tego miejsca, razem z nim.</summary>
    public IEnumerable<ResourceLocation> Path => (Parent?.Path ?? []).Append(this);
}

/// <summary>Gałąź drzewa. Podfoldery powstają dopiero wtedy, gdy drzewo o nie zapyta.</summary>
internal sealed class FolderNode(ResourceLocation location, IResourceLibrary library) : INotifyPropertyChanged
{
    private IReadOnlyList<FolderNode>? _children;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ResourceLocation Location => location;
    public string Name => location.Name;
    public string Icon => location.Folder.Length > 0 ? "IconFolder" : location.Source is null ? "IconAssets" : "IconArchive";

    public IReadOnlyList<FolderNode> Children => _children ??=
        [.. library.GetFolders(location.Source, location.Folder).Select(name => new FolderNode(location.Child(name), library))];

    public bool IsExpanded
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
        }
    }

    public bool IsSelected
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
        }
    }
}

/// <summary>Wiersz listy: folder (File równe null) albo plik.</summary>
/// <param name="Detail">Folder pliku, tylko w wynikach szukania.</param>
internal sealed record ResourceRow(ResourceLocation Location, ResourceFile? File, string? Detail)
{
    /// <summary>Plik, który można otworzyć w widoku Obiekt.</summary>
    public bool IsObject => File is not null && ResourceText.IsViewable(File);

    public string Name => File?.Name ?? Location.Name;
    public string Icon => File is null ? "IconFolder" : ResourceText.Icon(File.Kind);
    public string Kind => File is null ? "Folder" : ResourceText.Kind(File.Kind);
    public string Source => File?.Winner.Source.Name ?? "";
    public string Versions => File?.Versions.Count.ToString() ?? "";
    public string Size => File is null ? "" : ResourceText.Size(File.Winner.Size);
}

/// <summary>Pozycja listy filtra. Równość zależy tylko od wartości, więc nowa liczba plików nie gubi wyboru.</summary>
internal sealed class FilterOption(string label, object? value)
{
    public object? Value => value;
    public override string ToString() => label;
    public override bool Equals(object? other) => other is FilterOption option && Equals(option.Value, value);
    public override int GetHashCode() => value?.GetHashCode() ?? 0;
}

internal sealed class FilterChoice(string anyLabel, Action changed) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<FilterOption> Options { get; private set; } = [new(anyLabel, null)];

    public FilterOption Selected
    {
        get;
        set
        {
            // Lista rozwijana podaje null, gdy właśnie wymienia pozycje.
            if (value is null || field.Equals(value))
                return;
            field = value;
            PropertyChanged?.Invoke(this, new(null));
            changed();
        }
    } = new(anyLabel, null);

    public bool IsActive => Selected.Value is not null;

    public void Clear() => Selected = Options[0];

    /// <summary>Przywraca wybór, którego może jeszcze nie być na liście.</summary>
    public void Restore(FilterOption option)
    {
        if (!Options.Contains(option))
        {
            Options = [Options[0], option];
            PropertyChanged?.Invoke(this, new(nameof(Options)));
        }
        Selected = option;
        PropertyChanged?.Invoke(this, new(nameof(Selected))); // Pole wyboru gubi zaznaczenie, gdy lista się zmienia.
    }

    public void Restore(object? value, string label)
    {
        if (value is not null)
            Restore(new FilterOption(label, value));
    }

    public void Show<T>(IReadOnlyDictionary<T, int> counts, Func<T, string> label) where T : notnull
    {
        var options = counts
            .Select(entry => (Text: label(entry.Key), entry.Key, entry.Value))
            // Wybrana wartość zostaje na liście, nawet gdy nic już do niej nie pasuje.
            .Concat(Selected.Value is T chosen && !counts.ContainsKey(chosen) ? [(label(chosen), chosen, 0)] : [])
            .OrderBy(entry => entry.Text, StringComparer.CurrentCultureIgnoreCase)
            .Select(entry => new FilterOption($"{entry.Text} ({entry.Value:N0})", entry.Key));
        Options = [new(anyLabel, null), .. options];
        PropertyChanged?.Invoke(this, new(nameof(Options)));
    }
}

/// <summary>Miejsce w historii programu: folder razem z szukaniem, filtrami i zaznaczonym plikiem.</summary>
internal sealed record BrowserPlace(ResourceLocation Location, string Text, bool InTexts, int Scope, bool ManyVersions, bool MissingLinks,
    FilterOption Kind, FilterOption ObjectType, FilterOption Extension, FilterOption Winner, FilterOption Size, string? SelectedPath);

/// <summary>Stan przeglądarki: miejsce, filtry, wynik i zaznaczenie.</summary>
internal sealed class AssetsModel : INotifyPropertyChanged
{
    // Przy przewijaniu listy strzałkami nie czytamy każdego pliku po drodze.
    private const int PreviewDelay = 80;

    // Inspektor jest wąski, więc wystarcza mniejszy poziom dużej tekstury.
    private const int PreviewPixels = 512;

    private const int CopyProblemsShown = 5;

    private readonly CoreSession _session;
    private IResourceLibrary? _library;
    private CancellationTokenSource _searching = new();
    private bool _quiet;
    private string? _pathToSelect;
    private CancellationTokenSource _previewing = new();
    private CancellationTokenSource? _copying;
    private bool _refreshesPreview;
    private BrowserState? _restored;

    public AssetsModel(CoreSession session)
    {
        _session = session;
        Sound = new(session);
        Kind = new("Rodzaj: wszystkie", Refresh);
        ObjectType = new("Typ XDB: wszystkie", Refresh);
        Extension = new("Typ pliku: wszystkie", Refresh);
        Winner = new("Źródło: wszystkie", Refresh);
        Size = new("Rozmiar: dowolny", Refresh);
        RestoreFilters(session.Workspace.Browser);
        session.PropertyChanged += (_, _) => TakeLibrary();
        TakeLibrary();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Zaraz zmieni się folder. Historia programu może jeszcze zapamiętać <see cref="Place"/>.</summary>
    public event Action? Leaving;

    /// <summary>Użytkownik przeszedł do innego folderu.</summary>
    public event Action? Moved;

    public IReadOnlyList<FolderNode> Roots { get; private set; } = [];
    public ResourceLocation Location { get; private set; } = new(null, "");
    public IReadOnlyList<ResourceLocation> Crumbs => [.. Location.Path];
    public bool CanGoUp => Location.Parent is not null;

    public FilterChoice Kind { get; }
    public FilterChoice ObjectType { get; }
    public FilterChoice Extension { get; }
    public FilterChoice Winner { get; }
    public FilterChoice Size { get; }

    public string Text
    {
        get;
        set => Change(ref field, value);
    } = "";

    /// <summary>0: folder i podfoldery, 1: całe źródło.</summary>
    public int Scope
    {
        get;
        set => Change(ref field, value);
    }

    public bool ManyVersions
    {
        get;
        set => Change(ref field, value);
    }

    /// <summary>Szuka także w treści tekstów i skryptów.</summary>
    public bool InTexts
    {
        get;
        set => Change(ref field, value);
    }

    public bool MissingLinks
    {
        get;
        set => Change(ref field, value);
    }

    /// <summary>Filtry, które zależą od zawartości plików XDB, działają dopiero po jej odczytaniu.</summary>
    public bool HasLinks => _library is { HasLinks: true };

    public ResourceOrder Order { get; private set; }
    public bool Descending { get; private set; }

    public IResourceLibrary? Library => _library;

    public IReadOnlyList<ResourceRow> Rows { get; private set; } = [];
    public string Status { get; private set; } = "";
    public string? EmptyText { get; private set; }
    public bool CanClear => CreateQuery().IsSearch;

    public ResourceRow? Selected
    {
        get;
        set
        {
            if (field?.File != value?.File || _refreshesPreview)
                ShowPreview(value?.File);
            _refreshesPreview = false;
            field = value;
            Notify(nameof(Selected));
            Notify(nameof(Details));
            Notify(nameof(CanOpenSelected));
            Notify(nameof(CanRevealSelected));
            Notify(nameof(IsFavorite));
            Notify(nameof(CanBeFavorite));
            RefreshProject();
        }
    }

    public bool CanOpenSelected => Selected is { } row && (row.File is null || row.IsObject);
    public bool CanRevealSelected => Selected?.File is not null && CanClear;

    /// <summary>Obraz i opis zaznaczonego pliku. Null, gdy jeszcze się wczytuje albo nie ma czego pokazać.</summary>
    public ContentPreview? Preview { get; private set; }

    public BitmapSource? PreviewImage { get; private set; }

    public SoundPreview Sound { get; }

    /// <summary>Co stało się z ostatnim zapisem kopii.</summary>
    public string CopyText { get; private set; } = "";
    public bool IsCopying => _copying is not null;

    public ResourceDetails Details => new(Selected, Location, _library, _session.AreLinksLoading);

    /// <summary>Ile plików widać w ręcznie wybranej wersji.</summary>
    public string ChosenText => $"Pliki z ręcznie wybraną wersją: {_session.ChosenVersions:N0}";
    public bool HasChosen => _session.ChosenVersions > 0;

    /// <summary>Pokazuje inną wersję zaznaczonego pliku, tutaj i wszędzie, gdzie widać ten plik.</summary>
    public void ChooseVersion(ResourceVersion version)
    {
        if (Selected?.File is { } file && version != file.Shown)
            _session.ChooseVersion(file, version);
    }

    public void ClearChosenVersions()
    {
        // Zaznaczony plik może używać innego, który właśnie wraca do wersji z gry.
        _refreshesPreview = true;
        _session.ClearChosenVersions();
    }

    public BrowserPlace Place => new(Location, Text, InTexts, Scope, ManyVersions, MissingLinks,
        Kind.Selected, ObjectType.Selected, Extension.Selected, Winner.Selected, Size.Selected, Selected?.File?.Path);

    /// <summary>Wraca do miejsca z historii programu.</summary>
    public void Restore(BrowserPlace place)
    {
        _quiet = true;
        (Text, InTexts, Scope, ManyVersions, MissingLinks) = (place.Text, place.InTexts, place.Scope, place.ManyVersions, place.MissingLinks);
        Kind.Restore(place.Kind);
        ObjectType.Restore(place.ObjectType);
        Extension.Restore(place.Extension);
        Winner.Restore(place.Winner);
        Size.Restore(place.Size);
        _quiet = false;
        _pathToSelect = place.SelectedPath;
        MoveTo(FindNearest(place.Location));
    }

    /// <summary>Stan do zapamiętania na następne uruchomienie.</summary>
    /// <param name="previous">Ustawienia, które zna tylko widok.</param>
    public BrowserState Save(BrowserState previous) => _restored ?? previous with
    {
        Source = Location.Source?.Name,
        Folder = Location.Folder,
        Order = Order,
        Descending = Descending,
        Kind = (ResourceKind?)Kind.Selected.Value,
        ObjectType = (string?)ObjectType.Selected.Value,
        Extension = (string?)Extension.Selected.Value,
        Size = (ResourceSize?)Size.Selected.Value,
        ManyVersions = ManyVersions,
        MissingLinks = MissingLinks,
    };

    /// <summary>Folder musi poczekać na pierwszy spis plików.</summary>
    private void RestoreFilters(BrowserState state)
    {
        _quiet = true;
        (Order, Descending, ManyVersions, MissingLinks) = (state.Order, state.Descending, state.ManyVersions, state.MissingLinks);
        Kind.Restore(state.Kind, state.Kind is { } kind ? ResourceText.Kind(kind) : "");
        ObjectType.Restore(state.ObjectType, state.ObjectType ?? "");
        Extension.Restore(state.Extension, state.Extension is { } extension ? ResourceText.Extension(extension) : "");
        Size.Restore(state.Size, state.Size is { } size ? ResourceText.SizeRange(size) : "");
        _quiet = false;
        _restored = state;
    }

    public bool IsFavorite => _session.Workspace.IsFavorite(Selected?.File?.Path);
    public bool CanBeFavorite => Selected?.File is not null;

    public void ToggleFavorite()
    {
        if (Selected?.File is { } file)
            _session.Workspace = _session.Workspace.ToggleFavorite(file.Path);
        Notify(nameof(IsFavorite));
    }

    /// <summary>Co zrobi przycisk projektu z zaznaczonym plikiem.</summary>
    public string ProjectText => _session.Projects.Current is not { } project ? "Utwórz projekt, żeby odkładać pliki"
        : Selected?.File is { } file && project.HasAsset(file.Path) ? $"Usuń z projektu „{project.Name}”" : $"Dodaj do projektu „{project.Name}”";

    public void RefreshProject() => Notify(nameof(ProjectText));

    /// <summary>Odkłada zaznaczony plik do projektu albo go z niego zdejmuje. False, gdy nie ma otwartego projektu.</summary>
    public bool ToggleProject()
    {
        if (_session.Projects.Current is not { } project)
            return false;
        if (Selected?.File is { } file)
            _session.Projects = _session.Projects.ToggleAsset(project.Id, file.Path);
        RefreshProject();
        return true;
    }

    public void GoTo(ResourceLocation location)
    {
        if (location == Location)
            return;
        Leaving?.Invoke();
        MoveTo(location);
        Moved?.Invoke();
    }

    public void GoUp()
    {
        if (Location.Parent is { } parent)
            GoTo(parent);
    }

    /// <summary>Pokazuje plik w jego folderze i zdejmuje filtry, które mogłyby go ukryć.</summary>
    /// <param name="source">Źródło, w którym zostaje przeglądarka, albo null, gdy cała gra.</param>
    public void Reveal(ResourceFile file, ResourceSource? source)
    {
        var location = new ResourceLocation(source, file.Folder);
        Leaving?.Invoke();
        _pathToSelect = file.Path;
        ClearFilters(refresh: false);
        MoveTo(location);
        Moved?.Invoke();
    }

    /// <summary>Jak wyżej, dla ścieżki z innego widoku.</summary>
    public void Reveal(string path)
    {
        if (_library?.GetFile(path) is { } file)
            Reveal(file, null);
    }

    public void ClearFilters() => ClearFilters(refresh: true);

    public void SearchEverywhere() => Scope = 1;

    public void Reload() => _session.RefreshGameFolder();

    public void SortBy(ResourceOrder order)
    {
        Descending = order == Order && !Descending;
        Order = order;
        Notify(nameof(Order));
        Refresh();
    }

    /// <summary>Dlaczego nie wolno tam zapisać kopii, albo null, gdy wolno.</summary>
    public string? CheckTarget(string path) => _session.GameFolder is { } game && game.Contains(path)
        ? "Kopii nie zapisuje się w folderze gry, bo mogłyby zastąpić jej pliki. Wybierz inny folder." : null;

    public Task SaveCopyAsync(ResourceFile file, ResourceVersion version, string path) => CopyAsync(library =>
    {
        library.SaveCopy(file, version, path);
        return $"Zapisano {path}.";
    });

    /// <summary>Zapisuje folder tak, jak widać go w przeglądarce: z całej gry albo z jednego źródła. Filtry nie mają tu znaczenia.</summary>
    public Task SaveFolderAsync(ResourceLocation location, string target)
    {
        var progress = new Progress<int>(count =>
        {
            if (IsCopying && (count < 10 || count % 50 == 0))
                ShowCopyText($"Zapisano {ResourceText.Files(count)}…");
        });
        return CopyAsync(library =>
        {
            var summary = library.SaveCopies(location.Source, location.Folder, target, progress, _copying!.Token);
            return $"Zapisano {ResourceText.Files(summary.Saved)}{(summary.Saved < summary.Count ? $" z {summary.Count:N0}" : "")} w folderze {summary.Folder}."
                + (summary.Problems.Count == 0 ? "" : $"\nNie zapisano:\n{string.Join('\n', summary.Problems.Take(CopyProblemsShown))}"
                    + (summary.Problems.Count > CopyProblemsShown ? $"\ni jeszcze {summary.Problems.Count - CopyProblemsShown:N0}" : ""));
        });
    }

    public void StopCopying() => _copying?.Cancel();

    private async Task CopyAsync(Func<IResourceLibrary, string> save)
    {
        if (IsCopying || _library is not { } library)
            return;
        _copying = new();
        ShowCopyText("Zapisywanie…");
        string text;
        try
        {
            text = await Task.Run(() => save(library));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            text = $"Nie zapisano kopii. {e.Message}";
        }
        _copying = null;
        ShowCopyText(text);
    }

    private void ShowCopyText(string text)
    {
        CopyText = text;
        Notify(nameof(CopyText));
        Notify(nameof(IsCopying));
    }

    private void ClearFilters(bool refresh)
    {
        _quiet = true;
        Text = "";
        Scope = 0;
        InTexts = false;
        ManyVersions = false;
        MissingLinks = false;
        Kind.Clear();
        ObjectType.Clear();
        Extension.Clear();
        Winner.Clear();
        Size.Clear();
        _quiet = false;
        if (refresh)
            Refresh();
    }

    private void MoveTo(ResourceLocation location)
    {
        Location = location;
        SelectInTree();
        Notify(null);
        Refresh();
    }

    private void TakeLibrary()
    {
        if (_library == _session.PreviewLibrary && _library is not null)
            return;
        // Spis uzupełniony o powiązania albo z inną wybraną wersją ma te same foldery, więc rozwinięte drzewo i historia zostają.
        var sameFolders = _library is not null && _library.Sources == _session.PreviewLibrary?.Sources;
        _library = _session.PreviewLibrary;
        if (sameFolders)
        {
            Notify(null);
            Refresh();
            return;
        }
        if (_library is not null)
        {
            if (_restored is { } state)
                Location = new(_library.Sources.FirstOrDefault(source => source.Name == state.Source), state.Folder);
            _restored = null;
            // Nowy spis ma nowe źródła, także przy tej samej grze. Zostajemy w tym samym folderze, jeśli nadal istnieje.
            Location = FindNearest(Location);
        }
        Roots = _library is null ? [] :
            [.. _library.Sources.Prepend<ResourceSource?>(null).Select(source => new FolderNode(new(source, ""), _library))];
        if (Roots.Count > 0)
            Roots[0].IsExpanded = true;
        SelectInTree();
        Notify(null);
        Refresh();
    }

    private bool Exists(ResourceLocation location) =>
        (location.Source is null || _library!.Sources.Contains(location.Source))
        && (location.Parent is not { } parent
            || _library!.GetFolders(parent.Source, parent.Folder).Contains(location.Name, StringComparer.OrdinalIgnoreCase));

    /// <summary>To miejsce, a gdy już go nie ma, najbliższy folder nad nim.</summary>
    private ResourceLocation FindNearest(ResourceLocation location)
    {
        if (_library is null)
            return location;
        if (location.Source is not null && !_library.Sources.Contains(location.Source))
            return new(null, "");
        while (!Exists(location))
            location = location.Parent!;
        return location;
    }

    private void SelectInTree()
    {
        var node = Roots.FirstOrDefault(root => root.Location.Source == Location.Source);
        foreach (var step in Location.Path.Skip(1))
        {
            if (node is null)
                return;
            node.IsExpanded = true;
            node = node.Children.FirstOrDefault(child => child.Name.Equals(step.Name, StringComparison.OrdinalIgnoreCase));
        }
        if (node is not null)
            node.IsSelected = true;
    }

    private ResourceQuery CreateQuery() => new()
    {
        Source = Location.Source,
        Folder = Location.Folder,
        WholeSource = Scope == 1,
        Text = Text,
        InTexts = InTexts,
        Kind = (ResourceKind?)Kind.Selected.Value,
        ObjectType = (string?)ObjectType.Selected.Value,
        Extension = (string?)Extension.Selected.Value,
        Winner = (ResourceSource?)Winner.Selected.Value,
        Size = (ResourceSize?)Size.Selected.Value,
        ManyVersions = ManyVersions,
        MissingLinks = MissingLinks,
        Order = Order,
        Descending = Descending,
    };

    /// <summary>Szuka w tle. Nowsze zapytanie zastępuje poprzednie, a do tego czasu widać stary wynik.</summary>
    private async void Refresh()
    {
        if (_quiet)
            return;
        _searching.Cancel();
        _searching = new();
        var cancellation = _searching.Token;
        if (_library is not { } library)
        {
            Rows = [];
            Selected = null;
            (Status, EmptyText) = ("", _session.IsLibraryLoading ? "Wczytywanie spisu plików…" : "Nie udało się odczytać plików gry.");
            Notify(null);
            return;
        }

        var (query, location) = (CreateQuery(), Location);
        ResourceResult result;
        ResourceRow[] rows;
        try
        {
            (result, rows) = await Task.Run(() =>
            {
                var found = library.Find(query, cancellation);
                return (found, CreateRows(found, query, location));
            }, cancellation);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cancellation.IsCancellationRequested)
            return;

        var selectedPath = _pathToSelect ?? Selected?.File?.Path;
        _pathToSelect = null;
        Rows = rows;
        Selected = selectedPath is null ? null : rows.FirstOrDefault(row => row.File?.Path == selectedPath);
        Kind.Show(result.Kinds, ResourceText.Kind);
        ObjectType.Show(result.ObjectTypes, type => type);
        Extension.Show(result.Extensions, ResourceText.Extension);
        Winner.Show(result.Winners, source => source.Name);
        Size.Show(result.Sizes, ResourceText.SizeRange);
        Status = query.IsSearch
            ? $"Znaleziono {ResourceText.Files(result.Files.Count)} z {result.SearchedCount:N0} {Where(query, location)}"
            : string.Join(", ", new[]
            {
                result.Folders.Count > 0 ? ResourceText.Folders(result.Folders.Count) : null,
                ResourceText.Files(result.Files.Count),
            }.OfType<string>());
        EmptyText = rows.Length > 0 ? null : _session.AreLinksLoading && (query.ObjectType is not null || query.MissingLinks) ? "Trwa odczyt powiązań. Wynik pojawi się po jego zakończeniu."
            : query.IsSearch ? "Nic nie pasuje do wyszukiwania i filtrów." : "Ten folder jest pusty.";
        Notify(null);
    }

    private async void ShowPreview(ResourceFile? file)
    {
        _previewing.Cancel();
        _previewing = new();
        var cancellation = _previewing.Token;
        SetPreview(null, null);
        if (file is null || _library is not { } library)
            return;
        try
        {
            await Task.Delay(PreviewDelay, cancellation);
            var (preview, image) = await Task.Run(() =>
            {
                var found = ReadPreview(library, file);
                return (found, found?.Texture is { } texture ? ContentPreview.CreateImage(texture, hasAlpha: false) : null);
            }, cancellation);
            if (!cancellation.IsCancellationRequested)
                SetPreview(preview, image);
        }
        catch (OperationCanceledException)
        {
            // Zaznaczono już inny plik.
        }
    }

    private static ContentPreview? ReadPreview(IResourceLibrary library, ResourceFile file)
    {
        try
        {
            return ContentPreview.Read(library, file, file.Extension == ".xdb" ? library.ReadObject(file) : null, PreviewPixels);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(null, "", [], e.Message);
        }
    }

    private void SetPreview(ContentPreview? preview, BitmapSource? image)
    {
        (Preview, PreviewImage) = (preview, image);
        Notify(nameof(Preview));
        Notify(nameof(PreviewImage));
        Sound.Show(preview?.Sound);
    }

    private static string Where(ResourceQuery query, ResourceLocation location) =>
        query.WholeSource || location.Folder.Length == 0
            ? location.Source is null ? "w całej grze" : $"w źródle {location.Source.Name}"
            : "w tym folderze i podfolderach";

    private static ResourceRow[] CreateRows(ResourceResult result, ResourceQuery query, ResourceLocation location) =>
    [
        .. result.Folders.Select(name => new ResourceRow(location.Child(name), null, null)),
        .. result.Files.Select(file => query.IsSearch
            ? new ResourceRow(new(location.Source, file.Folder), file, file.Folder)
            : new ResourceRow(location, file, null)),
    ];

    private void Change<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        Notify(name);
        Refresh();
    }

    private void Notify(string? name) => PropertyChanged?.Invoke(this, new(name)); // null: wszystkie właściwości
}

/// <summary>Treść inspektora dla zaznaczonego wiersza albo bieżącego folderu.</summary>
internal sealed class ResourceDetails(ResourceRow? row, ResourceLocation location, IResourceLibrary? library, bool areLinksLoading)
{
    private const int UsersShown = 50;

    private readonly ResourceLocation _folder = row?.Location ?? location;
    private readonly IReadOnlyList<ResourceFile> _users = row?.File is { } file && library is not null ? library.GetUsers(file) : [];

    public bool IsFile => row?.File is not null;
    public bool IsObject => row is { IsObject: true };
    public bool IsBlock => row?.File is { } file && BlockPalette.IsBlock(file);

    /// <summary>Obiekt mapy, z którego można zrobić własny.</summary>
    public bool IsTemplate => MapObjectType.Find(row?.File?.ObjectType) is not null;
    public string Name => row?.Name ?? location.Name;
    public string Kind => row?.Kind ?? (location.Folder.Length > 0 ? "Folder" : location.Source is null ? "Wszystkie źródła razem" : "Źródło");
    public string? ObjectType => row?.File?.ObjectType is { } type ? $"Typ XDB: {type}" : null;
    public string? Path => row?.File?.Path ?? (_folder.Folder.Length > 0 ? _folder.Folder : _folder.Source?.Path);

    public string? FolderContent => IsFile || library is null ? null
        : $"{ResourceText.Files(library.Find(new() { Source = _folder.Source, Folder = _folder.Folder }).SearchedCount)} razem z podfolderami";

    public object[] Versions => row?.File is not { } file ? [] :
    [
        .. file.Versions.Select((version, index) => new
        {
            version.Source.Name,
            Version = version,
            IsWinner = index == 0,
            IsShown = version == file.Shown,
            Info = $"{version.Modified?.ToString("d MMM yyyy, HH:mm:ss") ?? "bez daty"}, {ResourceText.Size(version.Size)}",
        }),
    ];

    public bool HasManyVersions => row?.File is { Versions.Count: > 1 };

    /// <summary>Uwaga, że podgląd różni się od tego, co wczyta gra.</summary>
    public string? ChosenNote => row?.File is { Chosen: { } chosen } ? $"Podgląd pokazuje wersję ze źródła {chosen.Source.Name}. Gra wczyta wygrywającą." : null;

    public IReadOnlyList<string> Missing => IsFile && library is not null ? library.GetMissing(row!.File!) : [];
    public bool HasMissing => Missing.Count > 0;

    /// <summary>Skrypty i kod gry też wskazują pliki, ale tego program nie sprawdza.</summary>
    public string UsersText =>
        areLinksLoading ? "Trwa odczyt powiązań…"
        : library is not { HasLinks: true } ? "Nie udało się odczytać powiązań."
        : _users.Count == 0 ? "Nie wskazuje go żaden plik XDB."
        : ResourceText.Users(_users.Count) + " XDB:";

    public object[] Users => [.. _users.Take(UsersShown).Select(user => new { user.Name, user.Path, Icon = ResourceText.Icon(user.Kind) })];

    public string? MoreUsers => _users.Count > UsersShown ? $"i jeszcze {ResourceText.Files(_users.Count - UsersShown)}" : null;

    // H5-Render: docs/engine/02-files.md, sekcja 3 i tabela rang.
    public string? Reason => row?.File?.Versions switch
    {
        null => null,
        { Count: 1 } => "To jedyna wersja tego pliku.",
        var versions when versions[0].DosTime == versions[1].DosTime => "Daty są równe. Wygrywa wersja, którą gra wczytuje wcześniej.",
        _ => "Wygrywa najnowsza data.",
    };
}
