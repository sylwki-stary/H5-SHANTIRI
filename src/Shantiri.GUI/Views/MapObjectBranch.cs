using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Drzewo jednego klocka: wszystkie odnośniki aż do końca. Zaznaczone miejsce można podmienić.</summary>
internal sealed class BranchTree : INotifyPropertyChanged
{
    // Tyle odnośników mieści się w drzewie bez przewijania, więc nie ma po co ich zwijać.
    private const int FewLinks = 8;

    private readonly Dictionary<string, bool> _expanded = [];
    private string? _selected;
    private bool _isShowing;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Użytkownik wybrał inne miejsce.</summary>
    public event Action? Moved;

    public IReadOnlyList<BranchRow> Rows { get; private set; } = [];

    public BranchNode? Root { get; private set; }

    /// <summary>Zaznaczone miejsce, a gdy już go nie ma, sam klocek.</summary>
    public BranchNode? Selected => Root is null ? null : Root.All.FirstOrDefault(node => node.Id == _selected) ?? Root;

    /// <summary>
    /// Miejsce, które zmienia wybór z listy. Obraz DDS podmienia się razem z teksturą, która podaje jego rozmiar i format.
    /// </summary>
    public BranchNode? Target => Selected is { Link.Field: "DestName", Parent: { CanChange: true } texture } ? texture : Selected is { CanChange: true } node ? node : null;

    /// <summary>Dlaczego zaznaczonego miejsca nie da się podmienić, albo co jest z nim nie tak.</summary>
    public string Note => Selected is not { } node ? ""
        : node.IsFixed ? "To miejsce jest zapisane w środku pliku Shared. Podmień cały klocek albo wybierz jeden z plików niżej."
        : Target is null ? node.Link.Field == "uid" ? "To same dane bez odnośników. Podmień plik, który je wskazuje." : "Tego miejsca program jeszcze nie podmienia."
        : node.Problem;

    public void Clear() => Show(null, _ => "");

    /// <summary>Przechodzi do klocka, bez względu na to, co było zaznaczone przedtem.</summary>
    public void SelectRoot() => _selected = null;

    /// <summary>Zaznacza miejsce i rozwija drogę do niego. Gałąź, której jeszcze nie ma, otworzy się od razu na nim.</summary>
    public void Select(BranchNode place, Func<BranchNode, string> describe)
    {
        _selected = place.Id;
        for (var node = place.Parent; node is not null; node = node.Parent)
            _expanded[node.Id] = true;
        if (Root is not null)
            Show(Root, describe);
        Moved?.Invoke();
    }

    /// <param name="describe">Skąd jest plik.</param>
    public void Show(BranchNode? root, Func<BranchNode, string> describe)
    {
        Root = root;
        Rows = root is null ? [] : [Create(root, 0)];
        // Drzewo, które traci zaznaczoną pozycję, samo zaznacza pierwszą. To nie jest wybór użytkownika.
        _isShowing = true;
        PropertyChanged?.Invoke(this, new(null));
        foreach (var row in Rows.SelectMany(row => row.All))
            row.IsSelected = row.Node == Selected;
        _isShowing = false;

        BranchRow Create(BranchNode node, int depth) => new(node, describe(node), [.. node.Links.Select(child => Create(child, depth + 1))],
            _expanded.GetValueOrDefault(node.Id, depth == 0 || depth < 3 && node.Links.Count is > 0 and <= FewLinks), node == Selected, Expand, Select);
    }

    /// <summary>Odświeża sam opis plików, na przykład po zapisaniu kopii.</summary>
    public void Update(Func<BranchNode, string> describe)
    {
        foreach (var row in Rows.SelectMany(row => row.All))
            row.Status = describe(row.Node);
    }

    private void Expand(BranchRow row) => _expanded[row.Node.Id] = row.IsExpanded;

    private void Select(BranchRow row)
    {
        if (_isShowing || Selected == row.Node)
            return;
        _selected = row.Node.Id;
        PropertyChanged?.Invoke(this, new(nameof(Note)));
        Moved?.Invoke();
    }
}

/// <summary>Miejsce w drzewie klocka.</summary>
internal sealed class BranchRow(BranchNode node, string status, IReadOnlyList<BranchRow> children, bool isExpanded, bool isSelected, Action<BranchRow> expand, Action<BranchRow> select)
    : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public BranchNode Node => node;
    public IReadOnlyList<BranchRow> Children => children;
    public IEnumerable<BranchRow> All => children.SelectMany(child => child.All).Prepend(this);

    public string Title => node.Link.Title;
    public string Value => node.Link.IsInline ? "w tym samym pliku" : node.Link.File is { } file ? node.Link.Type is null ? file.Name : file.ShortName
        : node.Link.Path.Length > 0 ? node.Link.Path : "brak";
    public string Icon => node.Link.File is { } file ? ResourceText.Icon(file.Kind) : "IconFile";
    public string About => $"Pole {node.Link.Field}" + (node.Link.Type is { } type ? $", pasuje tu {type}" : "") + (node.Link.Path.Length > 0 ? $"\n{node.Link.Path}" : "")
        + (node.Problem.Length > 0 ? $"\n{node.Problem}" : "");

    /// <summary>W tym miejscu nic nie ma, ale może być.</summary>
    public bool IsFree => !node.Link.IsInline && node.Link.Path.Length == 0;
    public bool IsMissing => node.Link.Path.Length > 0 && node.Link.File is null;

    public string Status
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Status)));
        }
    } = status;

    public bool IsExpanded
    {
        get;
        set
        {
            field = value;
            expand(this);
        }
    } = isExpanded;

    public bool IsSelected
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
            if (value)
                select(this);
        }
    } = isSelected;

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Title}: {Value}{(Status.Length > 0 ? $", {Status}" : "")}";
}
