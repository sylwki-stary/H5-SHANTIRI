using System.ComponentModel;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Skąd jest jednostka: z gry, z projektu ruchów albo z zestawu.</summary>
internal sealed record SourceChoice(string Name, BattleSource Source)
{
    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Name;
}

/// <summary>Jedna strona makiety: wybrana jednostka, jej wygląd, wielkość i szybkość.</summary>
internal sealed class BattleChoice : INotifyPropertyChanged
{
    private readonly CoreSession _session;
    private IResourceLibrary? _library;
    private string? _path; // Jednostka, dla której są źródła i liczby.
    private BattleLook? _look;
    private SourceChoice? _source;
    private int _load, _size = 1, _speed = 5;
    private bool _flies, _jumps, _isFilling;

    public BattleChoice(CoreSession session, BattleSide side, string title)
    {
        (_session, Side, Title) = (session, side, title);
        Picker.Changed += () =>
        {
            if (Picker.Chosen is { } chosen && chosen.File.Path != _path)
                Open(chosen.File);
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Jednostka jest gotowa, inna albo zniknęła.</summary>
    public event Action? Changed;

    public BattleSide Side { get; }
    public string Title { get; }
    public UnitPicker Picker { get; } = new();

    /// <summary>Jednostka gotowa na pole albo null.</summary>
    public BattleUnit? Unit { get; private set; }
    public string Name => _path is null ? "" : _library?.GetFile(_path)?.ShortName ?? "";

    /// <summary>Opis na przycisku wyboru strony.</summary>
    public string Info => _path is null ? "Wybierz jednostkę z listy" : IsLoading ? $"{Name}, czytam…" : Name;

    /// <summary>Plik postaci albo null, gdy nikogo nie wybrano.</summary>
    public string? Path => _path;
    public bool HasUnit => _path is not null;
    public bool IsLoading { get; private set; }
    public string Problem { get; private set; } = "";

    /// <summary>Skąd są wielkość i szybkość.</summary>
    public string FactsText { get; private set; } = "";

    public IReadOnlyList<SourceChoice> Sources { get; private set; } = [];

    public SourceChoice? Source
    {
        get => _isFilling ? null : _source;
        set
        {
            // Przy wymianie listy pole wyboru zgłasza na chwilę brak wyboru.
            if (value is null || value == _source)
                return;
            _source = value;
            Load();
        }
    }

    public static int[] Sizes { get; } = [1, 2];
    public static int[] Speeds { get; } = [.. Enumerable.Range(1, 20)];

    /// <summary>Bok zajętego kwadratu.</summary>
    public int Size
    {
        get => _size;
        set => Change(value, _speed, _flies, _jumps);
    }

    public int Speed
    {
        get => _speed;
        set => Change(_size, value, _flies, _jumps);
    }

    public bool Flies
    {
        get => _flies;
        set => Change(_size, _speed, value, _jumps);
    }

    /// <summary>Zamiast iść znika i pojawia się u celu.</summary>
    public bool Jumps
    {
        get => _jumps && CanJump;
        set => Change(_size, _speed, _flies, value);
    }

    /// <summary>Jednostka ma oba ruchy, bez których teleport nie ma czego pokazać.</summary>
    public bool CanJump => _look is { Moves: var moves } && moves.ContainsKey(BattleMoves.Vanish) && moves.ContainsKey(BattleMoves.Appear);

    /// <summary>Przechodzi na nowy spis plików. Jednostka czyta się od nowa, bo mod mógł ją zmienić.</summary>
    public void Follow(IResourceLibrary? library)
    {
        _library = library;
        Picker.Follow(library);
        if (_path is null || library is not { HasLinks: true } || library.GetFile(_path) is not { } file)
            return;
        FillSources(file);
        Load();
    }

    /// <summary>Stawia tu jednostkę o tej ścieżce.</summary>
    /// <param name="project">Projekt ruchów, z którego ma być, albo null, gdy źródło nie ma znaczenia.</param>
    public void Choose(string path, string? project = null)
    {
        if (!path.Equals(_path, StringComparison.OrdinalIgnoreCase) && _library?.GetFile(path) is { } file)
            Picker.Unit = new(file, file.ShortName, file.Folder); // Lista zaznaczy ją i zgłosi zmianę.
        else
            Refresh();
        Source = Sources.FirstOrDefault(choice => project is not null && choice.Source.Project?.Id == project) ?? Source;
    }

    /// <summary>Odświeża listę projektów i zestawów. Jednostka czyta się od nowa tylko wtedy, gdy jej projekt albo zestaw mógł się zmienić.</summary>
    public void Refresh()
    {
        if (_path is null || _library?.GetFile(_path) is not { } file)
            return;
        var last = _source;
        FillSources(file);
        if (_source != last)
            Load();
    }

    private async void Open(ResourceFile file)
    {
        var library = _library!;
        (_path, _source) = (file.Path, null);
        FillSources(file);
        Load();
        BattleFacts facts;
        try
        {
            facts = await Task.Run(() => BattleUnits.ReadFacts(library, file));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            facts = new((ResourceFile?)null);
        }
        if (_path != file.Path)
            return;
        FactsText = facts.File is { } known ? $"Wielkość, szybkość i sposób ruchu są z gry ({known.ShortName})."
            : "Gra nie ma opisu stwora z tą postacią, więc ustaw wielkość i szybkość samodzielnie.";
        // Szybkość zero oznacza jednostkę, która w grze stoi. Na makiecie ma dać się przesunąć.
        (_size, _speed, _flies, _jumps) = (facts.Size, Math.Clamp(facts.File is null ? 5 : facts.Speed, 1, Speeds[^1]), facts.Flies, facts.Jumps);
        Rebuild();
    }

    /// <summary>Projekty i zestawy tej jednostki. Wybrany zostaje, jeśli nadal jest.</summary>
    private void FillSources(ResourceFile file)
    {
        var model = Read(() => _library!.ReadObject(file).Find("Model")?.Link?.File?.Path);
        IReadOnlyList<ModelKit> kits = model is null || _session.ModelDesigner is null ? [] : Read(() => _session.Kits.Load(out _)) ?? [];
        SourceChoice[] choices =
        [
            new("Tak jak teraz w grze", BattleSource.Game),
            .. _session.MoveStudio is null ? [] : _session.Moves.Items.Where(project => project.IsAbout(file.Path)).Select(project => new SourceChoice($"Ruchy z projektu „{project.Name}”", new(project, null))),
            .. kits.Where(kit => kit.Model.Equals(model, StringComparison.OrdinalIgnoreCase)).Select(kit => new SourceChoice($"Wygląd z zestawu „{kit.Name}”", new(null, kit))),
        ];
        var chosen = choices.FirstOrDefault(choice => _source is { Source: var source } && (choice.Source.Project?.Id, choice.Source.Kit?.Folder) == (source.Project?.Id, source.Kit?.Folder)) ?? choices[0];
        // Pole wyboru gubi zaznaczenie, które dostało, zanim ma jego pozycję.
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(Source)));
        Sources = choices;
        PropertyChanged?.Invoke(this, new(nameof(Sources)));
        _isFilling = false;
        _source = chosen;
        PropertyChanged?.Invoke(this, new(null));

        static T? Read<T>(Func<T?> read) where T : class
        {
            try
            {
                return read();
            }
            catch (Exception e) when (IsDiskProblem(e))
            {
                return null;
            }
        }
    }

