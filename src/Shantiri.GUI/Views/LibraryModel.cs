using System.Globalization;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zakładka Biblioteka: lista z filtrami, duży podgląd i etykiety zaznaczonych elementów.</summary>
internal sealed class LibraryModel : LibraryRows
{
    private const string AnyUnit = "Każda jednostka", Universal = "Uniwersalne", NoUnit = "Bez jednostki", AnyFaction = "Każda frakcja", NoFaction = "Bez frakcji", Different = "Różne";

    private readonly CoreSession _session;
    private Dictionary<string, string[]> _uses = []; // Nazwy zestawów, które mają części z tego elementu.
    private LibraryTile? _shown;
    private string _shownStamp = "";
    private bool _isReading, _isNaming;

    public LibraryModel(CoreSession session) : base(LibraryShelf.For(session))
    {
        _session = session;
        session.PropertyChanged += (_, _) => Refresh();
        Shelf.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null)
                Show(); // Plik zaznaczonego elementu mógł się zmienić.
        };
    }

    // Filtry

    /// <summary>Nowa lista tylko wtedy, gdy nazwy są inne. Pole wyboru gubi zaznaczenie przy każdej podmianie listy i odczytuje ją od nowa bez końca.</summary>
    public IReadOnlyList<string> UnitNames
    {
        get
        {
            string[] names = [AnyUnit, Universal, .. Shelf.Tiles.SelectMany(tile => tile.Item.Units ?? []).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase), NoUnit];
            return names.SequenceEqual(field) ? field : field = names;
        }
    } = [];

    public string Unit
    {
        get;
        set
        {
            if (value is null || value == field)
                return;
            field = value;
            Filter();
        }
    } = AnyUnit;

    public IReadOnlyList<string> FactionFilters { get; } = [AnyFaction, .. KitPalette.All.Select(palette => palette.Name), NoFaction];

    public string FactionFilter
    {
        get;
        set
        {
            if (value is null || value == field)
                return;
            field = value;
            Filter();
        }
    } = AnyFaction;

    public bool CanClear => HasSet || Text.Length > 0 || Kind != AnyKind || OnlyFavorites || Unit != AnyUnit || FactionFilter != AnyFaction;

    public override void ClearFilters()
    {
        base.ClearFilters();
        (Unit, FactionFilter) = (AnyUnit, AnyFaction);
    }

    public void ShowAll()
    {
        Set = AnySet;
        ClearFilters();
    }

    protected override bool IsShown(LibraryItem item) => Unit switch
    {
        AnyUnit => true,
        Universal => item.IsUniversal,
        NoUnit => item.Units is null,
        _ => item.Units?.Contains(Unit, StringComparer.OrdinalIgnoreCase) == true,
    } && FactionFilter switch
    {
        AnyFaction => true,
        NoFaction => item.Faction.Length == 0,
        _ => item.Faction == FactionFilter,
    };

    // Zaznaczone elementy

    private string[] Ids => [.. Selected.Select(tile => tile.Id)];
    private LibraryItem? First => Selected.Count > 0 ? Selected[0].Item : null;
    public bool HasSelected => Selected.Count > 0;
    public bool IsSingle => Selected.Count == 1;
    public string Title => IsSingle ? First!.Name : HasSelected ? $"Zaznaczone: {Selected.Count}" : "";
    public string HintText => HasSelected ? "" : "Zaznacz element, żeby go obejrzeć i zmienić etykiety. Z klawiszem Ctrl zaznaczysz kilka.";
    public string ManyText => Selected.Count > 1 ? "Zmiana etykiety obejmie wszystkie zaznaczone elementy." : "";

    protected override void ShowSelected()
    {
        _isNaming = false;
        Show();
    }

    public string Name
    {
        get => IsSingle ? First!.Name : "";
        set
        {
            if (IsSingle && value.Trim() is { Length: > 0 } name && name != First!.Name)
                Shelf.Change(Ids, item => item with { Name = name });
            Refresh();
        }
    }

    public IReadOnlyList<LibraryKind> ItemKinds => LibraryKind.All;

    public LibraryKind? ItemKind
    {
        get => First is { } first && Selected.All(tile => tile.Item.Kind == first.Kind) ? LibraryKind.Find(first.Kind) : null;
        set
        {
            if (value is not null && value != ItemKind)
                Shelf.Change(Ids, item => item.Kind == value.Id ? item : item with { Kind = value.Id });
        }
    }

    public bool? IsUniversal
    {
        get => !HasSelected || _isNaming ? false : Selected.All(tile => tile.Item.IsUniversal) ? true : Selected.Any(tile => tile.Item.IsUniversal) ? null : false;
        set
        {
            // Odznaczenie samo nic nie zapisuje, bo element bez nazwy jednostki znów byłby uniwersalny.
            _isNaming = value != true;
            if (value == true)
                Shelf.Change(Ids, item => item.IsUniversal ? item : item with { Units = [] });
            Refresh();
        }
    }

    public bool CanNameUnits => IsUniversal != true;

    public string Units
    {
        get => Join(item => item.Units ?? []);
        set
        {
            if (value == Units || value == Different)
                return;
            var units = LibraryItem.ReadLabels(value);
            _isNaming = false;
            Shelf.Change(Ids, item => item with { Units = units.Count > 0 ? units : null });
        }
    }

    public string Tags
    {
        get => Join(item => item.Tags);
        set
        {
            if (value == Tags || value == Different)
                return;
            var tags = LibraryItem.ReadLabels(value);
            Shelf.Change(Ids, item => item with { Tags = tags });
        }
    }

    private string Join(Func<LibraryItem, IReadOnlyList<string>> read)
    {
        var texts = Selected.Select(tile => string.Join(", ", read(tile.Item))).Distinct().ToArray();
        return texts.Length switch { 0 => "", 1 => texts[0], _ => Different };
    }

    public IReadOnlyList<string> Factions { get; } = [NoFaction, .. KitPalette.All.Select(palette => palette.Name)];

    public string? Faction
    {
        get => First is { } first && Selected.All(tile => tile.Item.Faction == first.Faction) ? first.Faction.Length == 0 ? NoFaction : first.Faction : null;
        set
        {
            if (value is null || value == Faction)
                return;
            var name = value == NoFaction ? "" : value;
            Shelf.Change(Ids, item => item with { Faction = name });
        }
    }

    public bool? IsFavorite
    {
        get => !HasSelected ? false : Selected.All(tile => tile.IsFavorite) ? true : Selected.Any(tile => tile.IsFavorite) ? null : false;
        set => Shelf.Change(Ids, item => item.IsFavorite == (value == true) ? item : item with { IsFavorite = value == true });
    }

    public bool CanFindUnits => Shelf.CanCompare && Selected.Any(tile => tile.Item.Facts is { Bones.Count: > 0 });

    public void FindUnits() => Shelf.FindUnits(Ids);

    public bool CanReplace => IsSingle && !Shelf.IsAdding;

    public void Replace(string path)
    {
        if (CanReplace)
            Shelf.Replace(First!, path);
    }

    /// <summary>Nazwa pliku, którą program proponuje dla paczki.</summary>
    public string PackName => ModelKitStore.Clean(HasSet ? Set.Name : IsSingle ? First!.Name : "Biblioteka", "Biblioteka") + PartLibrary.PackExtension;

    public bool CanPack => HasSelected && !Shelf.IsAdding;

    public void WritePack(string path) => Shelf.WritePack(path, Ids);

    public void Remove() => Shelf.Remove(Ids);

    public string RemoveQuestion => IsSingle ? $"Usunąć z biblioteki „{First!.Name}”?" : $"Usunąć z biblioteki {ResourceText.Count(Selected.Count, "zaznaczony element", "zaznaczone elementy", "zaznaczonych elementów")}?";

    public IReadOnlyList<PropertyText> Facts
    {
        get
        {
            if (!IsSingle || First is not { Facts: { } facts } item)
                return [];
            var culture = CultureInfo.CurrentCulture;
            return
            [
                new("Trójkąty", facts.Triangles.ToString("N0", culture)),
                new("Tekstury", facts.Textures.Count > 0 ? string.Join(", ", facts.Textures) : "nie ma, część będzie biała"),
                new("Szkielet", facts.Bones.Count == 0 ? "nie ma" : ResourceText.Count(facts.Bones.Count, "kość", "kości", "kości")),
                new("Wymiary", string.Create(culture, $"{facts.Width:0.##} × {facts.Depth:0.##} × {facts.Height:0.##}")),
                new("W projektancie", Describe(item, facts)),
                new("W zestawach", _uses.TryGetValue(item.Id, out var kits) ? string.Join(", ", kits) : "nie ma"),
                new("Plik", item.File),
            ];
        }
    }

    /// <summary>Co program zrobi z elementem, gdy trafi do zestawu.</summary>
    private static string Describe(LibraryItem item, LibraryFacts facts) => item switch
    {
        { Kind: LibraryKind.Model, Units.Count: > 0 } => "podzieli się na głowę, tułów, ręce, nogi i broń",
        { Units.Count: > 0 } when facts.Bones.Count > 0 => "rusza się tak jak jednostka",
        { Kind: LibraryKind.Weapon or LibraryKind.Shield } => "zastąpi tę, którą jednostka trzyma, albo trafi do ręki",
        { IsBody: true } => "trafi jako sztywny dodatek, bo żadna znana jednostka nie ma takiego szkieletu",
        _ => "trafi jako dodatek na pasującą kość",
    };

    // Podgląd

    /// <summary>Biblioteka pokazuje plik, a nie scenę z gry, więc światło nie zmienia kolorów.</summary>
    public SceneLight Light => SceneLight.Plain;
    public IModelRenderer? Renderer => _session.Renderer;
    public PreviewOptions Preview => _session.Preview;
    public bool SharpTextures => _session.SharpTextures;
    public ModelContent? Model { get; private set; }
    public string? Subject => _shown?.Id;

    /// <summary>Tekst na podglądzie: czego brakuje albo co się dzieje.</summary>
    public string PreviewText { get; private set; } = "";
    public string Problem { get; private set; } = "";

    /// <summary>Czyta zaznaczony element. Kiedy ktoś szybko przechodzi po liście, liczy się tylko ostatni.</summary>
    private async void Show()
    {
        if (_isReading)
            return;
        _isReading = true;
        while (Wanted is var (tile, stamp) && (tile != _shown || stamp != _shownStamp))
        {
            (_shown, _shownStamp, Problem) = (tile, stamp, "");
            if (tile is null)
            {
                (Model, PreviewText) = (null, Selected.Count > 1 ? "Podgląd jest dla jednego elementu." : "");
                Refresh();
                continue;
            }
            PreviewText = "Czytam model.";
            if (Model is null)
                Refresh();
            else
                Tell(nameof(PreviewText));
            try
            {
                var asset = await Shelf.Read(tile.Item);
                (Model, PreviewText, Problem) = (asset?.Model, asset is null ? "Tego pliku nie ma czym przeczytać." : "", asset?.Problem ?? "");
            }
            catch (Exception e) when (LibraryShelf.IsDiskProblem(e))
            {
                (Model, PreviewText, Problem) = (null, "Tego pliku nie da się pokazać.", e.Message);
            }
            Refresh();
        }
        _isReading = false;
        Refresh();
    }

    private (LibraryTile? Tile, string Stamp) Wanted => IsSingle ? (Selected[0], PartLibrary.FindStamp(_session.PartLibrary.GetPath(Selected[0].Item))) : (null, Selected.Count > 1 ? "many" : "");

    // Zestawy

    public IReadOnlyList<KitRow> Kits { get; private set; } = [];
    public bool HasKits => Kits.Count > 0;
    public string KitsText => HasKits ? "" : "Najpierw utwórz zestaw w projektancie modeli.";
    public bool CanUse => HasSelected && SelectedKit is not null;

    public KitRow? SelectedKit
    {
        get;
        set
        {
            field = value ?? field;
            Tell(nameof(CanUse));
        }
    }

    /// <summary>Zestawy zmieniają się w projektancie modeli, więc czyta je każde wejście na zakładkę.</summary>
    public void ReadKits()
    {
        var kits = _session.Kits.Load(out _);
        Kits = [.. kits.Select(kit => new KitRow(kit.Folder, kit.Name))];
        _uses = kits.SelectMany(kit => kit.Parts.Select(part => part.Source?.Item).OfType<string>().Distinct().Select(item => (Item: item, kit.Name))).GroupBy(use => use.Item)
            .ToDictionary(uses => uses.Key, uses => uses.Select(use => use.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToArray());
        var chosen = SelectedKit?.Folder;
        SelectedKit = Kits.FirstOrDefault(kit => kit.Folder == chosen) ?? Kits.FirstOrDefault();
        Refresh();
    }

    public async void Add(IReadOnlyList<string> paths)
    {
        var added = await Shelf.Add(paths);
        if (added.Count == 0)
            return;
        ShowAll();
        Select(added.Select(Shelf.Find).OfType<LibraryTile>());
    }
}
