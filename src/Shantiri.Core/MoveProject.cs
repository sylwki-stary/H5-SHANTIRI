using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Praca nad ruchami jednej jednostki. Jedna jednostka może mieć wiele projektów, ale w modzie są ruchy z jednego.</summary>
public sealed record MoveProject(string Id, string Name, UnitMoveEdits Edits) : Project(Id, Name)
{
    /// <summary>Ruchy z tego projektu, które są teraz w modzie, albo null, gdy ich tam nie ma.</summary>
    public UnitMoveEdits? Saved { get; init; }

    /// <summary>Pliki postaci, których ruchy są pod ręką w tym projekcie.</summary>
    public IReadOnlyList<string> Donors { get; init; } = [];

    /// <summary>Projekt ma zmiany, których nie ma w modzie.</summary>
    [JsonIgnore]
    public bool IsChanged => Saved is null ? Edits.Moves.Count > 0 : Saved != Edits;

    public bool IsAbout(string path) => Edits.Path.Equals(path, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Wszystkie projekty ruchów.</summary>
public sealed record MoveProjects : ProjectList<MoveProjects, MoveProject>
{
    /// <summary>Zapis z czasu, gdy każda jednostka miała jeden zestaw zmian i nie było projektów.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<UnitMoveEdits>? Units { get; init; }

    /// <summary>Robi projekt z każdej jednostki dawnego zapisu.</summary>
    public MoveProjects Upgrade() => (Units ?? []).Aggregate(this with { Units = null }, (projects, unit) => projects.Add(new ResourceFile(unit.Path, default, []).ShortName, unit)) with { CurrentId = CurrentId };

    /// <summary>Dodaje projekt z zakładką na wierzchu. Zajęta nazwa dostaje numer.</summary>
    public MoveProjects Add(string name, UnitMoveEdits edits) => Add(new MoveProject(CreateId(), FindFreeName(name), edits));

    /// <summary>Dodaje drugi projekt z tymi samymi zmianami.</summary>
    public MoveProjects Copy(MoveProject project) => Add(project with { Id = CreateId(), Name = FindFreeName(project.Name), Saved = null });

    /// <summary>Projekt tej jednostki, do którego najpewniej chce wrócić użytkownik: ten na wierzchu, potem z zakładką, potem najnowszy.</summary>
    public MoveProject? FindFor(string path) => Items.Reverse().Where(project => project.IsAbout(path)).OrderByDescending(project => project.Id == CurrentId).ThenByDescending(project => project.IsOpen).FirstOrDefault();

    /// <summary>Projekt, z którego są ruchy tej jednostki w modzie.</summary>
    public MoveProject? FindSaved(string path) => Items.FirstOrDefault(project => project.Saved is not null && project.IsAbout(path));

    /// <summary>Zapamiętuje, co jest teraz w modzie. Nowy zapis zastępuje ruchy tej jednostki z innych projektów, chyba że są takie same.</summary>
    /// <param name="edits">Null, gdy mod nie ma ruchów tej jednostki.</param>
    public MoveProjects MarkSaved(string id, UnitMoveEdits? edits) => Find(id) is not { } saved ? this : this with
    {
        Items = [.. Items.Select(project => !project.IsAbout(saved.Edits.Path) ? project : project with { Saved = project.Id == id || project.Edits == edits ? edits : null })],
    };
}
