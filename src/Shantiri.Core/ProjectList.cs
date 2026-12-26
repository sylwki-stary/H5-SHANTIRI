using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Praca, która ma własną nazwę i zakładkę.</summary>
/// <param name="Id">Stały znacznik. Nazwę można zmienić.</param>
public abstract record Project(string Id, string Name)
{
    /// <summary>Projekt ma swoją zakładkę.</summary>
    public bool IsOpen { get; init; }
}

/// <summary>Projekty jednego projektanta. Zamknięcie zakładki projektu nie usuwa.</summary>
public abstract record ProjectList<TList, TProject> where TList : ProjectList<TList, TProject> where TProject : Project
{
    /// <summary>W kolejności powstania, a więc i zakładek.</summary>
    public IReadOnlyList<TProject> Items { get; init; } = [];

    /// <summary>Projekt, który widać, albo null, gdy widać ekran startowy.</summary>
    public string? CurrentId { get; init; }

    [JsonIgnore]
    public IEnumerable<TProject> Open => Items.Where(project => project.IsOpen);

    public TProject? Find(string? id) => Items.FirstOrDefault(project => project.Id == id);

    /// <summary>Dodaje projekt z zakładką na wierzchu.</summary>
    protected TList Add(TProject project) => (TList)(this with { Items = [.. Items, project with { IsOpen = true }], CurrentId = project.Id });

    /// <summary>Pokazuje projekt albo, przy null, ekran startowy.</summary>
    public TList Show(string? id) => Find(id) is { } project
        ? (TList)(Update(project.Id, item => item with { IsOpen = true }) with { CurrentId = project.Id }) : (TList)(this with { CurrentId = null });

    /// <summary>Zamyka zakładkę. Na wierzch idzie jej prawa sąsiadka, a gdy jej nie ma, lewa.</summary>
    public TList Close(string id)
    {
        TProject[] open = [.. Open];
        var index = Array.FindIndex(open, project => project.Id == id);
        var rest = Update(id, item => item with { IsOpen = false });
        return CurrentId != id || index < 0 ? rest : (TList)(rest with { CurrentId = (open.ElementAtOrDefault(index + 1) ?? open.ElementAtOrDefault(index - 1))?.Id });
    }

    /// <summary>Usuwa projekt. To, co zapisano w modzie, zostaje.</summary>
    public TList Remove(string id)
    {
        var closed = Close(id);
        return (TList)(closed with { Items = [.. closed.Items.Where(project => project.Id != id)] });
    }

    public TList Update(string id, Func<TProject, TProject> change) =>
        (TList)(this with { Items = [.. Items.Select(project => project.Id == id ? change(project) : project)] });

    /// <param name="id">Projekt, który może zostać przy swojej nazwie, albo null.</param>
    public bool IsNameFree(string name, string? id = null) =>
        !Items.Any(project => project.Id != id && project.Name.Equals(name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Zajęta nazwa dostaje numer.</summary>
    public string FindFreeName(string name)
    {
        name = name.Trim() is { Length: > 0 } given ? given : "Nowy projekt";
        var free = name;
        for (var number = 2; !IsNameFree(free); number++)
            free = $"{name} {number}";
        return free;
    }

    protected static string CreateId() => Guid.NewGuid().ToString("N");
}
