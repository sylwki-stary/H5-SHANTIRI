using System.ComponentModel;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Element biblioteki na liście: etykiety, obrazek i to, co wyszło z odczytu.</summary>
internal sealed class LibraryTile(LibraryItem item) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id => Item.Id;
    public LibraryItem Item { get; private set; } = item;
    public BitmapSource? Image { get; private set; }

    /// <summary>Wersja pliku, z której jest obrazek.</summary>
    public string ImageStamp { get; private set; } = "";
    public string Problem { get; private set; } = "";

    public string Name => Item.Name;
    public bool IsFavorite => Item.IsFavorite;
    public bool HasProblem => Problem.Length > 0;
    public string Info => $"{LibraryKind.Find(Item.Kind).Name}, {(Item.IsUniversal ? "uniwersalne" : Item.Units is { Count: > 0 } units ? units.Count == 1 ? units[0] : $"{units[0]} i {units.Count - 1} inne" : "bez jednostki")}";

    public string Hint => string.Join('\n', new[]
    {
        Name, $"Rodzaj: {LibraryKind.Find(Item.Kind).Name}", $"Pasuje do: {(Item.IsUniversal ? "uniwersalne" : Item.Units is { Count: > 0 } units ? string.Join(", ", units) : "żadnej znanej jednostki")}",
        Item.Faction.Length > 0 ? $"Frakcja: {Item.Faction}" : "", Item.Tags.Count > 0 ? $"Etykiety: {string.Join(", ", Item.Tags)}" : "",
        Item.Facts is { } facts ? $"Trójkąty: {facts.Triangles:N0}" : "", Problem,
    }.Where(line => line.Length > 0));

    public void Set(LibraryItem item)
    {
        if (ReferenceEquals(item, Item))
            return;
        Item = item;
        Refresh();
    }

    public void Show(BitmapSource? image, string stamp, string problem)
    {
        (Image, ImageStamp, Problem) = (image ?? Image, stamp, problem);
        Refresh();
    }

    private void Refresh() => PropertyChanged?.Invoke(this, new(null));

    /// <summary>Czyta to program do odczytu ekranu.</summary>
    public override string ToString() => $"{Name}, {Info}";
}

/// <summary>
/// Biblioteka w oknie programu, wspólna dla zakładki i projektanta modeli. W tle czyta nowe pliki, rysuje ich miniatury i szuka jednostek, do których
/// pasują.
/// </summary>
internal sealed class LibraryShelf : INotifyPropertyChanged
{
    private const int PictureSize = 224;

    private static readonly ConditionalWeakTable<CoreSession, LibraryShelf> Known = [];

    private readonly CoreSession _session;
    private readonly Dictionary<string, LibraryTile> _tiles = [];
    private readonly HashSet<string> _compared = []; // Elementy porównane z jednostkami z tego spisu plików.
    private IResourceLibrary? _library;
    private (string Id, string Stamp, LibraryAsset Asset)? _last; // Zaraz po dodaniu elementu widać jego duży podgląd.
    private bool _isWorking, _isLoaded, _isAdding;

