using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Część obiektu: plik albo obiekt zapisany w środku innego. Zawartość czyta dopiero wtedy, gdy jest potrzebna.</summary>
internal sealed class PartNode : INotifyPropertyChanged
{
    // Mapa ma tysiące obiektów. Wszystkie są na liście pól, a drzewo pokazuje początek.
    private const int ChildrenShown = 300;

    // Przy otwarciu widać od razu także części tych części, o ile nie jest ich dużo.
    private const int ExpandedAtOnce = 12;

    private static readonly PartNode Loading = new("Wczytywanie…", "", "IconFile");

    private readonly IResourceLibrary? _library;
    private readonly string? _objectId;
    private readonly ResourceObject? _inline;
    private bool _isLoaded;

    private PartNode(string name, string label, string icon) => (Name, Label, Icon) = (name, label, icon);

    public PartNode(IResourceLibrary library, ResourceFile file) : this(library, "", new(file.Path, file, null, IsMissing: false))
    {
    }

    private PartNode(IResourceLibrary library, string label, ResourceLink link)
        : this(link.Path[(link.Path.LastIndexOf('/') + 1)..], label, link.File is null ? "IconFile" : ResourceText.Icon(link.File.Kind))
    {
        (_library, Path, File, IsMissing, _objectId) = (library, link.Path, link.File, link.IsMissing, link.ObjectId);
        Kind = link.File is null ? "Brak w grze" : ResourceText.Kind(link.File.Kind);
        if (IsObject)
            Children = [Loading];
    }

    private PartNode(IResourceLibrary library, string label, ResourceObject inline, PartNode parent)
        : this(inline.Type, label, ResourceText.Icon(inline.Kind))
    {
        (_library, _inline, Path, File) = (library, inline, parent.Path, parent.File);
        Kind = $"{ResourceText.Kind(inline.Kind)} w pliku {parent.File!.Name}";
        if (FindParts(inline).Any())
            Children = [Loading];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }

    /// <summary>Numer wybranego wyglądu na liście z <see cref="FindVariants"/>. Pamięta go część, żeby powrót do niej niczego nie zmieniał.</summary>
    public int Variant { get; set; }

    /// <summary>Pole, w którym jest ta część. Puste tylko dla otwartego pliku.</summary>
    public string Label { get; }
    public string Icon { get; }
    public string Kind { get; } = "";
    public string Path { get; } = "";
    public ResourceFile? File { get; }
    public bool IsMissing { get; }
    public IReadOnlyList<PartNode> Children { get; private set; } = [];

    private bool IsObject => _inline is not null || (File?.Extension == ".xdb" && !IsMissing);

