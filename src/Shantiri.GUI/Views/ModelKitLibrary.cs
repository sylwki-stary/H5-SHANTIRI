using System.Globalization;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Ile trójkątów może mieć plik wzięty z biblioteki.</summary>
/// <param name="Value">Null oznacza, że program niczego nie upraszcza.</param>
internal sealed record LimitChoice(int? Value)
{
    public static IReadOnlyList<LimitChoice> All { get; } = [.. new int?[] { null, 100_000, 50_000, 20_000, 10_000, 5_000, 2_000 }.Select(value => new LimitChoice(value))];

    public override string ToString() => Value is { } value ? $"Do {value:N0} trójkątów" : "Jak w pliku";
}

/// <summary>Część pliku z biblioteki, którą można wziąć albo pominąć.</summary>
/// <param name="item">Element, z którego jest.</param>
// Klasa, bo lista gubi pozycje, których skrót zmienia się po zaznaczeniu.
internal sealed class PieceTile(LibraryTile item, LibraryPiece piece, string name, PartPicture picture, bool isChosen, Action<PieceTile> changed)
{
    private static int _last;

    public LibraryTile Item => item;
    public string Section => item.Name;
    public string Name => name;
    public LibraryPiece Piece => piece;
    public PartPicture Picture => picture;
    public bool CanChoose => piece.Problem.Length == 0;

    /// <summary>Rośnie z każdym zaznaczeniem. Z dwóch części na to samo miejsce widać tę zaznaczoną później.</summary>
    public int Order { get; private set; } = ++_last;

    public bool IsChosen
    {
        get => field && CanChoose;
        set
        {
            if (value == field)
                return;
            field = value;
            Order = ++_last;
            changed(this);
        }
    } = isChosen;

    public override string ToString() => string.Join(", ", new[]
    {
        name, ResourceText.Count(piece.Triangles, "trójkąt", "trójkąty", "trójkątów"), piece.Problem,
        piece.OpenPoints > 0 ? $"brzeg nie domyka się w {ResourceText.Count(piece.OpenPoints, "punkcie", "punktach", "punktach")}" : "",
    }.Where(text => text.Length > 0));
}

/// <summary>Element do dodania do zestawu.</summary>
/// <param name="Stamp">Wersja pliku.</param>
/// <param name="Pieces">Wybrane części, już dopasowane, w kolejności zakładania. Null, gdy trzeba je dopiero zrobić z pliku.</param>
/// <param name="Keys">Które części wziąć i w jakiej kolejności. Null oznacza wszystkie.</param>
internal sealed record LibraryTake(LibraryItem Item, string Stamp, int? Limit, IReadOnlyList<LibraryPiece>? Pieces, IReadOnlyList<string>? Keys);

/// <summary>
/// Biblioteka otwarta z projektanta modeli, od razu zawężona do tego, co pasuje do jednostki. Zaznaczone elementy przymierza w ruchu, a do zestawu
/// trafiają dopiero po zatwierdzeniu.
/// </summary>
internal sealed class ModelKitLibrary : LibraryRows
{
    private const string PictureKey = "biblioteka:";

    /// <summary>Gęstszy plik dopasowuje się długo, więc przymiarka pokazuje jego lżejszą wersję.</summary>
    private const int MostTried = 50_000, LightLimit = 20_000;

    /// <summary>Tyle ostatnio przymierzanych elementów zostaje w pamięci, więc powrót do nich jest natychmiastowy.</summary>
    private const int Kept = 6;

    private readonly CoreSession _session;
    private readonly PartPictures _pictures;
    private readonly Dictionary<(string Id, string Stamp), bool> _fits = [];
    private readonly List<(FitKey Key, IReadOnlyList<LibraryPiece> Pieces, string Problem)> _fitted = [];
    private readonly HashSet<(string Item, string Piece)> _skipped = [];
    private readonly Dictionary<string, HashSet<string>> _wanted = []; // Części wybrane w komplecie. Pozostałe są pominięte.
    private IModelWorkshop? _workshop;
    private IResourceLibrary? _library;
    private IReadOnlyList<ModelAnimation> _animations = [];
    private AnimationChoice? _animation;
    private ModelKit? _kit;
    private string _unit = "";
    private CancellationTokenSource? _work;
    private FitKey? _fitting;
    private IReadOnlyList<LibraryPiece>? _shown;
    private bool _isWorking;
    private string _tryProblem = "";

