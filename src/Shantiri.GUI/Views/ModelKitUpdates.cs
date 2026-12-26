using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Nowe wersje plików z biblioteki, z których są części otwartego zestawu.</summary>
internal sealed partial class ModelKitModel
{
    private IReadOnlyDictionary<string, string> _stamps = new Dictionary<string, string>(); // Obecna wersja każdego elementu, z którego korzysta zestaw.

    private KitPart[] Outdated => IsReady && IsCompose && !_isAdding ? [.. _kit!.Parts.Where(IsOutdated)] : [];

    private bool IsOutdated(KitPart part) => part.Source is { } source && _stamps.TryGetValue(source.Item, out var stamp) && stamp != source.Stamp;

    public bool HasUpdates => Outdated.Length > 0;

    public string UpdateText
    {
        get
        {
            var parts = Outdated;
            string[] names = [.. _session.PartLibrary.Items.Where(item => parts.Any(part => part.Source!.Item == item.Id)).Select(item => $"„{item.Name}”")];
            return names.Length == 0 ? "" : $"W bibliotece zmienił się plik {string.Join(", ", names)}. Korzysta z niego {ResourceText.Count(parts.Length, "część", "części", "części")} tego zestawu. "
                + "Położenie, kolory i inne zmiany przejdą na nową siatkę, o ile do niej pasują.";
        }
    }

    public string UpdateAllText => Outdated.Length > 1 ? $"Zaktualizuj wszystkie ({Outdated.Length})" : "Zaktualizuj";

    /// <summary>Można zaktualizować samą zaznaczoną część, bo są też inne.</summary>
    public bool CanUpdateShown => Outdated.Length > 1 && ShownPart is { } part && IsOutdated(part);

    private string DescribeSource(KitSource source) =>
        $"biblioteka, {(_session.PartLibrary.Items.FirstOrDefault(item => item.Id == source.Item) is { } item ? $"„{item.Name}”" : "element, którego już w niej nie ma")}{(source.Limit is { } limit ? $", do {limit:N0} trójkątów" : "")}";

    /// <summary>Sprawdza na dysku wersje plików, z których są części.</summary>
    private void FindUpdates()
    {
        string[] items = [.. _kit?.Parts.Select(part => part.Source?.Item).OfType<string>().Distinct() ?? []];
        if (items.Length > 0)
            Library.Shelf.LoadOnce();
        var stamps = _session.PartLibrary.Items.Where(item => items.Contains(item.Id)).Select(item => (item.Id, Stamp: PartLibrary.FindStamp(_session.PartLibrary.GetPath(item))))
            .Where(item => item.Stamp.Length > 0).ToDictionary(item => item.Id, item => item.Stamp);
        if (stamps.Count == _stamps.Count && stamps.All(item => _stamps.GetValueOrDefault(item.Key) == item.Value))
            return;
        _stamps = stamps;
        Refresh();
    }

    /// <summary>Robi części od nowa z obecnych plików i przenosi na nie wszystkie zmiany. Cofnięcie wraca do poprzednich wersji wszystkich naraz.</summary>
    /// <param name="onlyShown">Tylko zaznaczona część.</param>
    public async void UpdateParts(bool onlyShown)
    {
        if (!CanAddFiles || _workshop is not { } workshop)
            return;
        EndPlacing();
        var parts = Outdated.Where(part => !onlyShown || part.Id == ShownPart?.Id).ToArray();
        if (parts.Length == 0)
            return;
        var (before, updated, problems) = (KitWork.Read(_kit!), 0, new List<string>());
        (_isAdding, HasFailed) = (true, false);
        try
        {
            foreach (var group in parts.GroupBy(part => (part.Source!.Item, part.Source.Limit)))
            {
                if (_session.PartLibrary.Items.FirstOrDefault(item => item.Id == group.Key.Item) is not { } item)
                    continue;
                Result = $"Dopasowuję nową wersję „{item.Name}”.";
                Refresh();
                try
                {
                    var (kit, path) = (_kit!, _session.PartLibrary.GetPath(item));
                    var stamp = PartLibrary.FindStamp(path);
                    var pieces = await Task.Run(() => workshop.TakeFile(kit, path, item.Name, item.Kind, group.Key.Limit));
                    foreach (var part in group)
                    {
                        if (_workshop != workshop)
                            return;
                        var problem = pieces.FirstOrDefault(piece => piece.Key == part.Source!.Piece) is not { } piece ? "w nowym pliku nie ma już tej części, więc zostaje poprzednia."
                            : piece.Problem.Length > 0 ? piece.Problem
                            : part.Slot is not null && piece.Slot != part.Slot ? "nowa wersja pasuje teraz do innego miejsca, więc zostaje poprzednia. Dodaj ją z biblioteki osobno."
                            : await Update(part, piece, stamp);
                        if (problem.Length > 0)
                            problems.Add($"{part.Name}: {problem}");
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
            (_isAdding, Result) = (false, "");
            if (_workshop == workshop)
            {
                if (updated > 0)
                {
                    _looks.Add(before);
                    ForgetPlaced(before);
                }
                (Result, HasFailed) = (string.Join('\n', problems.Prepend(updated == 0 ? "Nie zaktualizowano żadnej części."
                    : $"{ResourceText.Count(updated, "część ma", "części mają", "części ma")} już nową siatkę z biblioteki. Do poprzedniej wrócisz przyciskiem „Cofnij”.")), updated == 0);
                ShowRows();
                ShowView();
            }
            FindUpdates();
            Refresh();
        }

        async Task<string> Update(KitPart part, LibraryPiece piece, string stamp)
        {
            var kit = _kit!;
            var next = kit.FindPart(part.Id)! with { File = _session.Kits.WriteVersion(kit, part.Name, piece.Content), Triangles = piece.Triangles, Source = part.Source! with { Stamp = stamp } };
            var renewal = await Task.Run(() => workshop.Renew(kit, next));
            if (_workshop != workshop)
                return "";
            Change(_kit!.WithPart(renewal.Part));
            updated++;
            return renewal.Lost.Count == 0 ? "" : $"na nową siatkę nie przeszły: {string.Join(", ", renewal.Lost)}.";
        }
    }
}
