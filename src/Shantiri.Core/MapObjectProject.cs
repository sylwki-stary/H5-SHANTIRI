using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Pole zmienione w projekcie, zapisane tak, żeby dało się je odtworzyć po ponownym uruchomieniu programu.</summary>
/// <param name="Link">Ścieżka wskazanego pliku albo null.</param>
public sealed record SavedField(string Name, string Text, string? Link, string Fragment, IReadOnlyList<SavedField> Fields)
{
    public static SavedField From(ResourceField field) =>
        new(field.Name, field.Text, field.Link?.Path, field.Link?.Fragment ?? "", [.. field.Fields.Select(From)]);

    public ResourceField Read(IResourceLibrary library) => new(Name, Text, [.. (Fields ?? []).Select(field => field.Read(library))])
    {
        Link = Link is null ? null : new(Link, library.GetFile(Link), null, library.GetFile(Link) is null) { Fragment = Fragment ?? "" },
    };
}

/// <summary>Zmiany w obiekcie, których nie ma jeszcze w modzie.</summary>
public sealed record SavedDesign(string Name, string Description, IReadOnlyList<SavedField> Fields);

/// <summary>Praca nad jednym obiektem mapy.</summary>
/// <param name="Type">Typ Shared.</param>
/// <param name="Source">Obiekt z gry albo własny, od którego projekt zaczyna. Null, gdy od czystego pliku.</param>
public sealed record MapObjectProject(string Id, string Name, string Type, string? Source) : Project(Id, Name)
{
    /// <summary>Zmiany, których nie ma jeszcze w modzie, albo null, gdy ich nie ma.</summary>
    public SavedDesign? Design { get; init; }

    /// <summary>Ścieżki plików, które użytkownik odłożył do projektu, od ostatniego.</summary>
    public IReadOnlyList<string> Assets { get; init; } = [];

    /// <summary>Nazwa folderu z lokalnymi kopiami plików albo null, gdy projekt jeszcze go nie potrzebował.</summary>
    public string? Folder { get; init; }

    public bool HasAsset(string path) => Assets.Contains(path, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Wszystkie projekty obiektów mapy.</summary>
public sealed record MapObjectProjects : ProjectList<MapObjectProjects, MapObjectProject>
{
    /// <summary>
    /// Projekt, do którego trafiają pliki z zasobów: ten na wierzchu, a z ekranu startowego ostatnia zakładka.
    /// </summary>
    [JsonIgnore]
    public MapObjectProject? Current => Find(CurrentId) ?? Open.LastOrDefault();

    /// <summary>Dodaje projekt z zakładką na wierzchu. Zajęta nazwa dostaje numer.</summary>
    public MapObjectProjects Add(string name, string type, string? source) => Add(new MapObjectProject(CreateId(), FindFreeName(name), type, source));

    /// <summary>
    /// Dodaje projekt od czystego pliku, który ma już odłożony ten plik. Pasujący do któregoś miejsca jest w nim od razu wstawiony.
    /// </summary>
    public MapObjectProjects AddWith(string name, MapObjectType type, ResourceFile asset)
    {
        var projects = Add(name, type.Name, null);
        return projects.Update(projects.CurrentId!, project => project with
        {
            Assets = [asset.Path],
            Design = MapObjectSlot.Find(type, asset) is { } slot ? (BlankMapObject.Create(type) with { Name = project.Name }).SetBlock(slot, asset).ToSaved() : null,
        });
    }

    /// <summary>Projekt, w którym jest już ten własny obiekt z moda, albo null.</summary>
    public MapObjectProject? FindOwn(string? source) => source is not null && source.StartsWith(MapObjectDesign.Folder + "/", StringComparison.OrdinalIgnoreCase)
        ? Items.FirstOrDefault(project => source.Equals(project.Source, StringComparison.OrdinalIgnoreCase)) : null;

    public MapObjectProjects ToggleAsset(string id, string path) => Update(id, project => project with
    {
        Assets = project.HasAsset(path) ? [.. project.Assets.Where(other => !other.Equals(path, StringComparison.OrdinalIgnoreCase))] : [path, .. project.Assets],
    });

    /// <summary>Nazwa folderu dla projektu: taka jak nazwa projektu, o ile może nią być i jest wolna.</summary>
    public string FindFolder(MapObjectProject project)
    {
        var name = new string([.. project.Name.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c)]).Trim(' ', '.');
        // Tych nazw Windows nie pozwala użyć.
        if (name.Length == 0 || name.Split('.')[0].ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" or ['C', 'O', 'M', >= '0' and <= '9'] or ['L', 'P', 'T', >= '0' and <= '9'])
            name += "_";
        var free = name;
        for (var number = 2; Items.Any(other => other.Id != project.Id && free.Equals(other.Folder, StringComparison.OrdinalIgnoreCase)); number++)
            free = $"{name} {number}";
        return free;
    }
}
