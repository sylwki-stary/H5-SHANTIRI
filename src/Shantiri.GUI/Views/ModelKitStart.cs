using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Wybór jednostki dla nowego zestawu.</summary>
internal sealed class ModelKitStart(CoreSession session) : INotifyPropertyChanged
{
    private TemplateRow[] _all = [];
    private IResourceLibrary? _library;
    private string? _selected;
    private string _suggested = "";
    private bool _isFilling;
    private Task<ModelCopy?> _copy = Task.FromResult<ModelCopy?>(null); // Wersja z moda dla zaznaczonej jednostki.

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Plik jednostki, nazwa zestawu i wersja modelu z moda, od której ma zacząć. Bez niej zaczyna od oryginału z gry.</summary>
    public event Action<ResourceFile, string, Task<ModelCopy?>>? Created;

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
            FindCopy();
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    /// <summary>Zaznaczona jednostka ma w modzie model zapisany przez SHANTIRI, więc jest z czego wybierać.</summary>
    public bool HasCopy => Selected is not null && _copy is { IsCompletedSuccessfully: true, Result: not null };

    /// <summary>Zestaw ma zacząć od wersji z moda.</summary>
    public bool IsFromMod
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(null));
        }
    } = true;

    public bool IsFromGame
    {
        get => !IsFromMod;
        set => IsFromMod = !value;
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
        FindCopy();
        Filter();
    }

    public void Create()
    {
        if (CanCreate)
            Created?.Invoke(Selected!.File, Name.Trim(), IsFromMod ? _copy : Task.FromResult<ModelCopy?>(null));
    }

    private async void FindCopy()
    {
        IsFromMod = true;
        if (session.ModelDesigner is not { } designer || _library is not { HasLinks: true } library || _selected is null || library.GetFile(_selected) is not { } file)
        {
            _copy = Task.FromResult<ModelCopy?>(null);
            return;
        }
        var copy = _copy = Task.Run(() => designer.FindModel(library, file) is { } model ? designer.FindCopy(library, model) : null);
        // Przyczynę błędu pokaże dopiero tworzenie zestawu.
        await ((Task)copy).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        if (copy == _copy)
            PropertyChanged?.Invoke(this, new(null));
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
