using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Projekt na liście ekranu startowego.</summary>
internal sealed record ProjectRow(string Id, string Name, string Info)
{
    public string Icon => "IconMapObject";

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}, {Info}";
}

/// <summary>Ekran startowy projektanta: nowy projekt od czystego pliku, projekt z istniejącego obiektu i wszystkie dotychczasowe.</summary>
internal sealed class MapObjectStart : INotifyPropertyChanged
{
    private readonly CoreSession _session;
    private string _suggested = "";

    public MapObjectStart(CoreSession session)
    {
        _session = session;
        Templates.Picked += row => SuggestName(row.Name);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Nazwa, typ i plik, od którego zaczyna projekt.</summary>
    public event Action<string, string, string?>? Created;

    public IReadOnlyList<MapObjectType> Types => MapObjectType.All;

    public MapObjectType NewType
    {
        get;
        set
        {
            if (value is null)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(NewType)));
        }
    } = MapObjectType.All[0];

    public string NewName
    {
        get;
        set
        {
            field = value;
            Notify();
        }
    } = "";

    public string NewHint => CheckName(NewName);
    public bool CanCreate => NewName.Trim().Length > 0 && NewHint.Length == 0;

    /// <summary>Obiekty z gry i własne, z filtrem typu i wyszukiwarką.</summary>
    public TemplateList Templates { get; } = new();

    public string CopyName
    {
        get;
        set
        {
            field = value;
            Notify();
        }
    } = "";

    public string CopyHint => Templates.Selected is null ? "" : CheckName(CopyName);
    public bool CanCopy => Templates.Selected is not null && CopyName.Trim().Length > 0 && CopyHint.Length == 0;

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
        Projects =
        [
            .. _session.Projects.Items.Reverse().Select(project => new ProjectRow(project.Id, project.Name,
                $"{MapObjectType.Find(project.Type)?.Title ?? project.Type}, {Describe(project)}{(project.Design is null ? "" : ". Ma zmiany, których nie ma w modzie.")}")),
        ];
        Selected = null;
        if (Templates.Selected is { } row)
            SuggestName(row.Name);
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Create()
    {
        if (!CanCreate)
            return;
        var name = NewName;
        NewName = "";
        Created?.Invoke(name, NewType.Name, null);
    }

    public void Copy()
    {
        if (!CanCopy || Templates.Selected is not { File: { ObjectType: { } type } file })
            return;
        var name = CopyName;
        CopyName = _suggested = "";
        Created?.Invoke(name, type, file.Path);
    }

    private static string Describe(MapObjectProject project) => project.Source is not { } source ? "od czystego pliku"
        : source.StartsWith(MapObjectDesign.Folder + "/", StringComparison.OrdinalIgnoreCase) ? "zapisany w modzie" : $"z obiektu {source[(source.LastIndexOf('/') + 1)..]}";

    /// <summary>Podpowiada nazwę, o ile użytkownik nie wpisał własnej.</summary>
    private void SuggestName(string name)
    {
        if (CopyName.Trim().Length == 0 || CopyName == _suggested)
        {
            _suggested = _session.Projects.FindFreeName(name);
            CopyName = _suggested;
        }
        Notify();
    }

    private string CheckName(string name) => name.Trim().Length > 0 && !_session.Projects.IsNameFree(name) ? "Masz już projekt o tej nazwie." : "";

    private void Notify() => PropertyChanged?.Invoke(this, new(null));
}
