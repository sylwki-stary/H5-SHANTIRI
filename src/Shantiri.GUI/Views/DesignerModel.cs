using System.ComponentModel;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Stan widoku Projektant efektów: klocki z gry, składany obiekt, jego podgląd i zapis do moda. Pliki gry pozostają bez zmian.</summary>
internal sealed class DesignerModel : INotifyPropertyChanged
{
    private readonly CoreSession _session;

    // Otwarcie innego obiektu nie gubi pracy. Opisy zostają do zamknięcia programu.
    private readonly Dictionary<string, Work> _works = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _marked = [];

    private IResourceLibrary? _library;
    private Work? _work;
    private string? _path;
    private IReadOnlyList<string> _loadProblems = [];
    private (int Effect, int Part)? _selection;
    private int _opening;
    private AnimationChoice? _wanted;
    private bool _isSaving;
    private bool _isBlocked;

    public DesignerModel(CoreSession session)
    {
        _session = session;
        Player = new(session) { FindParts = animation => Design.GetParts(animation.Key) };
        session.PropertyChanged += (_, _) =>
        {
            PropertyChanged?.Invoke(this, new(nameof(SharpTextures)));
            if (_library != _session.Library)
                Open(_path);
        };
        Open(null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public BlockPalette Palette { get; } = new();
    public AnimationPlayer Player { get; }
    public SceneLighting Lighting { get; } = new();
    public IModelRenderer? Renderer => _session.Renderer;

    /// <summary>Ustawienie z widoku Obiekt.</summary>
    public PreviewOptions Preview => _session.Preview;
    public bool SharpTextures => _session.SharpTextures;
    public ModelContent? Model { get; private set; }

    public string Title => _path is null ? "Nie wybrano obiektu" : _path[(_path.LastIndexOf('/') + 1)..];
    public bool IsReady { get; private set; }
    public bool IsEmpty => !IsReady;
    public string EmptyText { get; private set; } = "";

    public IReadOnlyList<EffectNode> Effects { get; private set; } = [];
    public bool HasNoEffects => IsReady && Effects.Count == 0;
    public IReadOnlyList<ProblemRow> Problems { get; private set; } = [];

    /// <summary>Ustawienia zaznaczonego klocka albo null.</summary>
    public PartEditor? Editor { get; private set; }
    public bool HasNoEditor => Editor is null;

    public bool CanUndo => IsReady && _work!.History.Count > 0;
    public bool CanMerge => _marked.Count > 1;

    /// <summary>Wynik ostatniego dodania klocka, gdy się nie udało.</summary>
    public string AddProblem { get; private set; } = "";

    /// <summary>Nazwa moda, do którego trafi obiekt.</summary>
    public string ModName
    {
        get => _session.ModName;
        set
        {
            _session.ModName = value;
            ShowSaving();
        }
    }

    public bool CanSave => SaveHint.Length == 0;

    /// <summary>Dlaczego nie można teraz zapisać. Pusty tekst, gdy można.</summary>
    public string SaveHint => _isSaving ? "Zapisywanie…"
        : _session.GameFolder is not { IsReady: true } game ? "Najpierw wskaż folder gry."
        : game.FindModPath(ModName) is null ? "Wpisz nazwę moda, która może być nazwą pliku."
        : _library is not { HasLinks: true } ? "Trwa odczyt powiązań między plikami. Zapis będzie możliwy za chwilę."
        : _work is null || Design.FindChanges(_work.Original).Count == 0 ? "Obiekt nie ma jeszcze zmian do zapisania."
        : _isBlocked ? "Najpierw popraw problemy zaznaczone na czerwono."
        : "";

    /// <summary>Wynik ostatniego zapisu.</summary>
    public string SaveResult { get; private set; } = "";
    public bool SaveFailed { get; private set; }

    private ObjectDesign Design => _work?.Design ?? ObjectDesign.Empty;

    /// <summary>Otwiera obiekt albo dodaje klocek do otwartego, zależnie od tego, co jest w pliku.</summary>
    public void Show(string path)
    {
        if (_library?.GetFile(path) is { } file && BlockPalette.IsBlock(file))
            Add(file);
        else if (path != _path || (!IsReady && !_isSaving))
            Open(path);
    }

    public async void Open(string? path)
    {
        var opening = ++_opening;
        if (_library != _session.Library)
        {
            Lighting.Find(_session.Library);
            Palette.Show(_session.Library);
        }
        // Nowy spis otwiera ten sam obiekt ponownie. Podgląd ma wtedy wrócić do tej samej animacji.
        // Zapis i odczyt powiązań otwierają go kilka razy z rzędu, więc odtwarzacz może być akurat pusty.
        if (path != _path)
            (_wanted, SaveResult) = (null, "");
        else if (Player.Selected?.Animation is not null)
            _wanted = Player.Selected;
        (_library, _path, _work, Model, IsReady, _loadProblems) = (_session.Library, path, null, null, false, []);
        _marked.Clear();
        (_selection, AddProblem) = (null, "");
        Player.Show(_library, null, [], null);
        var file = path is null ? null : _library?.GetFile(path);
        EmptyText = path is null ? "Otwórz postać albo model w widoku Obiekt i wybierz „Składaj w projektancie efektów”."
            : file is not null ? "Wczytywanie…"
            : _session.IsLibraryLoading ? "Wczytywanie spisu plików…"
            : $"Gra nie ma już pliku {path}.";
        ShowDesign();
        if (file is null || _library is not { } library)
            return;

        Loaded loaded;
        try
        {
            loaded = await Task.Run(() => Load(library, file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            loaded = new(null, ObjectDesign.Empty, [], $"Nie da się otworzyć tego obiektu. {e.Message}");
        }
        if (opening != _opening)
            return; // W tym czasie otwarto co innego.
        if (loaded.Problem is not null)
        {
            EmptyText = loaded.Problem;
            ShowDesign();
            return;
        }

        // Zmieniony obiekt zostaje taki, jaki był. Z nowego spisu bierze tylko listę animacji.
        if (!_works.TryGetValue(path!, out var work) || work.History.Count == 0)
            _works[path!] = work = new() { Design = loaded.Design, Original = loaded.Design };
        else
            work.Design = work.Design with { Clips = loaded.Design.Clips };
        (_work, Model, _loadProblems, IsReady) = (work, loaded.Model, loaded.Problems, true);
        var clips = work.Design.Clips;
        var first = clips.FirstOrDefault(clip => clip.Name.StartsWith("idle", StringComparison.OrdinalIgnoreCase)) ?? clips[0];
        Player.Show(library, Model, clips, _wanted ?? new(first));
        ShowDesign();
    }

    public async void Save()
    {
        if (!CanSave || _library is not { } library || _path is not { } path || library.GetFile(path) is not { } file)
            return;
        var mod = _session.GameFolder!.FindModPath(ModName)!;
        var changes = Design.FindChanges(_work!.Original);
        // Od tej chwili obiekt jest nieczynny, żeby zmiana zrobiona w trakcie zapisu nie przepadła.
        var work = _work;
        (_isSaving, IsReady, EmptyText) = (true, false, "Zapisywanie moda…");
        ShowDesign();
        try
        {
            var summary = await Task.Run(() => library.SaveMod(mod, file, changes));
            (SaveFailed, SaveResult) = (false, Describe(summary, Path.GetFileName(mod)));
            // Od teraz pierwotnym obiektem jest ten z moda. Otworzy go nowy spis.
            _works.Remove(path);
            _isSaving = false;
            if (_path == path)
            {
                (_wanted, _work, Model, EmptyText) = (Player.Selected?.Animation is null ? null : Player.Selected, null, null, "Wczytywanie zapisanego obiektu…");
                Player.Show(library, null, [], null);
            }
            ShowDesign();
            _session.RefreshGameFolder();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (_isSaving, SaveFailed, SaveResult) = (false, true, $"Nie zapisano moda. {e.Message}");
            if (_work == work)
                IsReady = true;
            ShowDesign();
        }
    }

    private static string Describe(ModSummary summary, string mod)
    {
        var text = $"Zapisano w UserMODs/{mod}. Mod zmienia: {string.Join(", ", summary.Replaced)}. Dodatkowo ma {ResourceText.Count(summary.Added.Count, "nowy plik", "nowe pliki", "nowych plików")}.";
        return summary.NeededMods.Count == 0 ? text : $"{text} Zmieniane pliki pochodzą z innych modów, więc zostaw je w grze: {string.Join(", ", summary.NeededMods)}.";
    }

    public async void Add(ResourceFile file)
    {
        if (!IsReady || _library is not { } library)
        {
            ShowAddProblem("Najpierw otwórz obiekt, do którego chcesz dodać klocek.");
            return;
        }
        var opening = _opening;
        var name = file.ShortName;
        EffectBlocks? blocks = null;
        var problem = "";
        try
        {
            blocks = await Task.Run(() => library.ReadEffect(library.ReadObject(file), name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = $" {e.Message}";
        }
        if (opening != _opening)
            return;
        if (blocks is not { Parts.Count: > 0 })
        {
            ShowAddProblem($"Nie dodano {name}, bo nie ma w nim klocków.{problem}");
            return;
        }
        ShowAddProblem(string.Join('\n', blocks.Problems));
        // Efekt należy w grze do animacji, więc nowy trafia do tej, którą widać w podglądzie.
        var clip = Player.Selected?.Animation ?? Design.Clips[0];
        var design = Design.Add(blocks.Name, clip.Key, blocks.Parts);
        _selection = (design.Effects[^1].Id, 0);
        Change(design);
        Player.SelectKey(clip.Key);
    }

    public void Remove(int effect) => Change(Design.Remove(effect));

    public void RemoveSelectedPart()
    {
        if (_selection is var (effect, part))
            Change(Design.RemovePart(effect, part));
    }

    public void AddToAllClips(int effect) => Change(Design.AddToAllClips(effect));

    public void SetClip(int effect, string clip)
    {
        Change(Design.SetClip(effect, clip));
        Player.SelectKey(clip);
    }

    public void MergeMarked()
    {
        int[] marked = [.. _marked];
        _marked.Clear();
        Change(Design.Merge(marked));
    }

    public void MergeClip(int effect) => Change(Design.MergeClip(effect));

    public void Mark(int effect, bool isMarked)
    {
        if (isMarked)
            _marked.Add(effect);
        else
            _marked.Remove(effect);
        PropertyChanged?.Invoke(this, new(nameof(CanMerge)));
    }

    public void Undo()
    {
        if (!CanUndo)
            return;
        _work!.Design = _work.History.Pop();
        _work.LastEdit = null;
        Editor = null; // Pola mają pokazać przywrócone wartości.
        ShowDesign();
        Player.Refresh();
    }

    /// <summary>Zaznaczenie w drzewie. Podgląd przechodzi do animacji, w której gra zaznaczony efekt.</summary>
    public void Select(object? node)
    {
        if (node is not (EffectNode or BlockNode))
            return;
        var id = node is BlockNode part ? part.Effect : ((EffectNode)node).Id;
        var selection = (id, (node as BlockNode)?.Index ?? -1);
        if (_selection == selection)
            return; // Drzewo powtarza zaznaczenie po każdej zmianie obiektu.
        if (_work is not null)
            _work.LastEdit = null; // Zmiana po powrocie do klocka cofa się osobno.
        _selection = selection;
        ShowEditor();
        if (Design.Effects.FirstOrDefault(effect => effect.Id == id) is { } selected)
            Player.SelectKey(selected.Clip);
    }

    /// <summary>Zmienia zaznaczony klocek.</summary>
    /// <param name="field">Kolejne zmiany tego samego pola cofa się razem.</param>
    private void Edit(string field, Func<EffectPart, EffectPart> change)
    {
        if (_selection is not var (effect, index) || Design.Effects.FirstOrDefault(item => item.Id == effect)?.Parts.ElementAtOrDefault(index) is not { } part)
            return;
        Change(Design.SetPart(effect, index, change(part)), (effect, index, field));
    }

    private void Change(ObjectDesign design, (int, int, string)? edit = null)
    {
        if (_work is not { } work || design == work.Design)
            return;
        if (edit is null || edit != work.LastEdit)
            work.History.Push(work.Design);
        (work.Design, work.LastEdit) = (design, edit);
        if (edit is var (effect, index, _))
        {
            // Nowe drzewo zabrałoby kursor z pola, w którym użytkownik właśnie pisze.
            Effects.First(node => node.Id == effect).Parts[index].Update(design.Effects.First(item => item.Id == effect).Parts[index]);
            ShowProblems();
        }
        else
        {
            Editor = null;
            ShowDesign();
        }
        Player.Refresh();
    }

    private void ShowDesign()
    {
        var design = Design;
        _marked.IntersectWith(design.Effects.Select(effect => effect.Id));
        _selection = FindSelection(design);
        // Drzewo, które traci zaznaczoną pozycję, samo wybiera pierwszą i zmieniłoby animację w podglądzie.
        foreach (var node in Effects.SelectMany(effect => effect.Parts.Prepend<TreeNode>(effect)))
            node.IsSelected = false;
        Effects = [.. design.Effects.Select(effect =>
            new EffectNode(this, effect, design.Clips, Model?.Skeleton, _marked.Contains(effect.Id), _selection) { IsSelected = _selection == (effect.Id, -1) })];
        ShowProblems();
    }

    private void ShowProblems()
    {
        var problems = IsReady ? Design.FindProblems(Model?.Skeleton) : [];
        Problems = [.. problems.Select(problem => new ProblemRow(problem.Text, problem.IsConflict ? problem.Effect : null, problem.IsBlocking)), .. _loadProblems.Select(text => new ProblemRow(text, null, false))];
        _isBlocked = problems.Any(problem => problem.IsBlocking);
        _session.Messages.Report("designer", [.. problems.Select(problem =>
            new Message(problem.IsBlocking ? MessageSeverity.Error : MessageSeverity.Warning, $"Projektant efektów, {Title}: {problem.Text}", ViewIds.Designer))]);
        ShowEditor();
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Zaznaczenie po zmianie. Gdy zaznaczony klocek zniknął, przechodzi na sąsiedni albo na efekt z animacji, którą widać w podglądzie.</summary>
    private (int, int)? FindSelection(ObjectDesign design)
    {
        if (_selection is not var (id, index) || design.Effects.Count == 0)
            return null;
        if (design.Effects.FirstOrDefault(effect => effect.Id == id) is { } same)
            return (id, Math.Min(index, same.Parts.Count - 1));
        var clip = Player.Selected?.Animation?.Key;
        return ((design.Effects.FirstOrDefault(effect => effect.Clip.Equals(clip, StringComparison.OrdinalIgnoreCase)) ?? design.Effects[0]).Id, -1);
    }

    private void ShowEditor()
    {
        var part = _selection is var (id, index) ? Design.Effects.FirstOrDefault(effect => effect.Id == id)?.Parts.ElementAtOrDefault(index) : null;
        if (part is null)
            Editor = null;
        else if (Editor?.Place == _selection)
            Editor!.Update(part);
        else
            Editor = new(_selection!.Value, part, Model?.Skeleton, Edit);
        PropertyChanged?.Invoke(this, new(nameof(Editor)));
        PropertyChanged?.Invoke(this, new(nameof(HasNoEditor)));
    }

    private void ShowSaving()
    {
        PropertyChanged?.Invoke(this, new(nameof(CanSave)));
        PropertyChanged?.Invoke(this, new(nameof(SaveHint)));
    }

    private void ShowAddProblem(string text)
    {
        AddProblem = text;
        PropertyChanged?.Invoke(this, new(nameof(AddProblem)));
    }

    private static Loaded Load(IResourceLibrary library, ResourceFile file)
    {
        var root = library.ReadObject(file);
        if (library.ReadModel(file, root) is not { } model)
            return new(null, ObjectDesign.Empty, [], "Ten obiekt nie ma modelu, więc nie ma do czego dodać efektu.");
        var clips = ObjectDesign.FindClips(library.FindAnimations(file, root).Where(animation => animation is { Effect: null, IsEffect: false }));
        if (clips.Count == 0)
            return new(null, ObjectDesign.Empty, [], library.HasLinks
                ? "Ten obiekt nie ma animacji. Efekt należy w grze do animacji, więc nie ma go do czego dodać."
                : "Nie znaleziono jeszcze animacji tego obiektu. Trwa odczyt powiązań między plikami.");
        var design = new ObjectDesign(clips, []);
        var problems = new List<string>();
        foreach (var clip in clips)
        {
            try
            {
                if (library.ReadObject(clip.Field) is { } animation && library.ReadEffect(animation, clip.Name) is { } blocks)
                {
                    problems.AddRange(blocks.Problems);
                    if (blocks.Parts.Count > 0)
                        design = design.Add(blocks.Name, clip.Key, blocks.Parts);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problems.Add($"Nie odczytano animacji {clip.Name}. {e.Message}");
            }
        }
        return new(model, design, [.. problems.Distinct()], null);
    }

    private sealed record Loaded(ModelContent? Model, ObjectDesign Design, IReadOnlyList<string> Problems, string? Problem);

    /// <summary>Opis jednego obiektu razem z poprzednimi wersjami do cofania.</summary>
    private sealed class Work
    {
        public required ObjectDesign Design { get; set; }

        /// <summary>Obiekt taki, jaki jest w grze.</summary>
        public required ObjectDesign Original { get; init; }

        public Stack<ObjectDesign> History { get; } = [];
        public (int, int, string)? LastEdit { get; set; }
    }
}

/// <param name="Conflict">Efekt, którego połączenie z innymi rozwiązuje problem, albo null.</param>
internal sealed record ProblemRow(string Text, int? Conflict, bool IsBlocking)
{
    public bool CanMerge => Conflict is not null;
}

/// <summary>Pozycja drzewa.</summary>
internal abstract class TreeNode : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsExpanded { get; set; } = true;

    public bool IsSelected
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
        }
    }

    protected void Refresh() => PropertyChanged?.Invoke(this, new(null));
}

/// <summary>Efekt w drzewie. Pod nim są jego klocki.</summary>
internal sealed class EffectNode(DesignerModel owner, DesignEffect effect, IReadOnlyList<ModelAnimation> clips, SkeletonContent? skeleton, bool isMarked,
    (int Effect, int Part)? selection) : TreeNode
{
    public int Id => effect.Id;
    public string Name => effect.Name;
    public string Icon => ResourceText.Icon(ResourceKind.Effect);
    public string PartsText => ResourceText.Count(effect.Parts.Count, "klocek", "klocki", "klocków");
    public IReadOnlyList<AnimationChoice> Clips { get; } = [.. clips.Select(clip => new AnimationChoice(clip))];

    public AnimationChoice? Clip
    {
        get => Clips.FirstOrDefault(clip => clip.Animation!.Key.Equals(effect.Clip, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value is not null && value != Clip)
                owner.SetClip(effect.Id, value.Animation!.Key);
        }
    }

    public bool IsMarked
    {
        get;
        set
        {
            field = value;
            owner.Mark(effect.Id, value);
        }
    } = isMarked;

    public IReadOnlyList<BlockNode> Parts { get; } =
        [.. effect.Parts.Select((part, index) => new BlockNode(effect.Id, index, part, skeleton) { IsSelected = selection == (effect.Id, index) })];
}

/// <summary>Klocek w drzewie.</summary>
internal sealed class BlockNode(int effect, int index, EffectPart part, SkeletonContent? skeleton) : TreeNode
{
    private EffectPart _part = part;

    public int Effect => effect;
    public int Index => index;
    public string Name => _part.Name;
    public string Icon => ResourceText.Icon(PartEditor.KindOf(_part));
    public bool IsWarning => _part.MissesBone(skeleton);
    public string State => _part.Place.Bone.Length == 0 ? "cały obiekt" : IsWarning ? $"brak kości {_part.Place.Bone}" : $"kość {_part.Place.Bone}";

    public void Update(EffectPart part)
    {
        _part = part;
        Refresh();
    }
}