    private LibraryShelf(CoreSession session)
    {
        _session = session;
        var window = SynchronizationContext.Current;
        session.PartLibrary.Changed += () =>
        {
            // Pliki kopiują się w tle.
            if (window is null || SynchronizationContext.Current is not null)
                ShowItems();
            else
                window.Post(_ => ShowItems(), null);
        };
        session.PropertyChanged += (_, _) =>
        {
            if (_isLoaded)
                Work(); // Mogły pojawić się powiązania między plikami gry albo inny folder.
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static LibraryShelf For(CoreSession session) => Known.GetValue(session, session => new(session));

    public string Folder => _session.PartLibrary.Folder;

    /// <summary>Tło miniatur z motywu.</summary>
    public Vector3 Background { get; set; }
    public IReadOnlyList<LibraryTile> Tiles { get; private set; } = [];
    public IReadOnlyList<LibrarySet> Sets => _session.PartLibrary.Sets;

    /// <summary>Spis plików gry jest już kompletny, więc wiadomo, do kogo co pasuje.</summary>
    public bool CanCompare => _session.Library is { HasLinks: true };

    /// <summary>Co teraz robi się w tle albo pusty tekst.</summary>
    public string WorkText { get; private set; } = "";

    /// <summary>Co się stało z ostatnio dodanymi plikami.</summary>
    public string Result { get; private set; } = "";
    public bool HasFailed { get; private set; }
    public bool IsAdding => _isAdding;

    public LibraryTile? Find(string? id) => id is null ? null : _tiles.GetValueOrDefault(id);

    /// <summary>Czyta folder biblioteki. Powtórka znajduje pliki, które ktoś dołożył albo zmienił poza programem.</summary>
    public void Load()
    {
        _isLoaded = true;
        IReadOnlyList<string> problems;
        try
        {
            problems = _session.PartLibrary.Load();
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problems = [$"Nie odczytano folderu biblioteki. {e.Message}"];
        }
        _session.Messages.Report("library", [.. problems.Select(text => new Message(MessageSeverity.Warning, text, ViewIds.Library))]);
    }

    /// <summary>Czyta folder, o ile nikt go jeszcze nie czytał.</summary>
    public void LoadOnce()
    {
        if (!_isLoaded)
            Load();
    }

    /// <summary>Kopiuje do biblioteki pliki i całe foldery razem z podfolderami. Nazwa folderu staje się etykietą.</summary>
    /// <returns>Elementy z tych plików, także te, które już w bibliotece były.</returns>
    public async Task<IReadOnlyList<string>> Add(IReadOnlyList<string> paths)
    {
        if (_isAdding)
            return [];
        LoadOnce();
        var (added, known, problems, notes) = (new List<string>(), new List<string>(), new List<string>(), new List<string>());
        (_isAdding, Result, HasFailed) = (true, "Szukam plików.", false);
        Refresh();
        try
        {
            var files = await Task.Run(() => paths.SelectMany(FindFiles).DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToArray());
            if (files.Length == 0)
                problems.Add("Nie ma tu plików .glb. W Blenderze wybierz eksport glTF 2.0 w formacie glTF Binary (.glb).");
            foreach (var (number, (path, tag)) in files.Index())
            {
                Result = $"Kopiuję pliki: {number + 1} z {files.Length}.";
                PropertyChanged?.Invoke(this, new(nameof(Result)));
                try
                {
                    if (path.EndsWith(PartLibrary.PackExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        var pack = await Task.Run(() => _session.PartLibrary.ReadPack(path));
                        added.AddRange(pack.Added);
                        known.AddRange(pack.Known);
                        if (pack.Sets.Count > 0)
                            notes.Add($"Komplety z paczki: {string.Join(", ", pack.Sets)}.");
                        if (pack.Changed > 0)
                            notes.Add($"{ResourceText.Count(pack.Changed, "element z paczki jest inny", "elementy z paczki są inne", "elementów z paczki jest innych")} niż ten sam element w bibliotece. Obie wersje stoją obok siebie.");
                        problems.AddRange(pack.Problems);
                        continue;
                    }
                    if (!path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Biblioteka przyjmuje pliki .glb i paczki .biblioteka. W Blenderze wybierz eksport glTF 2.0 w formacie glTF Binary (.glb).");
                    var item = await Task.Run(() => (Item: _session.PartLibrary.Add(path, tag, out var isNew), IsNew: isNew));
                    (item.IsNew ? added : known).Add(item.Item.Id);
                    if (item.IsNew && Path.GetFileNameWithoutExtension(item.Item.File) != Path.GetFileNameWithoutExtension(path))
                        notes.Add($"„{Path.GetFileName(path)}” różni się od pliku, który już tu był pod tą nazwą, więc stoi obok jako „{item.Item.Name}”. Jeśli to jego nowsza wersja, zaznacz poprzedni i wybierz „Podmień plik…”.");
                }
                catch (Exception e) when (IsDiskProblem(e))
                {
                    problems.Add($"{Path.GetFileName(path)}: {e.Message}");
                }
            }
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problems.Add(e.Message);
        }
        _isAdding = false;
        const int shown = 4;
        string[] lines =
        [
            .. added.Count > 0 ? [$"Dodano do biblioteki: {ResourceText.Count(added.Count, "element", "elementy", "elementów")}."] : (string[])[],
            .. known.Count > 0 ? [$"Takie same elementy już w niej były: {known.Count}."] : (string[])[],
            .. notes.Take(shown), .. problems.Take(shown), .. problems.Count > shown ? [$"I jeszcze {ResourceText.Count(problems.Count - shown, "problem", "problemy", "problemów")}."] : (string[])[],
        ];
        (Result, HasFailed) = (string.Join('\n', lines), added.Count + known.Count == 0);
        Refresh();
        return [.. added, .. known];
    }

    /// <summary>Zastępuje plik elementu nowszą wersją, na przykład poprawioną w Blenderze. Etykiety zostają.</summary>
    public async void Replace(LibraryItem item, string path)
    {
        if (_isAdding)
            return;
        (_isAdding, Result, HasFailed) = (true, $"Kopiuję plik „{Path.GetFileName(path)}”.", false);
        Refresh();
        try
        {
            // Zepsuty plik nie może zastąpić dobrego.
            var isNew = await Task.Run(() =>
            {
                _ = _session.ModelDesigner?.ReadAsset(path);
                return _session.PartLibrary.Replace(item, path);
            });
            Result = isNew ? $"Element „{item.Name}” ma nową wersję. Zestawy, które z niego korzystają, zaproponują aktualizację po otwarciu." : "To ten sam plik, więc nic się nie zmieniło.";
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            (Result, HasFailed) = ($"Nie podmieniono pliku. {e.Message}", true);
        }
        _isAdding = false;
        Refresh();
    }

    private static IEnumerable<(string Path, string? Tag)> FindFiles(string path) => !Directory.Exists(path) ? [(path, null)]
        : new[] { "*.glb", "*" + PartLibrary.PackExtension }.SelectMany(pattern => Directory.EnumerateFiles(path, pattern, SearchOption.AllDirectories)).Order(StringComparer.CurrentCultureIgnoreCase).Select(file => (file, Path.GetFileName(Path.GetDirectoryName(file))));

    /// <summary>Zapisuje elementy w jednym pliku, razem z etykietami i kompletami, które w całości się w nim mieszczą.</summary>
    public async void WritePack(string path, IReadOnlyList<string> ids)
    {
        LibraryItem[] items = [.. ids.Select(Find).OfType<LibraryTile>().Select(tile => tile.Item)];
        if (_isAdding || items.Length == 0)
            return;
        (_isAdding, Result, HasFailed) = (true, $"Zapisuję paczkę „{Path.GetFileName(path)}”.", false);
        Refresh();
        try
        {
            var sets = await Task.Run(() => _session.PartLibrary.WritePack(path, items));
            Result = $"Paczka „{Path.GetFileName(path)}” jest gotowa. Ma w sobie {ResourceText.Count(items.Length, "element", "elementy", "elementów")}{(sets > 0 ? $" i {ResourceText.Count(sets, "komplet", "komplety", "kompletów")}" : "")}. Wczytasz ją przyciskiem „Dodaj pliki…”.";
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            (Result, HasFailed) = ($"Nie zapisano paczki. {e.Message}", true);
        }
        _isAdding = false;
        Refresh();
    }

    // Komplety

    /// <returns>Zapisany komplet albo null, gdy się nie udało.</returns>
    public LibrarySet? SaveSet(string name, IReadOnlyList<LibrarySetItem> items)
    {
        LibrarySet? saved = null;
        ChangeSets(library => saved = library.SaveSet(name, items), $"Komplet „{name.Trim()}” ma teraz {ResourceText.Count(items.Count, "element", "elementy", "elementów")}.");
        return saved;
    }

    public void RenameSet(LibrarySet set, string name) => ChangeSets(library => library.RenameSet(set.Id, name), $"Komplet „{set.Name}” nazywa się teraz „{name.Trim()}”.");

    public void RemoveSet(LibrarySet set) => ChangeSets(library => library.RemoveSet(set.Id), $"Komplet „{set.Name}” usunięty. Jego elementy zostały w bibliotece.");

    private void ChangeSets(Action<PartLibrary> change, string result)
    {
        try
        {
            change(_session.PartLibrary);
            (Result, HasFailed) = (result, false);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            (Result, HasFailed) = ($"Nie zapisano kompletów. {e.Message}", true);
        }
        Refresh();
    }

    /// <summary>Zmienia etykiety elementów.</summary>
    public void Change(IEnumerable<string> ids, Func<LibraryItem, LibraryItem> change)
    {
        try
        {
            foreach (var tile in ids.ToArray().Select(Find).OfType<LibraryTile>())
                if (change(tile.Item) is var changed && !ReferenceEquals(changed, tile.Item))
                    _session.PartLibrary.Save(changed);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie zapisano etykiet. {e.Message}");
        }
    }

    /// <summary>Szuka jednostek od nowa, na przykład gdy ktoś źle ustawił etykietę.</summary>
    public void FindUnits(IReadOnlyList<string> ids)
    {
        _compared.ExceptWith(ids);
        Change(ids, item => item with { Units = null });
        Work();
    }

    public void Remove(IEnumerable<string> ids)
    {
        try
        {
            foreach (var tile in ids.ToArray().Select(Find).OfType<LibraryTile>())
                _session.PartLibrary.Remove(tile.Item);
            (Result, HasFailed) = ("", false);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie usunięto elementu z biblioteki. {e.Message}");
        }
        Refresh();
    }

    /// <summary>Czyta cały model do dużego podglądu.</summary>
    /// <exception cref="InvalidDataException">Pliku nie da się przeczytać.</exception>
    public async Task<LibraryAsset?> Read(LibraryItem item)
    {
        var path = _session.PartLibrary.GetPath(item);
        if (_last is { } last && last.Id == item.Id && last.Stamp == PartLibrary.FindStamp(path))
            return last.Asset;
        if (_session.ModelDesigner is not { } designer)
            return null;
        var (stamp, asset) = await Task.Run(() => (PartLibrary.FindStamp(path), designer.ReadAsset(path)));
        _last = (item.Id, stamp, asset);
        return asset;
    }

    private void ShowItems()
    {
        var items = _session.PartLibrary.Items;
        foreach (var item in items)
            if (_tiles.TryGetValue(item.Id, out var tile))
            {
                if (item.Facts is null && tile.ImageStamp.Length > 0 && tile.ImageStamp != PartLibrary.FindStamp(_session.PartLibrary.GetPath(item)))
                    tile.Show(null, "", ""); // Plik zmienił się poza programem.
                tile.Set(item);
            }
            else
                _tiles.Add(item.Id, new(item));
        var ids = items.Select(item => item.Id).ToHashSet();
        foreach (var id in _tiles.Keys.Where(id => !ids.Contains(id)).ToArray())
            _tiles.Remove(id);
        Tiles = [.. items.Select(item => _tiles[item.Id]).OrderBy(tile => tile.Name, StringComparer.CurrentCultureIgnoreCase)];
        Refresh();
        Work();
    }

    /// <summary>Robi po kolei to, czego elementom brakuje: odczyt, miniaturę i porównanie z jednostkami. Najpierw to, co szybkie.</summary>
    private async void Work()
    {
        if (_isWorking)
            return;
        _isWorking = true;
        try
        {
            while (true)
            {
                if (_library != _session.Library)
                    (_library, _) = (_session.Library, _compared.RemoveWhere(_ => true));
                if (FindUnread() is { } tile)
                    await ReadTile(tile);
                else if (_library is { HasLinks: true } library && _session.ModelDesigner is { } designer && Tiles.FirstOrDefault(tile => tile.Item is { Units: null, Facts: not null } && !_compared.Contains(tile.Id)) is { } waiting)
                {
                    _compared.Add(waiting.Id);
                    Tell("Szukam jednostek, do których pasują nowe elementy.");
                    var found = await Task.Run(() => designer.FindUnits(library, waiting.Item.Facts!.Bones));
                    Change([waiting.Id], item => item.Units is null ? item.With(found) : item);
                }
                else
                    break;
            }
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail(e.Message);
        }
        finally
        {
            _isWorking = false;
            Tell("");
        }
    }

    private LibraryTile? FindUnread() => Tiles.FirstOrDefault(tile => tile.ImageStamp.Length == 0 && HasPicture(tile.Item)) ?? Tiles.FirstOrDefault(tile => tile.ImageStamp.Length == 0);

    private bool HasPicture(LibraryItem item) => item.Facts is not null && File.Exists(_session.PartLibrary.GetPicture(item.Id, item.Stamp));

    private async Task ReadTile(LibraryTile tile)
    {
        var (shelf, item, designer, renderer, background) = (_session.PartLibrary, tile.Item, _session.ModelDesigner, _session.Renderer, Background);
        var path = shelf.GetPath(item);
        if (!HasPicture(item))
            Tell($"Czytam pliki i rysuję miniatury. Zostało: {Tiles.Count(other => other.ImageStamp.Length == 0)}. Teraz „{item.Name}”.");
        var (image, stamp, asset, problem) = await Task.Run<(BitmapSource?, string, LibraryAsset?, string)>(() =>
        {
            var stamp = "";
            LibraryAsset? asset = null;
            try
            {
                stamp = PartLibrary.FindStamp(path);
                if (item.Facts is not null && item.Stamp == stamp && File.Exists(shelf.GetPicture(item.Id, stamp)))
                    return (ReadPicture(shelf.GetPicture(item.Id, stamp)), stamp, null, "");
                if (designer is null)
                    return (null, stamp, null, "");
                asset = designer.ReadAsset(path);
                var picture = renderer is null ? null : Crop(PartPictures.Draw(renderer, asset.Model, SceneLight.Plain, background, 2 * PictureSize));
                if (picture is not null)
                {
                    var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
                    using var file = new MemoryStream();
                    encoder.Save(file);
                    shelf.WritePicture(item.Id, stamp, file.ToArray());
                }
                return (picture, stamp, asset, asset.Problem);
            }
            catch (Exception e) when (IsDiskProblem(e) || e is RenderException or ObjectDisposedException)
            {
                return (null, stamp, asset, e.Message);
            }
        });
        if (Find(tile.Id) != tile)
            return;
        tile.Show(image, stamp.Length > 0 ? stamp : "?", problem);
        if (asset is null)
            return;
        _last = (item.Id, stamp, asset);
        shelf.SetFacts(item.Id, asset.Facts, stamp);
    }

    /// <summary>Wycina kwadrat z samym modelem, bo długa włócznia albo wyciągnięte ręce oddalają kamerę i reszta byłaby drobna.</summary>
    private static CroppedBitmap Crop(BitmapSource picture)
    {
        var (width, height) = (picture.PixelWidth, picture.PixelHeight);
        var pixels = new int[width * height];
        picture.CopyPixels(pixels, width * 4, 0);
        var (left, top, right, bottom) = (width, height, -1, -1);
        for (var i = 0; i < pixels.Length; i++)
            if ((pixels[i] & 0xFFFFFF) != (pixels[0] & 0xFFFFFF)) // W rogu zawsze jest tło.
                (left, top, right, bottom) = (Math.Min(left, i % width), Math.Min(top, i / width), Math.Max(right, i % width), Math.Max(bottom, i / width));
        const int margin = 8;
        var side = right < 0 ? width : Math.Min(width, Math.Max(right - left, bottom - top) + 1 + 2 * margin);
        var cropped = new CroppedBitmap(picture, right < 0 ? new(0, 0, width, height) : new(Math.Clamp((left + right - side) / 2, 0, width - side), Math.Clamp((top + bottom - side) / 2, 0, height - side), side, side));
        cropped.Freeze();
        return cropped;
    }

    private static BitmapImage ReadPicture(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        // Plik może zaraz zniknąć razem z elementem, więc nie może zostać otwarty.
        (image.CacheOption, image.StreamSource) = (BitmapCacheOption.OnLoad, new MemoryStream(File.ReadAllBytes(path)));
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void Tell(string text)
    {
        if (WorkText == text)
            return;
        WorkText = text;
        PropertyChanged?.Invoke(this, new(nameof(WorkText)));
    }

    private void Fail(string text)
    {
        (Result, HasFailed) = (text, true);
        Refresh();
    }

    public static bool IsDiskProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;

    private void Refresh() => PropertyChanged?.Invoke(this, new(null));
}
