using System.ComponentModel;
using System.Windows.Controls;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Lista elementów biblioteki z wyszukiwaniem i wyborem kilku naraz. Korzysta z niej zakładka i projektant modeli.</summary>
internal abstract class LibraryRows : INotifyPropertyChanged
{
    protected static readonly LibraryKind AnyKind = new("", "Każdy rodzaj");
    protected static readonly LibrarySet AnySet = new("", "Wybierz komplet", []);

    protected LibraryRows(LibraryShelf shelf)
    {
        Shelf = shelf;
        shelf.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not null)
                return;
            if (_library != Shelf.Sets)
                ReadSets();
            Filter();
        };
        ReadSets();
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

    // Komplety

    private IReadOnlyList<LibrarySet>? _library;
    private LibrarySet _set = AnySet;

    public IReadOnlyList<LibrarySet> Sets { get; private set; } = [];
    public bool HasSets => Sets.Count > 1;
    public bool HasSet => _set != AnySet;

    /// <summary>Wybrany komplet. Na liście są wtedy tylko jego elementy i wszystkie są zaznaczone.</summary>
    public LibrarySet Set
    {
        get => _set;
        set
        {
            if (value is null || value == _set)
                return;
            _set = value;
            SetName = HasSet ? value.Name : "";
            if (HasSet)
                ClearFilters();
            Filter();
            ShowSet();
            if (HasSet)
                Select(Rows);
            ShowSelected(); // Te same elementy mogą mieć w komplecie wybrane inne części.
            Refresh();
        }
    }

    public string SetName
    {
        get;
        set
        {
            field = value;
            Tell(nameof(SetName));
            Tell(nameof(CanSaveSet));
            Tell(nameof(CanRenameSet));
            Tell(nameof(SetHint));
        }
    } = "";

    public bool CanSaveSet => Selected.Count > 0 && SetName.Trim().Length > 0;
    public bool CanRenameSet => HasSet && SetName.Trim() is { Length: > 0 } name && name != _set.Name && FindSet(name) is null;

    /// <summary>Co się stanie z kompletem o tej nazwie.</summary>
    public string SetHint => CanSaveSet && FindSet(SetName.Trim()) is { } known ? $"Komplet „{known.Name}” dostanie zaznaczone elementy w miejsce dotychczasowych." : "";

    private LibrarySet? FindSet(string name) => Shelf.Sets.FirstOrDefault(set => set.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Zaznaczone elementy w takiej postaci, w jakiej trafiają do kompletu.</summary>
    public virtual IReadOnlyList<LibrarySetItem> SetItems => [.. Selected.Select(tile => _set.Items.FirstOrDefault(item => item.Item == tile.Id) ?? new(tile.Id))];

    public void SaveSet()
    {
        if (CanSaveSet && Shelf.SaveSet(SetName, SetItems) is { } saved)
            Set = Sets.First(set => set.Id == saved.Id);
    }

    public void RenameSet()
    {
        if (CanRenameSet)
            Shelf.RenameSet(_set, SetName);
    }

    public void RemoveSet()
    {
        if (HasSet)
            Shelf.RemoveSet(_set);
    }

    protected virtual void ShowSet()
    {
    }

    /// <summary>Wybrany komplet mógł się zmienić albo zniknąć.</summary>
    private void ReadSets()
    {
        _library = Shelf.Sets;
        Sets = [AnySet, .. _library];
        if (!HasSet)
            return;
        var name = _set.Name;
        _set = _library.FirstOrDefault(set => set.Id == _set.Id) ?? AnySet;
        if (_set.Name != name)
            SetName = HasSet ? _set.Name : "";
    }

    public virtual void ClearFilters() => (OnlyFavorites, Kind, Text) = (false, AnyKind, "");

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
        LibraryTile[] rows = [.. Shelf.Tiles.Where(tile => (!HasSet || _set.Items.Any(item => item.Item == tile.Id)) && (Kind.Id.Length == 0 || tile.Item.Kind == Kind.Id) && (!OnlyFavorites || tile.IsFavorite) && tile.Item.Matches(Text) && IsShown(tile.Item))];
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
