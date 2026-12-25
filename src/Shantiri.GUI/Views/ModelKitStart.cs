using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Wybór jednostki dla nowego zestawu.</summary>
internal sealed class ModelKitStart : INotifyPropertyChanged
{
    private TemplateRow[] _all = [];
    private IResourceLibrary? _library;
    private string? _selected;
    private string _suggested = "";
    private bool _isFilling;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Plik jednostki i nazwa zestawu.</summary>
    public event Action<ResourceFile, string>? Created;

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
    public string EmptyText { get; private set; } = "";

    public TemplateRow? Selected
    {
        get => _isFilling ? null : Rows.FirstOrDefault(row => row.File.Path == _selected);
        set
        {
            if (value is null || value.File.Path == _selected)
                return;
            _selected = value.File.Path;
            if (Name.Trim().Length == 0 || Name == _suggested)
                Name = _suggested = value.Name;
            Problem = "";
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public string Name
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(null));
        }
    } = "";

    public string Problem
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Problem)));
        }
    } = "";

    public bool CanCreate => Selected is not null && Name.Trim().Length > 0;

    public void Show(IResourceLibrary? library)
    {
        _library = library;
        _all = [.. (library?.Files ?? []).Where(file => file.ObjectType == "Character").Select(file => new TemplateRow(file, file.ShortName, file.Folder))
            .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)];
        Filter();
    }

    public void Create()
    {
        if (CanCreate)
            Created?.Invoke(Selected!.File, Name.Trim());
    }

    /// <summary>Zaznacza jednostkę, którą wskazał inny widok.</summary>
    public void Select(ResourceFile file)
    {
        Text = "";
        Selected = Rows.FirstOrDefault(row => row.File.Path == file.Path);
    }

    private void Filter()
    {
        var words = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Lista gubi na stałe zaznaczenie, które dostała, zanim ma jego pozycję. Dlatego najpierw je oddaje, a dostaje na końcu.
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
        Rows = [.. _all.Where(row => words.All(word => row.File.Path.Contains(word, StringComparison.OrdinalIgnoreCase)))];
        PropertyChanged?.Invoke(this, new(nameof(Rows)));
        _isFilling = false;
        EmptyText = Rows.Count > 0 ? "" : _library is { HasLinks: true } ? "Brak jednostek o tej nazwie." : "Jednostki pojawią się, gdy skończy się odczyt powiązań między plikami.";
        PropertyChanged?.Invoke(this, new(null));
    }
}
