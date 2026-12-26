using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Biblioteka otwarta z projektanta modeli, od razu zawężona do tego, co pasuje do jednostki.</summary>
internal sealed class ModelKitLibrary(LibraryShelf shelf) : LibraryRows(shelf)
{
    private readonly Dictionary<(string Id, string Stamp), bool> _fits = [];
    private IModelWorkshop? _workshop;
    private string _unit = "";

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

    public bool CanAdd => Selected.Count > 0;
    public string AddText => Selected.Count > 1 ? $"Dodaj do zestawu ({Selected.Count})" : "Dodaj do zestawu";
    protected override string NothingFound => OnlyFitting ? "Nic tu nie pasuje. Wyłącz „Tylko pasujące”, żeby zobaczyć całą bibliotekę." : base.NothingFound;

    /// <summary>Co stanie się z zaznaczonymi elementami, które do jednostki nie pasują.</summary>
    public string Warning => Selected.Count(tile => !IsFitting(tile.Item) && tile.Item.IsBody) is > 0 and var count
        ? $"{ResourceText.Count(count, "zaznaczona część ciała ma", "zaznaczone części ciała mają", "zaznaczonych części ciała ma")} inny szkielet, więc trafi do zestawu jako sztywny dodatek." : "";

    /// <param name="unit">Nazwa modelu jednostki.</param>
    public void Show(IModelWorkshop workshop, string unit)
    {
        (_workshop, _unit) = (workshop, unit);
        _fits.Clear();
        Select([]);
        Shelf.Load();
        Filter();
    }

    public void Close()
    {
        _workshop = null;
        Select([]);
    }

    protected override bool IsShown(LibraryItem item) => !OnlyFitting || item.Facts is not null && item.Suits(_unit, IsFitting(item));

    private bool IsFitting(LibraryItem item)
    {
        if (_workshop is null || item.Facts is not { Bones.Count: > 0 } facts)
            return false;
        return _fits.TryGetValue((item.Id, item.Stamp), out var known) ? known : _fits[(item.Id, item.Stamp)] = _workshop.IsFitting(facts.Bones);
    }
}

internal sealed partial class ModelKitModel
{
    public ModelKitLibrary Library { get; }

    /// <summary>Widać wybór elementów z biblioteki.</summary>
    public bool IsLibrary { get; private set; }

    public void ShowLibrary()
    {
        if (!CanAddFiles || _kit is not { } kit || _workshop is not { } workshop)
            return;
        EndPlacing();
        (IsLibrary, Result) = (true, "");
        Player.Pause();
        Library.Show(workshop, _library?.GetFile(kit.Model)?.ShortName ?? kit.Name);
        Refresh();
    }

    public void CloseLibrary()
    {
        IsLibrary = false;
        Library.Close();
        Refresh();
    }

    public void AddFromLibrary()
    {
        if (!IsLibrary || !Library.CanAdd)
            return;
        LibraryItem[] items = [.. Library.Selected.Select(tile => tile.Item)];
        CloseLibrary();
        AddItems(items);
    }

    /// <summary>Otwiera zestaw i dodaje do niego elementy wybrane w zakładce Biblioteka.</summary>
    public async void Use(string folder, IReadOnlyList<LibraryItem> items)
    {
        if (_kits.FirstOrDefault(kit => kit.Folder == folder) is not { } kit)
            return;
        Page = KitPage.Compose;
        if (_kit?.Folder != kit.Folder || _workshop is null)
            await Open(kit);
        else
            (IsStart, IsBorrow, IsLibrary) = (false, false, false);
        Refresh();
        if (_kit?.Folder == kit.Folder)
            AddItems(items);
    }

    /// <summary>Dopasowuje elementy do jednostki, zapisuje ich kopie w zestawie i od razu je zakłada. Cofnięcie zdejmuje wszystkie naraz.</summary>
    private async void AddItems(IReadOnlyList<LibraryItem> items)
    {
        if (!CanAddFiles || _workshop is not { } workshop || _kit is not { } start)
            return;
        var (added, problems) = (new List<KitPart>(), new List<string>());
        (_isAdding, HasFailed) = (true, false);
        try
        {
            foreach (var (number, item) in items.Index())
            {
                Result = $"Dopasowuję do jednostki „{item.Name}”{(items.Count > 1 ? $", {number + 1} z {items.Count}" : "")}.";
                Refresh();
                try
                {
                    var path = _session.PartLibrary.GetPath(item);
                    var pieces = await Task.Run(() => workshop.TakeFile(start, path, item.Name, item.Kind));
                    foreach (var piece in pieces)
                    {
                        if (_workshop != workshop || _kit is not { } kit)
                            return; // W tym czasie otwarto inny zestaw. Dodane części są już zapisane.
                        if (piece.Notes.Any(note => note.IsProblem))
                        {
                            problems.Add($"{piece.Name}: {string.Join(' ', piece.Notes.Where(note => note.IsProblem).Select(note => note.Text))}");
                            continue;
                        }
                        if (_session.Kits.FindSame(kit, piece.Slot, piece.Content) is { } same)
                        {
                            problems.Add($"{piece.Name}: ta część już jest w zestawie jako „{same.Name}”.");
                            continue;
                        }
                        kit = _session.Kits.AddPart(kit, piece.Name, piece.Slot, piece.Triangles, piece.Content, out var part, piece.Group);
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
            EndAdding(workshop, added, problems);
        }
    }
}