    public bool IsExpanded
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
            if (value && !_isLoaded && _library is not null)
                LoadChildren();
        }
    }

    public bool IsSelected
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
        }
    }

    /// <summary>Część dla obiektu z listy sceny. Drzewo pokazuje tylko początek długiej listy, więc nie musi jej w nim być.</summary>
    public PartNode? CreatePart(SceneObject source) => source.Entry switch
    {
        _ when _library is null => null,
        { Object: { } inline } => new(_library, $"objects, {source.Number}", inline, this),
        { Link: { } link } => new(_library, $"objects, {source.Number}", link),
        _ => null,
    };

    /// <summary>Obiekt z pliku XDB albo null, gdy to inny plik.</summary>
    /// <exception cref="InvalidDataException">Plik nie zawiera obiektu.</exception>
    public Task<ResourceObject?> ReadAsync() =>
        _inline is not null || !IsObject ? Task.FromResult(_inline) : Task.Run<ResourceObject?>(() => _library!.ReadObject(File!, _objectId));

    /// <summary>Czyta pliki z danymi, więc wołaj poza wątkiem okna.</summary>
    /// <param name="root">Wynik <see cref="ReadAsync"/>.</param>
    public ContentPreview? ReadPreview(ResourceObject? root) =>
        File is null || IsMissing || _library is null ? null : ContentPreview.Read(_library, File, root);

    /// <summary>Czy ta część ma własny plik XDB, którego zapis da się pokazać.</summary>
    public bool HasSource => _inline is null && IsObject;

    /// <summary>Zapis pliku XDB. Czyta plik, więc wołaj poza wątkiem okna.</summary>
    public string? ReadSource() => HasSource ? ReadText(File!) : null;

    /// <summary>Treść tekstu, do którego prowadzi odwołanie, na przykład nazwa stworzenia. Null, gdy to nie tekst.</summary>
    public string? ReadText(ResourceLink link) => link.File is { Extension: ".txt" } file ? ReadText(file)?.Trim() : null;

    private string? ReadText(ResourceFile file)
    {
        try
        {
            return (_library!.ReadContent(file) as TextContent)?.Text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null; // Przyczynę pokazuje otwarcie samego pliku.
        }
    }

    /// <summary>Model, który jest tą częścią albo do niej należy. Czyta pliki, więc wołaj poza wątkiem okna.</summary>
    /// <param name="root">Wynik <see cref="ReadAsync"/>.</param>
    /// <param name="underground">Które piętro mapy pokazać.</param>
    public ModelContent? ReadModel(ResourceObject? root, bool underground) => root is null || _library is null ? null : _library.ReadModel(File!, root, underground);

    /// <summary>Wyglądy tej części do wyboru. Czyta pliki, więc wołaj poza wątkiem okna.</summary>
    /// <param name="root">Wynik <see cref="ReadAsync"/>.</param>
    public IReadOnlyList<ObjectVariant> FindVariants(ResourceObject? root) => root is null || _library is null ? [] : _library.FindVariants(root);

    /// <summary>Animacje, które da się odtworzyć na modelu tej części. Czyta pliki, więc wołaj poza wątkiem okna.</summary>
    /// <param name="root">Wynik <see cref="ReadAsync"/>.</param>
    public IReadOnlyList<ModelAnimation> FindAnimations(ResourceObject? root) =>
        root is null || _library is null ? [] : _library.FindAnimations(File!, root);

    private async void LoadChildren()
    {
        _isLoaded = true;
        try
        {
            var parts = await ReadAsync() is { } root ? await Task.Run(() => FindParts(root).ToArray()) : [];
            Children =
            [
                .. parts.Take(ChildrenShown).Select(part => part.Field.Object is { } inline
                    ? new PartNode(_library!, part.Label, inline, this)
                    : new PartNode(_library!, part.Label, part.Field.Link!)),
                .. parts.Length > ChildrenShown ? [new PartNode($"i jeszcze {parts.Length - ChildrenShown:N0}", "Pełna lista jest w polach", "IconFile")] : (PartNode[])[],
            ];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Children = []; // Przyczynę pokazuje panel pól.
        }
        PropertyChanged?.Invoke(this, new(nameof(Children)));
        if (Label.Length == 0 && Children.Count <= ExpandedAtOnce)
            foreach (var child in Children.Where(child => child.Children.Count > 0))
                child.IsExpanded = true;
    }

    /// <summary>Pola z odwołaniem albo obiektem, także te w strukturach i tablicach.</summary>
    private static IEnumerable<(string Label, ResourceField Field)> FindParts(ResourceObject root) => FindParts(root.Fields, "");

    private static IEnumerable<(string Label, ResourceField Field)> FindParts(IReadOnlyList<ResourceField> fields, string parent)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            var label = parent + FieldRow.NameOf(fields[i], i);
            if (fields[i].Link is not null || fields[i].Object is not null)
                yield return (label, fields[i]);
            foreach (var part in FindParts(fields[i].Fields, label + ", "))
                yield return part;
        }
    }
}

/// <summary>Wiersz listy pól. Struktury i tablice są rozpisane pod swoją nazwą, z wcięciem.</summary>
/// <param name="Target">Plik, który wskazuje pole.</param>
/// <param name="Note">Treść wskazanego tekstu.</param>
public sealed record FieldRow(string Name, string Value, int Depth, bool IsMissing, ResourceFile? Target = null, string Note = "")
{
    // Długi opis nie może zasłonić pozostałych pól, a mapa wskazuje setki tekstów.
    private const int MaxText = 160, MaxTexts = 200;

    public Thickness Indent => new(Depth * 14, 0, 0, 0);

    public bool HasTarget => Target is not null;

