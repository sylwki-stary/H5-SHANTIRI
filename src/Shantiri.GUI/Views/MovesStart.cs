using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Ekran startowy zakładki Animacje: nowy projekt dla wybranej jednostki i wszystkie dotychczasowe.</summary>
internal sealed class MovesStart : INotifyPropertyChanged
{
    private readonly CoreSession _session;
    private string _suggested = "";

    public MovesStart(CoreSession session)
    {
        _session = session;
        Picker.Changed += SuggestName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Nazwa projektu i plik postaci.</summary>
    public event Action<string, string>? Created;

    // Nowy projekt

    public UnitPicker Picker { get; } = new();

    public string Name
    {
        get;
        set
        {
            field = value;
            Notify();
        }
    } = "";

    public string NameHint => Name.Trim().Length > 0 && !_session.Moves.IsNameFree(Name) ? "Masz już projekt o tej nazwie." : "";
    public bool CanCreate => Picker.Unit is not null && Name.Trim().Length > 0 && NameHint.Length == 0;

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
        Projects = [.. _session.Moves.Items.Reverse().Select(project => new ProjectRow(project.Id, project.Name, Describe(project)))];
        Selected = null;
        SuggestName();
    }

    public void Create()
    {
        if (!CanCreate)
            return;
        var (name, path) = (Name, Picker.Unit!.File.Path);
        Name = _suggested = "";
        Created?.Invoke(name, path);
    }

    private static string Describe(MoveProject project)
    {
        var path = project.Edits.Path;
        var unit = path[(path.LastIndexOf('/') + 1)..].Split(".(")[0];
        var state = project.IsChanged ? ". Ma zmiany, których nie ma w modzie." : project.Saved is { Moves.Count: > 0 } ? ", zapisany w modzie" : "";
        return $"{unit}, {(project.Edits.Moves.Count == 0 ? "bez zmian" : ResourceText.Count(project.Edits.Moves.Count, "zmieniony ruch", "zmienione ruchy", "zmienionych ruchów"))}{state}";
    }

    /// <summary>Podpowiada nazwę, o ile użytkownik nie wpisał własnej.</summary>
    private void SuggestName()
    {
        if (Picker.Chosen is { } unit && (Name.Trim().Length == 0 || Name == _suggested))
            Name = _suggested = _session.Moves.FindFreeName(unit.Name);
        Notify();
    }

    private void Notify() => PropertyChanged?.Invoke(this, new(null));
}