    public ModelKitLibrary(CoreSession session, PartPictures pictures, SceneLighting lighting) : base(LibraryShelf.For(session))
    {
        (_session, _pictures, Lighting) = (session, pictures, lighting);
        Player = new(session) { FindReader = animation => _workshop is { } workshop && _kit is { } kit ? () => workshop.ShowMove(kit, kit.Look, animation) : null };
        Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or nameof(AnimationPlayer.Pose))
                Tell(nameof(Pose));
        };
        Shelf.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null)
                Fit(); // Plik zaznaczonego elementu mógł się zmienić.
        };
        session.PropertyChanged += (_, _) => Tell(nameof(SharpTextures));
    }

    public string Title => _unit.Length > 0 ? $"Z biblioteki: {_unit}" : "Z biblioteki";

    public bool OnlyFitting
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    } = true;

    protected override string NothingFound => OnlyFitting ? "Nic tu nie pasuje. Wyłącz „Tylko pasujące”, żeby zobaczyć całą bibliotekę." : base.NothingFound;

    /// <summary>Co stanie się z zaznaczonymi elementami, które do jednostki nie pasują.</summary>
    public string Warning => Selected.Count(tile => !IsFitting(tile.Item) && tile.Item.IsBody) is > 0 and var count
        ? $"{ResourceText.Count(count, "zaznaczona część ciała ma", "zaznaczone części ciała mają", "zaznaczonych części ciała ma")} inny szkielet, więc trafi do zestawu jako sztywny dodatek." : "";

    /// <param name="unit">Nazwa modelu jednostki.</param>
    /// <param name="animation">Animacja, w której stoi jednostka, albo null.</param>
    /// <param name="items">Elementy, które mają być od razu zaznaczone.</param>
    public void Show(IModelWorkshop workshop, ModelKit kit, string unit, IResourceLibrary library, IReadOnlyList<ModelAnimation> animations, AnimationChoice? animation, IReadOnlyList<LibrarySetItem> items)
    {
        Close();
        (_workshop, _kit, _unit, _library, _animations, _animation) = (workshop, kit, unit, library, animations, animation);
        _fits.Clear();
        if (items.Count > 0)
        {
            Set = AnySet;
            ClearFilters();
            Want(items);
        }
        Shelf.Load();
        LibraryTile[] tiles = [.. items.Select(item => Shelf.Find(item.Item)).OfType<LibraryTile>()];
        OnlyFitting &= tiles.All(tile => IsShown(tile.Item));
        Filter();
        if (tiles.Length > 0)
            Select(tiles);
        Fit();
    }

    public void Close()
    {
        (_workshop, _kit, _library, _animations, _shown, Model, FitText, Problem, _tryProblem) = (null, null, null, [], null, null, "", "", "");
        _work?.Cancel();
        _fitted.Clear();
        _skipped.Clear();
        _wanted.Clear();
        Set = AnySet;
        Select([]);
        Tiles = [];
        _pictures.Forget(PictureKey);
        Player.Show(null, null, [], null);
        Refresh();
    }

    // Komplet

    protected override void ShowSet() => Want(Set.Items);

    private void Want(IReadOnlyList<LibrarySetItem> items)
    {
        _wanted.Clear();
        _skipped.Clear();
        Tiles = []; // Te same części mogą być teraz inaczej zaznaczone.
        foreach (var item in items)
            if (item.Pieces is { } pieces)
                _wanted[item.Item] = [.. pieces];
    }

    private bool IsWanted(LibraryTile tile, LibraryPiece piece) => !_skipped.Contains((tile.Id, piece.Key)) && (!_wanted.TryGetValue(tile.Id, out var keys) || keys.Contains(piece.Key));

    public override IReadOnlyList<LibrarySetItem> SetItems => [.. Selected.Select(tile =>
    {
        var tiles = Tiles.Where(piece => piece.Item == tile).ToArray();
        return tiles.Length == 0 ? new(tile.Id, _wanted.TryGetValue(tile.Id, out var keys) ? [.. keys] : null)
            : new LibrarySetItem(tile.Id, tiles.All(piece => piece.IsChosen || !piece.CanChoose) ? null : [.. tiles.Where(piece => piece.IsChosen).Select(piece => piece.Piece.Key)]);
    }).Where(item => item.Pieces is not { Count: 0 })];

    protected override bool IsShown(LibraryItem item) => HasSet || !OnlyFitting || (item.Facts is not null || item.Units is not null) && item.Suits(_unit, IsFitting(item));

    private bool IsFitting(LibraryItem item)
    {
        if (_workshop is null || item.Facts is not { Bones.Count: > 0 } facts)
            return false;
        return _fits.TryGetValue((item.Id, item.Stamp), out var known) ? known : _fits[(item.Id, item.Stamp)] = _workshop.IsFitting(facts.Bones);
    }

    // Dokładność

    public IReadOnlyList<LimitChoice> Limits => LimitChoice.All;

    public LimitChoice Limit
    {
        get;
        set
        {
            if (value is null || value == field)
                return;
            field = value;
            Fit();
            Refresh();
        }
    } = LimitChoice.All[0];

    public string TrianglesText
    {
        get
        {
            var culture = CultureInfo.CurrentCulture;
            if (_workshop is null || Selected.Count == 0)
                return "";
            var (chosen, isExact) = (0.0, true);
            foreach (var tile in Selected)
            {
                // Lżejsza wersja mówi, jaką częścią pliku są zaznaczone części, a dokładna liczba będzie znana po dodaniu.
                var known = FindShown(tile);
                var (all, taken) = (known?.Pieces.Sum(piece => piece.Triangles) ?? 0, Tiles.Where(piece => piece.Item == tile && piece.IsChosen).Sum(piece => piece.Piece.Triangles));
                if (IsExact(tile) && FindFitted(tile) is not null)
                    chosen += taken;
                else
                    (chosen, isExact) = (chosen + Math.Min(tile.Item.Facts?.Triangles ?? 0, Limit.Value ?? int.MaxValue) * (all > 0 ? (double)taken / all : 1), false);
            }
            return string.Create(culture, $"Zaznaczone: {(isExact ? "" : "około ")}{(isExact ? chosen : 100 * Math.Round(chosen / 100)):N0}. Cała jednostka z gry: {_workshop.Original.Parts.Sum(part => part.Mesh.Indices.Length / 3):N0}.");
        }
    }

    /// <summary>Czego przymiarka nie pokazuje.</summary>
    public string LightText => Selected.Any(tile => !IsExact(tile)) ? "Plik jest gęsty, więc przymiarka pokazuje jego lżejszą wersję. Do zestawu trafi dokładność wybrana powyżej i potrwa to dłużej." : "";

    // Części

    public IReadOnlyList<PieceTile> Tiles { get; private set; } = [];
    public bool HasTiles => Tiles.Count > 0;
    public string TilesText => Tiles.Count > 1 ? "Do zestawu trafią zaznaczone części. Kliknij część, żeby ją pominąć." : "";
    public bool CanAdd => Selected.Count > 0 && (Tiles.Count == 0 && Problem.Length == 0 || Tiles.Any(tile => tile.IsChosen));

    public string AddText
    {
        get
        {
            var count = Tiles.Count(tile => tile.IsChosen);
            return count > 1 ? $"Dodaj do zestawu ({count})" : "Dodaj do zestawu";
        }
    }

    /// <summary>To, co wybrano, w kolejności zakładania.</summary>
    public IReadOnlyList<LibraryTake> Takes => [.. Selected.Select(tile =>
    {
        var (key, tiles) = (CreateKey(tile), Tiles.Where(piece => piece.Item == tile).ToArray());
        PieceTile[] chosen = [.. tiles.Where(piece => piece.IsChosen).OrderBy(piece => piece.Order)];
        return new LibraryTake(tile.Item, key.Stamp, Limit.Value, IsExact(tile) && FindFitted(tile) is not null ? [.. chosen.Select(piece => piece.Piece)] : null,
            chosen.Length == tiles.Length ? null : [.. chosen.Select(piece => piece.Piece.Key)]);
    })];

    private FitKey CreateKey(LibraryTile tile)
    {
        var limit = Limit.Value < tile.Item.Facts?.Triangles ? Limit.Value : null;
        return new(tile.Id, PartLibrary.FindStamp(_session.PartLibrary.GetPath(tile.Item)), tile.Item.Kind, IsExact(tile) ? limit : LightLimit);
    }

    /// <summary>Przymiarka pokazuje dokładnie to, co trafi do zestawu.</summary>
    private bool IsExact(LibraryTile tile) => Math.Min(tile.Item.Facts?.Triangles ?? 0, Limit.Value ?? int.MaxValue) <= MostTried;

    private (FitKey Key, IReadOnlyList<LibraryPiece> Pieces, string Problem)? FindFitted(LibraryTile tile)
    {
        var key = CreateKey(tile);
        return _fitted.FindIndex(known => known.Key == key) is >= 0 and var index ? _fitted[index] : null;
    }

    /// <summary>To samo, a zanim będzie gotowe, poprzednia dokładność albo poprzednia wersja tego elementu.</summary>
    private (FitKey Key, IReadOnlyList<LibraryPiece> Pieces, string Problem)? FindShown(LibraryTile tile) =>
        FindFitted(tile) ?? (_fitted.FindLastIndex(known => known.Key.Id == tile.Id && known.Pieces.Count > 0) is >= 0 and var index ? _fitted[index] : null);

    private void ShowTiles()
    {
        var fitted = Selected.Select(tile => (Tile: tile, Known: FindShown(tile))).Where(tile => tile.Known is not null).Select(tile => (tile.Tile, Known: tile.Known!.Value)).ToArray();
        Problem = string.Join('\n', fitted.Where(tile => tile.Known.Problem.Length > 0).Select(tile => $"{tile.Tile.Name}: {tile.Known.Problem}").Append(_tryProblem).Where(text => text.Length > 0));
        if (fitted.SelectMany(tile => tile.Known.Pieces).SequenceEqual(Tiles.Select(tile => tile.Piece)))
            return;
        var workshop = _workshop!;
        Tiles = [.. fitted.SelectMany(tile => tile.Known.Pieces.Select((piece, number) => new PieceTile(tile.Tile, piece, _kit!.Slots.FirstOrDefault(slot => slot.Id == piece.Slot)?.Name ?? (piece.Key.Length > 0 ? piece.Key : piece.Name),
            _pictures.Get($"{PictureKey}{tile.Known.Key}:{number}", () => workshop.ShowPiece(piece)), IsWanted(tile.Tile, piece), Choose)))];
    }

    private void Choose(PieceTile tile)
    {
        if (tile.IsChosen)
        {
            _skipped.Remove((tile.Item.Id, tile.Piece.Key));
            if (_wanted.TryGetValue(tile.Item.Id, out var keys))
                keys.Add(tile.Piece.Key);
        }
        else
            _skipped.Add((tile.Item.Id, tile.Piece.Key));
        Fit();
        Refresh();
    }

    // Przymiarka

    public AnimationPlayer Player { get; }
    public SceneLighting Lighting { get; }
    public IModelRenderer? Renderer => _session.Renderer;
    public PreviewOptions Preview => _session.Preview;
    public bool SharpTextures => _session.SharpTextures;
    public string? Subject => _kit?.Folder;
    public ModelContent? Model { get; private set; }
    public ModelPose? Pose => Player.Pose;

    /// <summary>Co się teraz robi albo co zrobić dalej.</summary>
    public string FitText { get; private set; } = "";
    public bool IsFittingNow => _fitting is not null;
    public string Problem { get; private set; } = "";
    public string HintText => Selected.Count == 0 ? "Zaznacz element, a program od razu założy go na jednostkę. Z klawiszem Ctrl zaznaczysz kilka." : "";

    protected override void ShowSelected() => Fit();

    /// <summary>
    /// Dopasowuje zaznaczone elementy i zakłada je na jednostkę. Kiedy ktoś szybko przechodzi po liście, przerywa to, co nie jest już potrzebne, i liczy
    /// się tylko ostatni wybór.
    /// </summary>
    private async void Fit()
    {
        if (_isWorking)
        {
            if (_fitting is { } needless && Selected.All(tile => CreateKey(tile) != needless))
                _work?.Cancel();
            return;
        }
        _isWorking = true;
        try
        {
            while (_workshop is { } workshop && _kit is { } kit)
            {
                ShowTiles();
                Refresh();
                LibraryPiece[] pieces = [.. Tiles.Where(tile => tile.IsChosen).OrderBy(tile => tile.Order).Select(tile => tile.Piece)];
                if (_shown is null || !pieces.SequenceEqual(_shown))
                {
                    var (view, problem) = await Read(() => workshop.Try(kit, kit.Look, pieces));
                    if (_workshop != workshop || !ReferenceEquals(_kit, kit))
                        continue; // W tym czasie zamknięto panel albo otwarto go dla innego zestawu.
                    (_shown, _tryProblem) = (pieces, problem);
                    if (view is not null)
                        Put(view.Model);
                }
                else if (Selected.FirstOrDefault(tile => FindFitted(tile) is null) is { } tile)
                    await Fit(workshop, kit, tile);
                else
                    break;
            }
        }
        finally
        {
            _isWorking = false;
            Refresh();
        }
    }

    private async Task Fit(IModelWorkshop workshop, ModelKit kit, LibraryTile tile)
    {
        var (key, path, item) = (CreateKey(tile), _session.PartLibrary.GetPath(tile.Item), tile.Item);
        using var work = new CancellationTokenSource();
        (_work, _fitting, FitText) = (work, key, $"Przymierzam „{item.Name}”.");
        Refresh();
        try
        {
            var (pieces, problem) = await Read(() => workshop.TakeFile(kit, path, item.Name, item.Kind, key.Limit, work.Token));
            if (_workshop != workshop)
                return;
            // Zaznaczone elementy zostają zawsze, choćby było ich więcej.
            _fitted.Add((key, pieces ?? [], problem));
            var used = Selected.Select(CreateKey).ToHashSet();
            while (_fitted.Count > Kept && _fitted.FindIndex(known => !used.Contains(known.Key)) is >= 0 and var old)
                _fitted.RemoveAt(old);
        }
        catch (OperationCanceledException)
        {
            // Wybrano już co innego.
        }
        finally
        {
            (_work, _fitting, FitText) = (null, null, "");
        }
    }

    private static async Task<(T? Value, string Problem)> Read<T>(Func<T> read) where T : class
    {
        try
        {
            return (await Task.Run(read), "");
        }
        catch (Exception e) when (LibraryShelf.IsDiskProblem(e))
        {
            return (null, e.Message);
        }
    }

    private void Put(ModelContent model)
    {
        var isFirst = Model is null;
        Model = model;
        Tell(nameof(Subject));
        Tell(nameof(Model));
        if (isFirst)
            Player.Show(_library, model, _animations, _animation);
        else
            Player.Swap(model);
    }

    /// <summary>Od czego zależy dopasowanie elementu.</summary>
    private readonly record struct FitKey(string Id, string Stamp, string Kind, int? Limit);
}