    /// <summary>Wiersze, które pasują do szukanego tekstu, razem z tym, w czym leżą, i z tym, co jest w ich środku.</summary>
    public static IReadOnlyList<FieldRow> Filter(IReadOnlyList<FieldRow> rows, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return rows;
        var found = new List<FieldRow>();
        var parents = new Stack<FieldRow>(); // Jeszcze niepokazane wiersze nad bieżącym.
        var inside = int.MaxValue; // Głębokość pasującego wiersza, którego zawartość pokazujemy.
        foreach (var row in rows)
        {
            if (row.Depth <= inside)
                inside = int.MaxValue;
            while (parents.TryPeek(out var parent) && parent.Depth >= row.Depth)
                parents.Pop();
            var matches = words.All(word => $"{row.Name} {row.Value} {row.Note}".Contains(word, StringComparison.CurrentCultureIgnoreCase));
            if (!matches && inside == int.MaxValue)
            {
                parents.Push(row);
                continue;
            }
            found.AddRange(parents.Reverse());
            parents.Clear();
            found.Add(row);
            if (inside == int.MaxValue)
                inside = row.Depth;
        }
        return found;
    }

    /// <summary>Elementy tablic nie mają własnych nazw, więc dostają numer.</summary>
    public static string NameOf(ResourceField field, int index) => field.Name.Equals("Item", StringComparison.OrdinalIgnoreCase) ? $"{index + 1}" : field.Name;

    /// <param name="readText">Czyta tekst, który wskazuje pole.</param>
    public static IEnumerable<FieldRow> Create(IReadOnlyList<ResourceField> fields, Func<ResourceLink, string?> readText)
    {
        var count = 0;
        return Create(fields, 0, link => link.File is { Extension: ".txt" } && count++ < MaxTexts && readText(link) is { Length: > 0 } text
            ? $"„{(text.Length > MaxText ? $"{text[..MaxText]}…" : text)}”" : "");
    }

    private static IEnumerable<FieldRow> Create(IReadOnlyList<ResourceField> fields, int depth, Func<ResourceLink, string> describe)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var name = NameOf(field, i);
            if (field.Object is { } inline)
                yield return new(name, $"obiekt {inline.Type}", depth, false);
            else if (field.Link is { } link)
                yield return new(name, link.ObjectId is null ? link.Path : $"{link.Path}, obiekt {link.ObjectId}", depth, link.IsMissing,
                    link.IsMissing ? null : link.File, link.ObjectId is null ? describe(link) : "");
            else if (field.Fields.Count == 0)
                yield return new(name, field.Text, depth, false);
            else if (IsShort(field.Fields))
                yield return new(name, string.Join("   ", field.Fields.Select(item => item.Name.Length == 1 ? $"{item.Name} {item.Text}" : item.Text)), depth, false);
            else
            {
                yield return new(name, "", depth, false);
                foreach (var row in Create(field.Fields, depth + 1, describe))
                    yield return row;
            }
        }
    }

    // Wektory (x, y, z) i krótkie tablice liczb mieszczą się w jednym wierszu.
    private static bool IsShort(IReadOnlyList<ResourceField> fields) => fields.Count <= 6
        && fields.All(field => field is { Link: null, Object: null, Fields.Count: 0, Text.Length: < 12 }
            && (field.Name.Length == 1 || NameOf(field, 0) == "1"));
}

/// <summary>Panel właściwości zaznaczonej części.</summary>
internal sealed record PartDetails(PartNode Node, ResourceObject? Object, ContentPreview? Preview, string? Problem)
{
    private const int MissingShown = 10;

    public string Name => Node.Name;
    public string Kind => Node.Kind;
    public string? Type => Object is null ? null : $"Typ XDB: {Object.Type}";
    public string Path => Node.Path;
    public bool CanShow => Node.File is not null;

    /// <summary>Uwaga, że plik jest pokazany w innej wersji, niż wczyta gra.</summary>
    public string? Version => Node.File is { Chosen: { } chosen, Winner: var winner } ? $"Wybrana wersja: {chosen.Source.Name}. Gra wczyta: {winner.Source.Name}." : null;
    public FieldRow[] Rows { get; } = [.. Object is null ? [] : FieldRow.Create(Object.Fields, Node.ReadText), .. Preview?.Rows ?? []];
    public string? Facts => Preview?.Facts;

