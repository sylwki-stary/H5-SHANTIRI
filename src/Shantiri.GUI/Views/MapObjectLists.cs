using System.ComponentModel;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Szablon na liście.</summary>
internal sealed record TemplateRow(ResourceFile File, string Name, string Info)
{
    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}, {Info}";
}

/// <summary>Obiekty mapy z gry, z których można zrobić własny, i te już zapisane.</summary>
internal sealed class TemplateList : INotifyPropertyChanged
{
    private static readonly FilterOption Own = new("Twoje obiekty", null);

    private IResourceLibrary? _library;
    private TemplateRow[] _all = [];
    private string? _selected;
    private int _reading;
    private bool _isFilling;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Użytkownik wybrał szablon.</summary>
    public event Action<TemplateRow>? Picked;

    /// <summary>Typy, które są w grze.</summary>
    public IReadOnlyList<FilterOption> Kinds { get; private set; } = [];

    public FilterOption? Kind
    {
        get;
        set
        {
            // Przy wymianie listy pole wyboru zgłasza na chwilę brak wyboru.
            if (value is null || value == field)
                return;
            field = value;
            Read();
        }
    }

    public string Text
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    } = "";

    public IReadOnlyList<TemplateRow> Rows { get; private set; } = [];

    public TemplateRow? Selected
    {
        get => _isFilling ? null : Rows.FirstOrDefault(row => row.File.Path == _selected);
        set
        {
            if (value is null || value.File.Path == _selected)
                return;
            _selected = value.File.Path;
            Picked?.Invoke(value);
        }
    }

    /// <summary>Dlaczego lista jest pusta.</summary>
    public string EmptyText { get; private set; } = "";

    public void Show(IResourceLibrary? library)
    {
        _library = library;
        var counts = (library?.Files ?? []).Where(file => MapObjectType.Find(file.ObjectType) is not null).GroupBy(file => MapObjectDesign.IsOwnFile(file) ? "" : file.ObjectType!)
            .ToDictionary(group => group.Key, group => group.Count());
        var old = Kind;
        Kinds =
        [
            .. counts.ContainsKey("") ? (FilterOption[])[Own] : [],
            .. MapObjectType.All.Where(type => counts.ContainsKey(type.Name)).Select(type => new FilterOption($"{type.Title} ({counts[type.Name]:N0})", type.Name)),
        ];
        PropertyChanged?.Invoke(this, new(nameof(Kinds)));
        Kind = Kinds.FirstOrDefault(kind => kind.Value == old?.Value && old is not null) ?? Kinds.FirstOrDefault(kind => kind.Value is not null);
        Read();
    }

    /// <summary>Nazwy są w osobnych plikach, więc lista najpierw ma nazwy plików, a po chwili te z gry.</summary>
    private async void Read()
    {
        var reading = ++_reading;
        ResourceFile[] files = _library is null || Kind is not { } kind ? []
            : [.. _library.Files.Where(file => kind.Value is null ? MapObjectDesign.IsOwnFile(file) : file.ObjectType == (string)kind.Value && !MapObjectDesign.IsOwnFile(file))];
        ShowRows([.. files.Select(file => new TemplateRow(file, file.ShortName, file.Folder))]);
        if (files.Length == 0)
            return;
        var library = _library!;
        TemplateRow[] named = await Task.Run(() => files.AsParallel().AsOrdered().Select(file => new TemplateRow(file, ReadName(library, file), file.Name)).ToArray());
        if (reading == _reading)
            ShowRows(named);
    }

    private void ShowRows(TemplateRow[] rows)
    {
        _all = [.. rows.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)];
        EmptyText = _library is { HasLinks: true } ? Kinds.Count == 0 ? "Gra nie ma obiektów mapy, od których można zacząć." : "Brak obiektów o tej nazwie."
            : "Obiekty pojawią się, gdy skończy się odczyt powiązań między plikami.";
        Filter();
    }

    public static string ReadName(IResourceLibrary library, ResourceFile file)
    {
        try
        {
            return MapObjectDesign.ReadText(library, library.ReadObject(file), 0) is { Length: > 0 } name ? name.ReplaceLineEndings(" ") : file.ShortName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return file.ShortName;
        }
    }

    private void Filter()
    {
        var words = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Rows = [.. _all.Where(row => words.All(word => row.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || row.File.Path.Contains(word, StringComparison.OrdinalIgnoreCase)))];
        // Lista gubi na stałe zaznaczenie, które dostała, zanim ma jego pozycję. Dlatego najpierw je oddaje, a dostaje na końcu.
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
        PropertyChanged?.Invoke(this, new(nameof(Rows)));
        _isFilling = false;
        PropertyChanged?.Invoke(this, new(null));
    }
}

