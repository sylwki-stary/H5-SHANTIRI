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

    public ObjectModel(CoreSession session)
    {
        _session = session;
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
    public BitmapSource? Image => Details?.Preview?.Texture is { } texture ? ContentPreview.CreateImage(texture, ShowsAlpha) : null;
    public bool HasImage => Details?.Preview is { HasTexture: true };
    public string PreviewTitle => HasImage ? "Podgląd tekstury" : "Podgląd 3D";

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
        (_library, _path) = (_session.Library, path);
        var file = path is null ? null : _library?.GetFile(path);
        EmptyText = path is null ? "Wybierz w zasobach plik, na przykład postać, model albo teksturę, i otwórz go."
            : _session.IsLibraryLoading ? "Wczytywanie spisu plików…"
            : $"Gra nie ma już pliku {path}.";
        Roots = file is null ? [] : [new(_library!, file) { IsExpanded = true, IsSelected = true }];
        Details = null;
        PropertyChanged?.Invoke(this, new(null));
        if (!IsEmpty)
            Select(Roots[0]);
    }

    public async void Select(PartNode node)
    {
        PartDetails details;
        try
        {
            var root = await node.ReadAsync();
            details = await Task.Run(() => new PartDetails(node, root, node.ReadPreview(root), null));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            details = new(node, null, null, e.Message);
        }
        if (!node.IsSelected)
            return; // W tym czasie zaznaczono co innego.
        Details = details;
        PropertyChanged?.Invoke(this, new(null));
    }
}
