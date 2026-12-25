using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Istniejący projekt, do którego można dodać plik.</summary>
/// <param name="isOwn">Plik to obiekt, który powstał w tym projekcie.</param>
/// <param name="toggle">Dodaje plik do projektu albo go z niego zdejmuje.</param>
internal sealed class ProjectOption(MapObjectProject project, bool isIn, bool isOwn, Action toggle)
{
    public string Id => project.Id;
    public string Name => project.Name;
    public string Info => isOwn ? "Ten obiekt" : MapObjectType.Find(project.Type)?.Title ?? project.Type;

    public bool IsIn
    {
        get => isIn;
        set
        {
            if (value != isIn)
                toggle();
        }
    }

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}, {Info}";
}

/// <summary>Co zrobić z plikiem zaznaczonym w zasobach: dodać do istniejącego projektu czy zacząć od niego nowy.</summary>
internal sealed class ProjectChoice(CoreSession session) : INotifyPropertyChanged
{
    private IResourceLibrary? _library;
    private MapObjectType _type = MapObjectType.All[0];
    private string _suggested = "";
    private string? _named;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Użytkownik otworzył ten panel.</summary>
    public event Action? Opened;

    public ResourceFile? File { get; private set; }

    /// <summary>Panel zostaje otwarty przy następnych plikach, więc można dodać kilka po kolei.</summary>
    public bool IsOpen
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            if (value)
                Opened?.Invoke();
            Refresh();
        }
    }

    public bool IsShown => IsOpen && File is not null;

    // Istniejące projekty

    public IReadOnlyList<ProjectOption> Projects { get; private set; } = [];
    public bool HasProjects => Projects.Count > 0;

    // Nowy projekt

    public IReadOnlyList<MapObjectType> Types => MapObjectType.All;

    /// <summary>Obiekt mapy ma już swój typ, więc projekt zaczyna od niego, a nie od czystego pliku.</summary>
    private MapObjectType? Template => MapObjectType.Find(File?.ObjectType);

    /// <summary>Własny obiekt z moda ma najwyżej jeden projekt.</summary>
    private MapObjectProject? Known => session.Projects.FindOwn(File?.Path);

    public bool CanStart => Known is null;
    public bool AsksType => Template is null;

    /// <summary>Wybrany typ zostaje przy następnych plikach.</summary>
    public MapObjectType Type
    {
        get => Template ?? _type;
        set
        {
            if (value is null || !AsksType)
                return;
            _type = value;
            Notify();
        }
    }

    public string About => Template is { } template ? $"{template.Title}. Projekt zaczyna od kopii tego obiektu, a plik gry się nie zmieni."
        : MapObjectSlot.Find(Type, File) is { } slot ? $"Czysty opis obiektu. Plik będzie w nim od razu jako {slot.Title}."
        : "Czysty opis obiektu. Plik trafi na listę elementów projektu.";

    public string Name
    {
        get;
        set
        {
            field = value;
            Notify();
        }
    } = "";

    public string Hint => _library is not { HasLinks: true } ? "Nowy projekt można zacząć, gdy skończy się odczyt powiązań między plikami."
        : Name.Trim().Length > 0 && !session.Projects.IsNameFree(Name) ? "Masz już projekt o tej nazwie." : "";
    public bool CanCreate => IsShown && CanStart && Name.Trim().Length > 0 && Hint.Length == 0;

    public void Show(IResourceLibrary? library, ResourceFile? file)
    {
        (_library, File) = (library, file);
        Refresh();
    }

    /// <summary>Odczytuje projekty jeszcze raz, bo zmieniają się też w projektancie.</summary>
    public void Refresh()
    {
        if (IsShown && File is { } file)
        {
            var known = Known;
            Projects =
            [
                .. session.Projects.Items.Reverse().OrderByDescending(project => project == known).Select(project => new ProjectOption(project, project.HasAsset(file.Path), project == known, () => Toggle(project.Id, file))),
            ];
            SuggestName(file);
        }
        Notify();
    }

    private void Toggle(string id, ResourceFile file)
    {
        session.Projects = session.Projects.ToggleAsset(id, file.Path);
        Refresh();
    }

    /// <summary>Podpowiada nazwę, o ile użytkownik nie wpisał własnej.</summary>
    private void SuggestName(ResourceFile file)
    {
        if (Name.Trim().Length > 0 && Name != _suggested || _named == file.Path && session.Projects.IsNameFree(Name))
            return;
        _named = file.Path;
        Name = _suggested = session.Projects.FindFreeName(Template is not null && _library is { } library ? TemplateList.ReadName(library, file) : file.ShortName);
    }

    /// <summary>Podaje to, od czego zaczyna projekt, i zwalnia pole nazwy dla następnego.</summary>
    public (string Name, MapObjectType Type, ResourceFile File)? Take()
    {
        if (!CanCreate)
            return null;
        var taken = (Name, Type, File!);
        (_named, _suggested, Name) = (null, "", "");
        return taken;
    }

    private void Notify() => PropertyChanged?.Invoke(this, new(null));
}
