using System.ComponentModel;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Wybór części z modeli, których szkielet pasuje do jednostki z otwartego zestawu.</summary>
internal sealed class ModelKitBorrow(CoreSession session, PartPictures pictures) : INotifyPropertyChanged
{
    private const string PictureKey = "obca:";

    private (IResourceLibrary Library, string Model, string? Copy, RelativeRow[] Rows)? _found; // Porównanie szkieletów całej gry trwa, a wynik zależy tylko od plików.
    private CancellationTokenSource? _work;
    private IResourceLibrary? _library;
    private IModelWorkshop? _workshop;
    private ModelKit? _kit;
    private IReadOnlyList<ModelKit> _kits = [];
    private RelativeRow? _selected;
    private bool _isFilling;

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<RelativeRow> Rows { get; private set; } = [];
    public bool HasRows => Rows.Count > 0;

    /// <summary>Tekst w miejscu listy modeli, gdy jest pusta.</summary>
    public string ListText { get; private set; } = "";
    public IReadOnlyList<BorrowTile> Tiles { get; private set; } = [];

    /// <summary>Tekst nad częściami.</summary>
    public string TilesText { get; private set; } = "";
    public BorrowTile[] Chosen => [.. Tiles.Where(tile => tile.IsChosen)];
    public bool CanAdd => Tiles.Any(tile => tile.IsChosen);
    public string AddText => Chosen.Length > 1 ? $"Dodaj do zestawu ({Chosen.Length})" : "Dodaj do zestawu";

    public RelativeRow? Selected
    {
        get => _isFilling ? null : _selected;
        set
        {
            if (value is null || value == _selected)
                return;
            _selected = value;
            ShowParts(value.Relative);
        }
    }

    public async void Show(IResourceLibrary library, ModelKit kit, IModelWorkshop workshop, IReadOnlyList<ModelKit> kits, string? wanted = null)
    {
        Close();
        (_library, _kit, _workshop, _kits) = (library, kit, workshop, [.. kits]);
        if (_found is { } found && found.Library == library && (found.Model, found.Copy) == (kit.Model, kit.Copy))
        {
            Fill(found.Rows, wanted);
            return;
        }
        if (session.ModelDesigner is not { } designer || !library.HasLinks)
        {
            ListText = "Modele pojawią się, gdy skończy się odczyt powiązań między plikami.";
            Refresh();
            return;
        }
        var cancellation = StartWork();
        ListText = "Porównuję szkielety modeli z gry i z modów.";
        Refresh();
        try
        {
            RelativeRow[] rows = await Task.Run(() => designer.FindRelatives(library, kit, cancellation).Select(relative => new RelativeRow(relative)).ToArray(), cancellation);
            _found = (library, kit.Model, kit.Copy, rows);
            if (!cancellation.IsCancellationRequested)
                Fill(rows, wanted);
        }
        catch (OperationCanceledException)
        {
            // Okno zamknięto albo otwarto dla innego zestawu.
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            if (cancellation.IsCancellationRequested)
                return;
            ListText = e.Message;
            Refresh();
        }
    }

    /// <summary>Przerywa pracę w tle i zwalnia modele.</summary>
    public void Close()
    {
        _work?.Cancel();
        _work = null;
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
        (Rows, Tiles, ListText, TilesText) = ([], [], "", "");
        (_library, _workshop, _kit, _kits, _selected) = (null, null, null, [], null);
        pictures.Forget(PictureKey);
        Refresh();
        _isFilling = false;
    }

    private CancellationToken StartWork()
    {
        _work?.Cancel();
        _work = new();
        return _work.Token;
    }

    private void Fill(RelativeRow[] rows, string? wanted)
    {
        Rows = rows;
        ListText = rows.Length > 0 ? "" : "Żaden inny model nie ma pasującego szkieletu.";
        Refresh();
        if (rows.Length > 0)
            Selected = rows.FirstOrDefault(row => row.Relative.Model.Path == wanted) ?? rows[0]; // Wersja z moda jest na liście przed oryginałem.
        Refresh();
    }

    private async void ShowParts(ModelRelative relative)
    {
        if (_library is not { } library || _workshop is not { } workshop || _kit is not { } kit || session.ModelDesigner is not { } designer)
            return;
        var (model, copy) = (relative.Model.Path, relative.Copy);
        // Zestawy od wersji, której nie ma już w modzie, są przy oryginale.
        var (cancellation, kits) = (StartWork(), _kits.Where(other => other.Model == model && other.Folder != kit.Folder && other.Parts.Any(part => part.File.Length > 0)
            && (copy is null ? !Rows.Any(row => row.Relative.Model.Path == model && row.Relative.Copy is { } known && known.Name == other.Copy) : other.Copy == copy.Name)).ToArray());
        (Tiles, TilesText) = ([], "Przeliczam części na szkielet tej jednostki.");
        Refresh();
        var (tiles, problem) = (new List<BorrowTile>(), "");
        try
        {
            foreach (var other in kits)
            {
                var opened = await Task.Run(() => designer.Open(library, other, session.Kits.GetFolder(other)), cancellation);
                // Część wzięta z jeszcze innego modelu jest do wzięcia wprost z niego.
                tiles.AddRange(other.Parts.Where(part => part.File.Length > 0).Select(part => new BorrowTile($"Twoje części z zestawu „{other.Name}”", part.Name, Count(part.Triangles), part, 0,
                    pictures.Get($"{PictureKey}{other.Folder}:{part.Id}", () => opened.ShowPart(other, part.Slot, part.Id)), target => workshop.Take(target, opened, other, part.Id), Refresh)));
            }
            var found = await Task.Run(() => workshop.FindParts(kit, model, copy), cancellation);
            tiles.AddRange(found.Select(piece => new BorrowTile(copy is null ? "Części z gry" : "Części z moda", kit.Slots.FirstOrDefault(slot => slot.Id == piece.Part.Slot)?.Name ?? piece.Part.Name,
                piece.OpenPoints == 0 ? Count(piece.Part.Triangles) : $"{Count(piece.Part.Triangles)}, brzeg nie domyka się w {ResourceText.Count(piece.OpenPoints, "punkcie", "punktach", "punktach")}",
                piece.Part, piece.OpenPoints, pictures.Get($"{PictureKey}{model}|{copy?.Name}:{piece.Part.Id}", () => workshop.ShowPart(kit with { Parts = [piece.Part] }, piece.Part.Slot, piece.Part.Id)), null, Refresh) { Copy = copy }));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problem = $"Nie wszystkie części da się pokazać. {e.Message}";
        }
        if (cancellation.IsCancellationRequested)
            return;
        (Tiles, TilesText) = (tiles, problem.Length > 0 ? problem : tiles.Count == 0 ? "Ten model nie ma części, które da się przenieść." : "Kliknij części, które chcesz dodać. Możesz wybrać kilka.");
        Refresh();

        static string Count(int triangles) => ResourceText.Count(triangles, "trójkąt", "trójkąty", "trójkątów");
    }

    private static bool IsDiskProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;

    private void Refresh() => PropertyChanged?.Invoke(this, new(null));
}