internal sealed partial class ModelKitModel
{
    private bool _wasPlaying;

    public ModelKitLibrary Library { get; }

    /// <summary>Widać wybór elementów z biblioteki.</summary>
    public bool IsLibrary { get; private set; }

    /// <param name="items">Elementy, które mają być od razu przymierzone.</param>
    public void ShowLibrary(IReadOnlyList<LibrarySetItem>? items = null)
    {
        if (!CanAddFiles || _kit is null || _workshop is not { } workshop || _library is not { } library)
            return;
        EndPlacing();
        (IsLibrary, Result, _wasPlaying) = (true, "", Player.IsPlaying);
        Player.Pause();
        Library.Show(workshop, _kit, library.GetFile(_kit.Model)?.ShortName ?? _kit.Name, library, _animations, Player.Selected is { Animation: not null } played ? played : FindIdle(), items ?? []);
        Refresh();
    }

    public void CloseLibrary()
    {
        IsLibrary = false;
        Library.Close();
        if (_wasPlaying && !Player.IsPlaying)
            Player.TogglePlaying();
        Refresh();
    }

    public void AddFromLibrary()
    {
        if (!IsLibrary || !Library.CanAdd)
            return;
        var takes = Library.Takes;
        CloseLibrary();
        AddItems(takes);
    }

