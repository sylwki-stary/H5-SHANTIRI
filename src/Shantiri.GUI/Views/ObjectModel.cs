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
        Kind = $"{ResourceText.Kind(inline.Kind)} zapisany w pliku {parent.File!.Name}";
        if (FindParts(inline).Any())
            Children = [Loading];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }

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

    /// <summary>Obiekt z pliku XDB albo null, gdy to inny plik.</summary>
    /// <exception cref="InvalidDataException">Plik nie zawiera obiektu.</exception>
    public Task<ResourceObject?> ReadAsync() =>
        _inline is not null || !IsObject ? Task.FromResult(_inline) : Task.Run<ResourceObject?>(() => _library!.ReadObject(File!, _objectId));

    /// <summary>Czyta pliki z danymi, więc wołaj poza wątkiem okna.</summary>
    /// <param name="root">Wynik <see cref="ReadAsync"/>.</param>
    public ContentPreview? ReadPreview(ResourceObject? root) =>
        File is null || IsMissing || _library is null ? null : ContentPreview.Read(_library, File, root);

    /// <summary>Model, który jest tą częścią albo do niej należy. Czyta pliki, więc wołaj poza wątkiem okna.</summary>
    /// <param name="root">Wynik <see cref="ReadAsync"/>.</param>
    public ModelContent? ReadModel(ResourceObject? root) => root is null || _library is null ? null : _library.ReadModel(File!, root);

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
internal sealed record FieldRow(string Name, string Value, int Depth, bool IsMissing)
{
    public Thickness Indent => new(Depth * 14, 0, 0, 0);

    /// <summary>Elementy tablic nie mają własnych nazw, więc dostają numer.</summary>
    public static string NameOf(ResourceField field, int index) => field.Name.Equals("Item", StringComparison.OrdinalIgnoreCase) ? $"{index + 1}" : field.Name;