    /// <summary>Treść tekstu, skryptu albo zapis XDB. Null, gdy to plik z danymi.</summary>
    public string? Text { get; init; }
    public bool HasSource => Node.HasSource && Text is not null;

    public string? Warning { get; } = Problem ?? Preview?.Problem ?? (Node.IsMissing
        ? "Gra nie ma tego pliku ani obiektu, więc to odwołanie prowadzi donikąd."
        : Object is null ? null : DescribeMissing([.. FindMissing(Object.Fields)]));

    private static string? DescribeMissing(string[] missing) => missing.Length == 0 ? null
        : $"Wskazuje, a gra tego nie ma:\n{string.Join('\n', missing.Take(MissingShown))}"
            + (missing.Length > MissingShown ? $"\ni jeszcze {missing.Length - MissingShown:N0}" : "");

    private static IEnumerable<string> FindMissing(IReadOnlyList<ResourceField> fields) => fields
        .SelectMany(field => field.Link is { IsMissing: true } link ? [link.Path] : FindMissing(field.Object?.Fields ?? field.Fields))
        .Distinct();
}

/// <summary>Obiekt wskazany w podglądzie sceny.</summary>
internal sealed record ChosenObject(SceneObject Source, SceneObjectFacts About)
{
    public string Name => About.Name;
    public string Facts => About.Facts;
    public string? Path => About.File?.Path;
    public bool HasFile => About.File is not null;
}

/// <summary>Stan widoku Obiekt: otwarty plik, drzewo jego części i zaznaczona część.</summary>
internal sealed class ObjectModel : INotifyPropertyChanged
{
    private readonly CoreSession _session;
    private IResourceLibrary? _library; // Ten, z którego jest podgląd. Po zmianach w edytorze graficznym nie jest to spis gry.
    private IResourceLibrary? _source;
    private const int MaxText = 200_000;

    private string? _path;
    private bool _hasImage;

    // Podgląd wyjaśnia, dlaczego nie ma modelu, i to jest ważniejsze niż zapis pliku.
    private bool _hasReason;
    private ModelContent? _rootModel;
    private IReadOnlyList<ModelAnimation> _rootAnimations = [];
    private AnimationChoice? _wantedAnimation;
    private ObjectVariant? _shownVariant;
    private PartNode? _selected;
    private PartDetails? _selectedDetails;
    private int _choice;
    private (FieldRow[]? Rows, string Filter, IReadOnlyList<FieldRow> Shown) _fields = (null, "", []);

    public ObjectModel(CoreSession session)
    {
        _session = session;
        Player = new(session);
        Sound = new(session);
        Exchange = new(session);
        Exchange.ShownChanged += () => Open(_path);
        Exchange.PropertyChanged += (_, _) => PropertyChanged?.Invoke(this, new(nameof(ChosenMesh)));
        PropertyChangedEventManager.AddHandler(session, FollowLibrary, ""); // Zamknięta karta nie może zostać w pamięci.
        Open(null);
    }

    /// <summary>Czy karta jest na ekranie. Ukryta czeka z odczytem nowego spisu, bo w innych kartach mogą być całe mapy.</summary>
    public bool IsActive
    {
        get;
        set
        {
            field = value;
            Player.IsVisible = value;
            Exchange.IsActive = value;
            FollowLibrary(null, null);
        }
    }