    /// <summary>Otwiera zestaw z elementami wybranymi w zakładce Biblioteka.</summary>
    /// <param name="isTried">Najpierw je przymierza. Bez tego od razu dodaje całe.</param>
    public async void Use(string folder, IReadOnlyList<LibrarySetItem> items, bool isTried)
    {
        if (_kits.FirstOrDefault(kit => kit.Folder == folder) is not { } kit)
            return;
        Page = KitPage.Compose;
        if (_kit?.Folder != kit.Folder || _workshop is null)
            await Open(kit);
        else
        {
            if (IsLibrary)
                CloseLibrary();
            (IsStart, IsBorrow) = (false, false);
        }
        Refresh();
        if (_kit?.Folder != kit.Folder)
            return;
        if (isTried)
            ShowLibrary(items);
        else
            AddItems([.. from item in items
                         join known in _session.PartLibrary.Items on item.Item equals known.Id
                         select new LibraryTake(known, PartLibrary.FindStamp(_session.PartLibrary.GetPath(known)), null, null, item.Pieces)]);
    }

    /// <summary>Dopasowuje elementy do jednostki i zapisuje ich kopie w zestawie, na listach do wyboru.</summary>
    private async void AddItems(IReadOnlyList<LibraryTake> takes)
    {
        if (!CanAddFiles || _workshop is not { } workshop || _kit is not { } start)
            return;
        var (added, problems) = (new List<KitPart>(), new List<string>());
        (_isAdding, HasFailed) = (true, false);
        try
        {
            foreach (var (number, take) in takes.Index())
            {
                var item = take.Item;
                Result = $"Dopasowuję do jednostki „{item.Name}”{(takes.Count > 1 ? $", {number + 1} z {takes.Count}" : "")}.";
                Refresh();
                try
                {
                    var path = _session.PartLibrary.GetPath(item);
                    var pieces = take.Pieces;
                    if (pieces is null)
                    {
                        pieces = await Task.Run(() => workshop.TakeFile(start, path, item.Name, item.Kind, take.Limit));
                        if (take.Keys is { } keys)
                            pieces = [.. keys.Select(key => pieces.FirstOrDefault(piece => piece.Key == key)).OfType<LibraryPiece>()];
                    }
                    foreach (var piece in pieces)
                    {
                        if (_workshop != workshop || _kit is not { } kit)
                            return; // W tym czasie otwarto inny zestaw. Dodane części są już zapisane.
                        if (piece.Problem.Length > 0)
                        {
                            problems.Add($"{piece.Name}: {piece.Problem}");
                            continue;
                        }
                        if (_session.Kits.FindSame(kit, piece.Slot, piece.Content) is { } same)
                        {
                            problems.Add($"{piece.Name}: ta część już jest w zestawie jako „{same.Name}”.");
                            continue;
                        }
                        kit = _session.Kits.AddPart(kit, piece, new(item.Id, take.Stamp, piece.Key, take.Limit), out var part);
                        if (!item.Finish.IsOriginal)
                        {
                            // Materiał, który część ma już z gry, nie jest zmianą.
                            var id = part.Id;
                            part = part with { Finish = item.Finish.Without(await Task.Run(() => workshop.FindFinish(kit, id))) };
                            kit = kit.WithPart(part);
                            if (_workshop != workshop)
                                return;
                        }
                        added.Add(part);
                        if (piece.OpenPoints > 0)
                            problems.Add($"{piece.Name}: brzeg części nie domyka się w {ResourceText.Count(piece.OpenPoints, "punkcie", "punktach", "punktach")}.");
                        Change(kit);
                    }
                }
                catch (Exception e) when (IsDiskProblem(e))
                {
                    problems.Add($"{item.Name}: {e.Message}");
                }
            }
        }
        finally
        {
            FindUpdates();
            EndAdding(workshop, added, problems);
        }
    }
}
