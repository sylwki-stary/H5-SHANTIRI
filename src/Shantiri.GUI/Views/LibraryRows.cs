using System.ComponentModel;
using System.Windows.Controls;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Lista elementów biblioteki z wyszukiwaniem i wyborem kilku naraz. Korzysta z niej zakładka i projektant modeli.</summary>
internal abstract class LibraryRows : INotifyPropertyChanged
{
    protected static readonly LibraryKind AnyKind = new("", "Każdy rodzaj");

    protected LibraryRows(LibraryShelf shelf)
    {
        Shelf = shelf;
        shelf.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null)
                Filter();
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Lista jest inna, więc okno musi od nowa zaznaczyć wybrane elementy.</summary>
    public event Action? RowsChanged;

    public LibraryShelf Shelf { get; }
    public IReadOnlyList<LibraryTile> Rows { get; private set; } = [];
    public IReadOnlyList<LibraryTile> Selected { get; private set; } = [];

    public IReadOnlyList<LibraryKind> Kinds { get; } = [AnyKind, .. LibraryKind.All];

    public string Text
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    } = "";

    public LibraryKind Kind
    {
        get;
        set
        {
            field = value ?? AnyKind;
            Filter();
        }
    } = AnyKind;

    public bool OnlyFavorites
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    }

    /// <summary>Tekst w miejscu listy, gdy jest pusta.</summary>
    public string EmptyText => Rows.Count > 0 ? "" : Shelf.Tiles.Count > 0 ? NothingFound
        : "Biblioteka jest pusta. Przeciągnij tutaj pliki .glb albo cały folder. Program skopiuje je do siebie, a oryginały zostaną na miejscu.";

    protected virtual string NothingFound => "Żaden element nie pasuje do wyszukiwania.";

    public string CountText => Rows.Count == Shelf.Tiles.Count ? ResourceText.Count(Rows.Count, "element", "elementy", "elementów") : $"{Rows.Count} z {ResourceText.Count(Shelf.Tiles.Count, "elementu", "elementów", "elementów")}";

    protected virtual bool IsShown(LibraryItem item) => true;

    public void Select(IEnumerable<LibraryTile> tiles)
    {
        LibraryTile[] selected = [.. tiles];
        if (selected.SequenceEqual(Selected))
            return;
        Selected = selected;
        ShowSelected();
        Refresh();
    }

    protected virtual void ShowSelected()
    {
    }

    protected void Filter()
    {
        LibraryTile[] rows = [.. Shelf.Tiles.Where(tile => (Kind.Id.Length == 0 || tile.Item.Kind == Kind.Id) && (!OnlyFavorites || tile.IsFavorite) && tile.Item.Matches(Text) && IsShown(tile.Item))];
        if (!rows.SequenceEqual(Rows))
        {
            Rows = rows;
            var left = Selected.Where(rows.Contains).ToArray();
            if (left.Length < Selected.Count)
            {
                Selected = left;
                ShowSelected();
            }
            PropertyChanged?.Invoke(this, new(nameof(Rows)));
            RowsChanged?.Invoke();
        }
        Refresh();
    }

    protected void Refresh() => PropertyChanged?.Invoke(this, new(null));

    protected void Tell(string property) => PropertyChanged?.Invoke(this, new(property));
}

/// <summary>Pilnuje, żeby zaznaczenie na liście kafelków zgadzało się z wybranymi elementami.</summary>
internal sealed class LibrarySelection
{
    private bool _isRestoring;

    public LibrarySelection(ListBox list, LibraryRows rows)
    {
        list.SelectionChanged += (_, _) =>
        {
            if (!_isRestoring)
                rows.Select(list.SelectedItems.Cast<LibraryTile>());
        };
        rows.RowsChanged += Restore;
        rows.PropertyChanged += (_, _) =>
        {
            if (list.SelectedItems.Count != rows.Selected.Count)
                Restore();
        };

        void Restore()
        {
            if (_isRestoring)
                return;
            _isRestoring = true;
            list.SelectedItems.Clear();
            foreach (var tile in rows.Selected.Where(list.Items.Contains))
                list.SelectedItems.Add(tile);
            _isRestoring = false;
        }
    }
}