    private async void Load()
    {
        if (_library is not { } library || _path is null || library.GetFile(_path) is not { } file || _source is not { Source: var source })
            return;
        var load = ++_load;
        (IsLoading, Problem) = (true, "");
        PropertyChanged?.Invoke(this, new(null));
        BattleLook? look = null;
        var problem = "";
        try
        {
            look = await Task.Run(() => source switch
            {
                { Project: { } project } => BattleUnits.ReadProject(_session.MoveStudio!, library, file, project),
                { Kit: { } kit } => BattleUnits.ReadKit(_session.ModelDesigner!, library, kit, _session.Kits.GetFolder(kit)),
                _ => BattleUnits.ReadGame(library, file),
            });
            problem = string.Join('\n', look.Problems);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problem = $"Nie da się postawić tej jednostki. {e.Message}";
        }
        if (load != _load)
            return;
        (_look, IsLoading, Problem) = (look, false, problem);
        Rebuild();
    }

    private void Change(int size, int speed, bool flies, bool jumps)
    {
        if (size < 1 || speed < 1 || (size, speed, flies, jumps) == (_size, _speed, _flies, _jumps))
            return;
        (_size, _speed, _flies, _jumps) = (size, speed, flies, jumps);
        Rebuild();
    }

    private void Rebuild()
    {
        Unit = _look is { } look ? new(Name, look.Model, look.Moves, _size, _speed, _flies, Jumps) : null;
        PropertyChanged?.Invoke(this, new(null));
        Changed?.Invoke();
    }

    private static bool IsDiskProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;
}