    public static IEnumerable<FieldRow> Create(IReadOnlyList<ResourceField> fields, int depth = 0)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var name = NameOf(field, i);
            if (field.Object is { } inline)
                yield return new(name, $"obiekt {inline.Type}", depth, false);
            else if (field.Link is { } link)
                yield return new(name, link.ObjectId is null ? link.Path : $"{link.Path}, obiekt {link.ObjectId}", depth, link.IsMissing);
            else if (field.Fields.Count == 0)
                yield return new(name, field.Text, depth, false);
            else if (IsShort(field.Fields))
                yield return new(name, string.Join("   ", field.Fields.Select(item => item.Name.Length == 1 ? $"{item.Name} {item.Text}" : item.Text)), depth, false);
            else
            {
                yield return new(name, "", depth, false);
                foreach (var row in Create(field.Fields, depth + 1))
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
    public FieldRow[] Rows { get; } = [.. Object is null ? [] : FieldRow.Create(Object.Fields), .. Preview?.Rows ?? []];
    public string? Facts => Preview?.Facts;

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

/// <summary>Stan widoku Obiekt: otwarty plik, drzewo jego części i zaznaczona część.</summary>
internal sealed class ObjectModel : INotifyPropertyChanged
{
    private readonly CoreSession _session;
    private IResourceLibrary? _library;
    private string? _path;
    private ModelContent? _rootModel;
    private IReadOnlyList<ModelAnimation> _rootAnimations = [];
    private AnimationChoice? _wantedAnimation;

    public ObjectModel(CoreSession session)
    {
        _session = session;
        Player = new(session.Animator);
        session.PropertyChanged += (_, _) =>
        {
            // Nowy spis zna dokładniejsze rodzaje plików, a po odświeżeniu gry także inną zawartość.
            if (_library != _session.Library)
                Open(_path);
        };
        Open(null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<PartNode> Roots { get; private set; } = [];
    public PartDetails? Details { get; private set; }

    /// <summary>Tekstura zaznaczonej części albo null.</summary>
    public BitmapSource? Image => HasImage ? ContentPreview.CreateImage(Details!.Preview!.Texture!, ShowsAlpha) : null;
    public bool HasImage { get; private set; }

    /// <summary>Model zaznaczonej części, a gdy ona go nie ma, całego otwartego obiektu.</summary>
    public ModelContent? Model { get; private set; }
    public bool HasModel => Model is not null && !HasImage;
    public string ModelProblems => Model is null ? "" : string.Join('\n', Model.Problems);
    public IModelRenderer? Renderer => _session.Renderer;
    public AnimationPlayer Player { get; }

    /// <summary>Dlaczego nie ma czego pokazać.</summary>
    public string PreviewNote { get; private set; } = "";
    public string PreviewTitle => HasImage ? "Podgląd tekstury" : HasModel ? $"Podgląd 3D: {Model!.Name}" : "Podgląd 3D";

    /// <summary>Światła z gry. Bez spisu typów jest tylko jedno, wbudowane.</summary>
    public IReadOnlyList<LightChoice> Lights { get; private set; } = [LightChoice.BuiltIn];

    public LightChoice SelectedLight
    {
        get;
        set
        {
            // Przy wymianie listy pole wyboru zgłasza na chwilę brak wyboru.
            if (value is null)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(SelectedLight)));
            ReadLight(value);
        }
    } = LightChoice.BuiltIn;

    public SceneLight Light { get; private set; } = SceneLight.Default;
    public string LightProblem { get; private set; } = "";

    public bool ShowsAlpha
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Image)));
        }
    }

    public bool IsEmpty => Roots.Count == 0;
    public string EmptyText { get; private set; } = "";

    public void Open(string? path)
    {
        if (_library != _session.Library)
            FindLights(_session.Library);
        // Nowy spis otwiera ten sam obiekt ponownie. Wybrana animacja ma wtedy grać dalej.
        _wantedAnimation = path == _path ? Player.Selected : null;
        (_library, _path) = (_session.Library, path);
        var file = path is null ? null : _library?.GetFile(path);
        EmptyText = path is null ? "Wybierz w zasobach plik, na przykład postać, model albo teksturę, i otwórz go."
            : _session.IsLibraryLoading ? "Wczytywanie spisu plików…"
            : $"Gra nie ma już pliku {path}.";
        Roots = file is null ? [] : [new(_library!, file) { IsExpanded = true, IsSelected = true }];
        (Details, Model, _rootModel, _rootAnimations, HasImage) = (null, null, null, [], false);
        Player.Show(_library, null, [], null);
        PreviewNote = IsEmpty ? "Tu pojawi się model otwartego obiektu." : "Wczytywanie…";
        PropertyChanged?.Invoke(this, new(null));
        if (!IsEmpty)
            Select(Roots[0]);
    }

    public async void Select(PartNode node)
    {
        PartDetails details;
        ResourceObject? root = null;
        try
        {
            root = await node.ReadAsync();
            details = await Task.Run(() => new PartDetails(node, root, node.ReadPreview(root), null));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            details = new(node, null, null, e.Message);
        }

        ModelContent? model = null;
        IReadOnlyList<ModelAnimation> animations = [];
        // Animacja i zestaw same nie mają modelu. W drzewie postaci należą do niej, a otwarte osobno do kogoś, kto ich używa.
        var isAnimation = root?.Type is "BasicSkelAnim" or "AnimSet";
        var belongsToRoot = isAnimation && !Roots.Contains(node) && _rootModel is not null;
        var note = "Ten obiekt nie ma modelu.";
        try
        {
            if (!belongsToRoot)
                (model, animations) = await Task.Run(() => node.ReadModel(root) is { } found ? (found, node.FindAnimations(root)) : (null, []));
            if (isAnimation && model is null)
                note = _library is { HasLinks: true } ? "Żadna postać nie używa tej animacji, więc nie ma jej na czym pokazać."
                    : "Animację pokaże model postaci, która jej używa. Program zna ją dopiero po odczycie powiązań.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            note = $"Nie da się pokazać modelu. {e.Message}";
        }
        if (Roots.Contains(node))
            (_rootModel, _rootAnimations) = (model, animations);
        if (!node.IsSelected)
            return; // W tym czasie zaznaczono co innego.
        var previous = Model;
        (Details, Model, PreviewNote) = (details, model ?? _rootModel, note);
        HasImage = model is null && details.Preview is { HasTexture: true };
        PropertyChanged?.Invoke(this, new(null));

        if (Model != previous)
        {
            var list = model is null ? _rootAnimations : animations;
            Player.Show(_library, Model, list, _wantedAnimation ?? (isAnimation && list.Count > 0 ? new(list[0]) : null));
            _wantedAnimation = null;
        }
        if (belongsToRoot && root!.Type == "BasicSkelAnim")
            Player.SelectFile(node.Path);
    }

    private void FindLights(IResourceLibrary? library)
    {
        var chosen = SelectedLight.File?.Path;
        var files = library is { HasLinks: true } ? library.Find(new() { ObjectType = "AmbientLight" }).Files : [];
        Lights = files.Count == 0 ? [LightChoice.BuiltIn] : [.. files.Select(file => new LightChoice(file))];
        SelectedLight = Lights.FirstOrDefault(light => light.File is { } file && file.Path == chosen)
            ?? Lights.FirstOrDefault(light => light.File is { Name: "0_Default_AmbientLight.xdb" })
            ?? Lights[0];
    }

    private async void ReadLight(LightChoice choice)
    {
        var library = _session.Library;
        var (light, problem) = (SceneLight.Default, "");
        if (choice.File is { } file && library is not null)
        {
            try
            {
                light = await Task.Run(() => library.ReadLight(file));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problem = $"Nie odczytano światła {choice.Name}, więc użyto wbudowanego. {e.Message}";
            }
        }
        if (choice != SelectedLight)
            return;
        (Light, LightProblem) = (light, problem);
        PropertyChanged?.Invoke(this, new(nameof(Light)));
        PropertyChanged?.Invoke(this, new(nameof(LightProblem)));
    }
}

/// <summary>Światło do wyboru: plik z gry albo wbudowane, gdy plików nie ma.</summary>
internal sealed record LightChoice(ResourceFile? File)
{
    public static LightChoice BuiltIn { get; } = new((ResourceFile?)null);

    public string Name => File is null ? SceneLight.Default.Name : Path.GetFileNameWithoutExtension(File.Name);

    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Name;
}