/// <summary>Zasoby gry, które pasują do jednego miejsca w obiekcie.</summary>
internal sealed class AssetList : INotifyPropertyChanged
{
    private BlockRow[] _all = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Użytkownik wybrał klocek.</summary>
    public event Action<ResourceFile>? Picked;

    /// <summary>Spis dla miniatur.</summary>
    public IResourceLibrary? Library { get; private set; }

    /// <summary>Typ pasujących zasobów.</summary>
    public string? Type { get; private set; }

    /// <summary>Plik, który jest teraz w obiekcie, albo null.</summary>
    public ResourceFile? Current { get; private set; }

    public string Text
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    } = "";

    /// <summary>Pliki odłożone do projektu.</summary>
    public IReadOnlySet<string> Collected { get; private set; } = new HashSet<string>();

    /// <summary>Lista ma tylko pliki odłożone do projektu.</summary>
    public bool OnlyCollected
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    }

    public IReadOnlyList<BlockRow> Rows { get; private set; } = [];
    public string EmptyText => OnlyCollected ? "Projekt nie ma pasujących elementów. Dodaj je w zasobach albo odznacz „Tylko elementy projektu”." : "Gra nie ma pasujących zasobów o tej nazwie.";
    public bool IsEmpty => Rows.Count == 0;

    public BlockRow? Selected
    {
        get => Current is null ? null : Rows.FirstOrDefault(row => row.File == Current);
        set
        {
            if (value is not null && value.File != Current)
                Picked?.Invoke(value.File);
        }
    }

    public void Show(IResourceLibrary library, string type, ResourceFile? current)
    {
        Current = current;
        if (Library == library && Type == type)
        {
            PropertyChanged?.Invoke(this, new(nameof(Selected)));
            return;
        }
        if (Type != type)
            Text = "";
        (Library, Type) = (library, type);
        _all = [.. library.Files.Where(file => file.ObjectType == type).Select(file => new BlockRow(file)).OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)];
        Filter();
    }

    public void Collect(IEnumerable<string> paths)
    {
        Collected = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (OnlyCollected)
            Filter();
    }

    private void Filter()
    {
        var words = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Lista gubi zaznaczenie, które przychodzi razem z nowymi pozycjami, więc najpierw traci stare, a na końcu dostaje nowe.
        var current = Current;
        Current = null;
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
        Rows = [.. _all.Where(row => (!OnlyCollected || Collected.Contains(row.Path)) && words.All(word => row.Path.Contains(word, StringComparison.OrdinalIgnoreCase)))];
        PropertyChanged?.Invoke(this, new(nameof(Rows)));
        Current = current;
        PropertyChanged?.Invoke(this, new(null));
    }
}

/// <summary>Plik odłożony do projektu.</summary>
/// <param name="File">Null, gdy gra nie ma już tego pliku.</param>
/// <param name="Slot">Miejsce, do którego pasuje, albo null.</param>
internal sealed record ShelfRow(string Path, ResourceFile? File, MapObjectSlot? Slot)
{
    public string Name => File?.ShortName ?? Path[(Path.LastIndexOf('/') + 1)..];
    public string Icon => File is null ? "IconFile" : ResourceText.Icon(File.Kind);
    public string Info => File is null ? "gra nie ma tego pliku" : Slot is null ? $"{ResourceText.Kind(File.Kind)}, tylko do oglądania" : Slot.Title;

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}, {Info}";
}
