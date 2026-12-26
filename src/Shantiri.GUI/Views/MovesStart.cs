using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Ekran startowy zakładki Animacje: nowy projekt dla wybranej jednostki i wszystkie dotychczasowe.</summary>
internal sealed class MovesStart(CoreSession session) : INotifyPropertyChanged
{
    private TemplateRow[] _all = [];
    private IResourceLibrary? _library;
    private string? _unit;
    private string _suggested = "";
    private bool _isFilling;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Nazwa projektu i plik postaci.</summary>
    public event Action<string, string>? Created;

    // Nowy projekt

    /// <summary>Szukany tekst w nazwach jednostek.</summary>
    public string Text
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    } = "";

    public IReadOnlyList<TemplateRow> Units { get; private set; } = [];
    public string UnitsText { get; private set; } = "";

    public TemplateRow? Unit
    {
        get => _isFilling ? null : Units.FirstOrDefault(row => row.File.Path == _unit);
        set
        {
            if (value is null || value.File.Path == _unit)
                return;
            _unit = value.File.Path;
            SuggestName();
        }
    }

    public string Name
    {
        get;
        set
        {
            field = value;
            Notify();
        }
    } = "";

    public string NameHint => Name.Trim().Length > 0 && !session.Moves.IsNameFree(Name) ? "Masz już projekt o tej nazwie." : "";
    public bool CanCreate => Unit is not null && Name.Trim().Length > 0 && NameHint.Length == 0;

    // Dotychczasowe projekty

    public IReadOnlyList<ProjectRow> Projects { get; private set; } = [];
    public bool HasProjects => Projects.Count > 0;
    public string ProjectsText => HasProjects ? "" : "Tu będą twoje projekty, także te z zamkniętych zakładek.";

    public ProjectRow? Selected
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(HasSelected)));
        }
    }

    public bool HasSelected => Selected is not null;

    public void Show()
    {
        Projects = [.. session.Moves.Items.Reverse().Select(project => new ProjectRow(project.Id, project.Name, Describe(project)))];
        Selected = null;
        SuggestName();
    }

    public void Follow(IResourceLibrary? library)
    {
        _library = library;
        // Podczas odświeżania typy nie są jeszcze znane, więc lista zostaje.
        if (library is null or { HasLinks: true } || _all.Length == 0)
            _all = [.. (library?.Files ?? []).Where(file => file.ObjectType == "Character").Select(file => new TemplateRow(file, file.ShortName, file.Folder))
                .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)];
        Filter();
    }

    public void Create()
    {
        if (!CanCreate)
            return;
        var name = Name;
        Name = _suggested = "";
        Created?.Invoke(name, _unit!);
    }

    private static string Describe(MoveProject project)
    {
        var path = project.Edits.Path;
        var unit = path[(path.LastIndexOf('/') + 1)..].Split(".(")[0];
        var state = project.IsChanged ? ". Ma zmiany, których nie ma w modzie." : project.Saved is { Moves.Count: > 0 } ? ", zapisany w modzie" : "";
        return $"{unit}, {(project.Edits.Moves.Count == 0 ? "bez zmian" : ResourceText.Count(project.Edits.Moves.Count, "zmieniony ruch", "zmienione ruchy", "zmienionych ruchów"))}{state}";
    }

    private void Filter()
    {
        var words = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Lista gubi na stałe zaznaczenie, które dostała, zanim ma jego pozycję. Dlatego najpierw je oddaje, a dostaje na końcu.
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(Unit)));
        Units = [.. _all.Where(row => words.All(word => row.File.Path.Contains(word, StringComparison.OrdinalIgnoreCase)))];
        PropertyChanged?.Invoke(this, new(nameof(Units)));
        _isFilling = false;
        UnitsText = Units.Count > 0 ? "" : _library is { HasLinks: true } ? "Brak jednostek o tej nazwie." : "Jednostki pojawią się, gdy skończy się odczyt powiązań między plikami.";
        Notify();
    }

    /// <summary>Podpowiada nazwę, o ile użytkownik nie wpisał własnej.</summary>
    private void SuggestName()
    {
        if (_all.FirstOrDefault(row => row.File.Path == _unit) is { } unit && (Name.Trim().Length == 0 || Name == _suggested))
            Name = _suggested = session.Moves.FindFreeName(unit.Name);
        Notify();
    }

    private void Notify() => PropertyChanged?.Invoke(this, new(null));
}