    private void FollowLibrary(object? sender, PropertyChangedEventArgs? e)
    {
        // Nowy spis zna dokładniejsze rodzaje plików, a po odświeżeniu gry albo wyborze wersji także inną zawartość.
        if (IsActive && _source != _session.PreviewLibrary)
            Open(_path);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<PartNode> Roots { get; private set; } = [];
    public PartDetails? Details { get; private set; }

    /// <summary>Szukany tekst na liście pól.</summary>
    public string FieldFilter
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Fields)));
        }
    } = "";

    /// <summary>Widoczne pola. Ta sama lista przy każdym odczycie, żeby tabela nie gubiła miejsca.</summary>
    public IReadOnlyList<FieldRow> Fields
    {
        get
        {
            if (_fields.Rows != Details?.Rows || _fields.Filter != FieldFilter)
                _fields = (Details?.Rows, FieldFilter, FieldRow.Filter(Details?.Rows ?? [], FieldFilter));
            return _fields.Shown;
        }
    }

    /// <summary>Tekstura zaznaczonej części albo null.</summary>
    public BitmapSource? Image => HasImage ? ContentPreview.CreateImage(Details!.Preview!.Texture!, ShowsAlpha) : null;
    public bool HasImage => _hasImage && !HasText;

    /// <summary>Model zaznaczonej części, a gdy ona go nie ma, całego otwartego obiektu.</summary>
    public ModelContent? Model { get; private set; }
    public bool HasModel => Model is not null && !HasImage && !HasText && !HasSound;

    /// <summary>Tekst i skrypt widać zawsze, a zapis XDB na żądanie albo wtedy, gdy obiekt nie ma nic innego do pokazania.</summary>
    public bool HasText => Details?.Text is not null && (ShowsSource || !Details.HasSource || Model is null && !_hasImage && !_hasReason && !Sound.HasSound);

    /// <summary>Początek tekstu. Pole tekstowe przy bardzo długim pliku przestaje odpowiadać.</summary>
    public string? Text => !HasText ? null : Details!.Text is { Length: > MaxText } text ? text[..MaxText] : Details.Text;
    public string TextNote => HasText && Details!.Text!.Length > MaxText ? $"To początek pliku: {MaxText:N0} z {Details.Text.Length:N0} znaków. Całość ma zapisana kopia." : "";

    public bool ShowsSource
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    /// <summary>Mapa ma dwa piętra, a w podglądzie jest jedno z nich.</summary>
    public bool HasTwoFloors => Model?.Scene is { HasTwoFloors: true };

    public bool ShowsUnderground
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            // Piętro należy do całej mapy, więc zaznaczenie wraca na nią.
            if (Roots is not [var root])
                return;
            if (root.IsSelected)
                Select(root);
            else
                root.IsSelected = true;
        }
    }

    /// <summary>Wyglądy zaznaczonej części, na przykład kolory graczy. Pusta lista, gdy ma tylko jeden.</summary>
    public IReadOnlyList<ObjectVariant> Variants { get; private set; } = [];
    public bool HasVariants => Variants.Count > 0;

    public ObjectVariant? SelectedVariant
    {
        get => _shownVariant;
        set
        {
            // Przy wymianie listy pole wyboru zgłasza na chwilę brak wyboru.
            if (value is null || _selected is not { } node || Variants.ToList().IndexOf(value) is not (>= 0 and var index) || index == node.Variant)
                return;
            (node.Variant, _shownVariant) = (index, value);
            _wantedAnimation = Player.Selected;
            Select(node);
        }
    }

    public PreviewOptions Preview => _session.Preview;

    public bool SharpTextures
    {
        get => _session.SharpTextures;
        set
        {
            _session.SharpTextures = value;
            PropertyChanged?.Invoke(this, new(nameof(SharpTextures)));
        }
    }

    public bool ShowsOutlines
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(ShowsOutlines)));
        }
    }

    public bool IsGhostTurn
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsGhostTurn)));
        }
    }

    /// <summary>Obiekt wskazany w podglądzie sceny albo null. Jego pola są wtedy we właściwościach.</summary>
    public ChosenObject? Chosen { get; private set; }
    public bool HasChosen => Chosen is not null;

    public string ViewHint => (Model?.Scene is null ? "" : "Kliknij obiekt, żeby go wskazać. ") + "Lewy przycisk obraca, prawy przesuwa, kółko zbliża.";

    public async void Choose(SceneObject? source)
    {
        var choice = ++_choice;
        if (source is null || _library is not { } library || _selected is not { } parent)
        {
            if (Chosen is null)
                return;
            (Chosen, Details) = (null, _selectedDetails);
            PropertyChanged?.Invoke(this, new(null));
            return;
        }
        var facts = await Task.Run(() => library.ReadSceneObject(source));
        var details = parent.CreatePart(source) is { } node ? (await ReadDetails(node)).Details : null;
        if (choice != _choice)
            return; // W tym czasie wskazano albo otwarto co innego.
        (Chosen, Details) = (new(source, facts), details ?? _selectedDetails);
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Scena ma własny początek kamery, a pojedynczy model jest pokazywany w całości.</summary>
    public string ResetText => Model?.Scene is null ? "Pokaż cały model" : "Widok początkowy";
    public string ModelProblems => Model is null ? "" : string.Join('\n', Model.Problems);
    public bool HasProblems => Model is { Problems.Count: > 0 };
    public string ProblemsText => $"Uwagi: {Model?.Problems.Count ?? 0:N0}";
    public IModelRenderer? Renderer => _session.Renderer;
    public AnimationPlayer Player { get; }
    public SoundPreview Sound { get; }

    /// <summary>Wymiana modelu z edytorem grafiki.</summary>
    public ExchangeModel Exchange { get; }

    /// <summary>Siatka zaznaczona w panelu wymiany.</summary>
    public string? ChosenMesh => Exchange.ChosenMesh;

    /// <summary>Co jest w podglądzie. Ten sam obiekt po zmianach nie przestawia kamery.</summary>
    public string? Subject => _selected is null ? null : $"{_path}|{_selected.Path}|{_selected.Label}|{_selected.Variant}|{ShowsUnderground}";

    /// <summary>Czy zaznaczona część jest dźwiękiem.</summary>
    public bool HasSound => Sound.HasSound && !HasText;

    /// <summary>Dlaczego nie ma czego pokazać.</summary>
    public string PreviewNote { get; private set; } = "";
    public string PreviewTitle => HasText ? "Podgląd tekstu" : HasSound ? "Podgląd dźwięku" : HasImage ? "Podgląd tekstury" : HasModel ? $"Podgląd 3D: {Model!.Name}" : "Podgląd 3D";

    public SceneLighting Lighting { get; } = new();

    public bool ShowsAlpha
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Image)));
        }
    }

    /// <summary>Efekt jest w projektancie klockiem, a nie obiektem.</summary>
    public string DesignerText => Roots is [{ File: { } file }] && BlockPalette.IsBlock(file) ? "Dodaj do projektanta efektów" : "Składaj w projektancie efektów";

    /// <summary>Postać z gry, której ruchy da się zmienić w zakładce Animacje.</summary>
    public bool HasMoves => Roots is [{ File.ObjectType: "Character" }];

    /// <summary>Obiekt mapy, z którego można zrobić własny.</summary>
    public bool IsTemplate => Roots is [{ File: { } file }] && MapObjectType.Find(file.ObjectType) is not null;

    public bool IsEmpty => Roots.Count == 0;
    public string EmptyText { get; private set; } = "";

    public void Open(string? path)
    {
        var isNew = path != _path || _source != _session.PreviewLibrary;
        if (_source != _session.PreviewLibrary)
            Lighting.Find(_session.PreviewLibrary);
        // Nowy spis otwiera ten sam obiekt ponownie. Wybrana animacja ma wtedy grać dalej.
        _wantedAnimation = path == _path ? Player.Selected : null;
        var isSame = path == _path && Model is not null;
        if (path != _path)
            (Roots, ShowsUnderground, ShowsSource) = ([], false, false);
        (_source, _path) = (_session.PreviewLibrary, path);
        if (isNew)
            Exchange.Open(_source, path is null ? null : _source?.GetFile(path));
        _library = Exchange.Shown ?? _source;
        var file = path is null ? null : _library?.GetFile(path);
        EmptyText = path is null ? "Wybierz w zasobach plik, na przykład postać, model albo teksturę, i otwórz go."
            : _session.IsLibraryLoading ? "Wczytywanie spisu plików…"
            : $"Gra nie ma już pliku {path}.";
        Roots = file is null ? [] : [new(_library!, file) { IsExpanded = true, IsSelected = true }];
        _choice++;
        // Ten sam obiekt zostaje na ekranie, aż będzie gotowy nowy, żeby podgląd nie mrugał po każdym zapisie w edytorze.
        if (!isSame || file is null)
        {
            (Variants, _shownVariant) = ([], null);
            (Details, Model, _rootModel, _rootAnimations, _hasImage) = (null, null, null, [], false);
            (Chosen, _selected, _selectedDetails) = (null, null, null);
            Player.Show(_library, null, [], null);
            Sound.Show(null);
        }
        PreviewNote = IsEmpty ? "Tu pojawi się model otwartego obiektu." : "Wczytywanie…";
        PropertyChanged?.Invoke(this, new(null));
        if (!IsEmpty)
            Select(Roots[0]);
    }

    public async void Select(PartNode node)
    {
        var (underground, variant, library, subject) = (ShowsUnderground, node.Variant, _library, Subject);
        IReadOnlyList<ObjectVariant> variants = [];
        var (details, root) = await ReadDetails(node);

        ModelContent? model = null;
        IReadOnlyList<ModelAnimation> animations = [];
        // Animacja i zestaw same nie mają modelu. W drzewie postaci należą do niej, a otwarte osobno do kogoś, kto ich używa.
        var isAnimation = root?.Type is "BasicSkelAnim" or "AnimSet";
        var belongsToRoot = isAnimation && !Roots.Contains(node) && _rootModel is not null;
        string? note = null;
        try
        {
            if (!belongsToRoot)
            {
                // Lista zostaje także wtedy, gdy wybranego wyglądu nie da się odczytać, bo pozwala wrócić do innego.
                variants = await Task.Run(() => node.FindVariants(root));
                var source = variants.ElementAtOrDefault(variant)?.Source ?? root;
                (model, animations) = await Task.Run(() => node.ReadModel(source, underground) is { } found ? (found, node.FindAnimations(source)) : (null, []));
            }
            if (isAnimation && model is null)
                note = _library is { HasLinks: true } ? "Żadna postać ani efekt nie używa tej animacji, więc nie ma jej na czym pokazać."
                    : "Animację pokaże model postaci albo efektu, który jej używa. Program zna go dopiero po odczycie powiązań.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            note = $"Nie da się pokazać modelu. {e.Message}";
        }
        if (library != _library)
            return; // W tym czasie obiekt otworzył się jeszcze raz, z nowszych plików.
        if (Roots.Contains(node) && underground == ShowsUnderground && variant == node.Variant)
            (_rootModel, _rootAnimations) = (model, animations);
        if (!node.IsSelected || underground != ShowsUnderground || variant != node.Variant)
            return; // W tym czasie zaznaczono co innego.
        var previous = Model;
        _shownVariant = null;
        (Chosen, _selected, _selectedDetails) = (null, node, details);
        _choice++;
        (Details, Model, Variants, PreviewNote) = (details, model ?? _rootModel, variants, note ?? "Ten obiekt nie ma modelu.");
        _hasReason = note is not null;
        Sound.Show(details.Preview?.Sound);
        if (Sound.HasSound)
            Player.Pause(); // Sam dźwięk zasłania model, a dźwięk animacji by go zagłuszał.
        _hasImage = model is null && details.Preview is { HasTexture: true };
        PropertyChanged?.Invoke(this, new(null));
        // Pole wyboru gubi zaznaczenie, które dostaje razem z nową listą.
        _shownVariant = variants.ElementAtOrDefault(variant);
        PropertyChanged?.Invoke(this, new(nameof(SelectedVariant)));

        if (Model != previous)
        {
            Lighting.ShowScene(Model?.Scene?.Light);
            var list = model is null ? _rootAnimations : animations;
            // Efekt i jego model bez ruchu nic nie mówią, więc grają od razu.
            var plays = isAnimation || Model is { Parts.Count: 0 } || list.Any(animation => animation.Effect is not null || animation.ObjectEffect is not null);
            var isSame = previous is not null && subject == Subject;
            Player.Show(_library, Model, list, _wantedAnimation ?? (isSame ? Player.Selected : null) ?? (plays && list.Count > 0 ? new(list[0]) : null), isSame);
            _wantedAnimation = null;
        }
        if (belongsToRoot && root!.Type == "BasicSkelAnim")
            Player.SelectFile(node.Path);
    }

    private static async Task<(PartDetails Details, ResourceObject? Root)> ReadDetails(PartNode node)
    {
        ResourceObject? root = null;
        try
        {
            root = await node.ReadAsync();
            return (await Task.Run(() =>
            {
                var preview = node.ReadPreview(root);
                return new PartDetails(node, root, preview, null) { Text = preview?.Text ?? node.ReadSource() };
            }), root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Zapis uszkodzonego pliku pomaga znaleźć błąd.
            return (new(node, null, null, e.Message) { Text = await Task.Run(node.ReadSource) }, root);
        }
    }
}
