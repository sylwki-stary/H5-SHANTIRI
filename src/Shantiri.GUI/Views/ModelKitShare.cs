using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Z zestawu do biblioteki: pojedyncza część albo wszystkie założone jako komplet.</summary>
internal sealed partial class ModelKitModel
{
    public bool CanShare => CanAddFiles && (ShownPart is not null || IsOriginalShown);
    public bool CanShareLook => CanAddFiles && _kit is { } kit && FindWorn(kit).Length > 0;
    public string ShareHint => ShownPart is { Effects.Count: > 0 } ? "Efekty przypięte do części do niej nie trafią." : "";

    /// <summary>Co wyszło z odłożenia. Tekst części widać pod jej przyciskiem, dopóki ta część jest wybrana.</summary>
    public string PartShareText => _shared.Place == SharePlace ? _shared.Text : "";
    public string LookShareText => _shared.Place == "" ? _shared.Text : "";

    private string? SharePlace => ShownPart?.Id ?? (IsOriginalShown ? _slot : null);

    private (string? Place, string Text) _shared;

    /// <summary>Nazwa kompletu z tego, co jednostka ma na sobie.</summary>
    public string SetName { get; set; } = "";

    /// <summary>Odkłada do biblioteki wskazaną część razem ze wszystkimi zmianami.</summary>
    public void SharePart()
    {
        if (!CanShare || _kit is not { } kit)
            return;
        if (ShownPart is { } part)
            Share(kit, [part], null);
        else if (_slot is { } slot)
            Share(kit.WithPainted(slot, out var original), [original], null);
    }

    /// <summary>Odkłada wszystkie założone części i zapisuje z nich komplet.</summary>
    public void ShareLook()
    {
        if (CanShareLook && _kit is { } kit)
            Share(kit, FindWorn(kit), SetName.Trim() is { Length: > 0 } name ? name : _session.PartLibrary.Sets.All(set => set.Name != kit.Name) ? kit.Name : $"{kit.Name}, {DateTime.Now:g}");
    }

    private static KitPart[] FindWorn(ModelKit kit) => [.. kit.Parts.Where(part => part.IsAddition ? kit.Look.Additions.Contains(part.Id) : kit.Look.Choices.GetValueOrDefault(part.Slot!) == part.Id)];

    private async void Share(ModelKit kit, KitPart[] parts, string? set)
    {
        if (_workshop is not { } workshop)
            return;
        var place = set is null ? SharePlace : "";
        LibraryShelf.For(_session).LoadOnce();
        var library = _session.PartLibrary;
        var unit = _library?.GetFile(kit.Model)?.ShortName ?? kit.Name;
        var faction = KitPalette.Find(kit.Model) is var palette && palette != KitPalette.Common ? palette.Name : "";
        var (items, known, problems) = (new List<LibraryItem>(), 0, new List<string>());
        (_isAdding, HasFailed, Result) = (true, false, "");
        try
        {
            foreach (var (number, part) in parts.Index())
            {
                var name = part.IsPainted ? $"{kit.Slots.First(slot => slot.Id == part.Slot).Name}, {unit}" : part.Name;
                _shared = (place, $"Przygotowuję dla biblioteki „{name}”{(parts.Length > 1 ? $", {number + 1} z {parts.Length}" : "")}.");
                Refresh();
                try
                {
                    var (item, isNew) = await Task.Run(() =>
                    {
                        var copy = workshop.Save(kit, part.Id);
                        // Część ciała zgina się tylko z podobnym szkieletem i takie jednostki program znajdzie sam. Resztę da się założyć każdej.
                        return (library.Add(name, copy.Content, item => item with { Name = name, Kind = copy.Kind, Faction = faction, Finish = copy.Finish, Units = (item with { Kind = copy.Kind }).IsBody ? null : [] }, out var isNew), isNew);
                    });
                    items.Add(item);
                    known += isNew ? 0 : 1;
                }
                catch (Exception e) when (IsDiskProblem(e))
                {
                    problems.Add($"{name}: {e.Message}");
                }
            }
            if (set is not null && items.Count > 0)
                library.SaveSet(set, [.. items.DistinctBy(item => item.Id).Select(item => new LibrarySetItem(item.Id))]);
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            problems.Add($"Nie zapisano kompletu. {e.Message}");
        }
        string[] lines =
        [
            .. items.Count == 0 ? ["Nic nie trafiło do biblioteki."]
                : set is not null ? [$"W bibliotece jest komplet „{set}”: {string.Join(", ", items.Select(item => item.Name))}."]
                : (string[])[known > 0 ? $"Taka część już jest w bibliotece jako „{items[0].Name}”." : $"W bibliotece jest teraz „{items[0].Name}”. Znajdziesz ją przy innej jednostce pod przyciskiem „Z biblioteki…”."],
            .. parts.Any(part => part.Effects.Count > 0) ? (string[])["Efekty przypięte do części zostały tylko w tym zestawie."] : [], .. problems,
        ];
        SetName = "";
        (_isAdding, _shared, HasFailed) = (false, (place, string.Join('\n', lines)), items.Count == 0 || problems.Count > 0);
        Refresh();
    }
}
