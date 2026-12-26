using System.Globalization;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Biblioteka w projektancie obiektów. Zaznaczony element staje się modelem obiektu mapy.</summary>
internal sealed class MapObjectLibrary(CoreSession session) : LibraryRows(LibraryShelf.For(session))
{
    private const int LeastSize = 1, MostSize = 10_000;

    /// <summary>Wielkość względem pliku, w procentach.</summary>
    public string SizeText
    {
        get;
        set
        {
            field = value;
            Refresh();
        }
    } = "100";

    public bool IsWorking
    {
        get;
        set
        {
            field = value;
            Refresh();
        }
    }

    private float? Scale => float.TryParse(SizeText.Trim().TrimEnd('%'), CultureInfo.CurrentCulture, out var size) && size is >= LeastSize and <= MostSize ? size / 100 : null;

    public bool CanInsert => !IsWorking && Selected.Count == 1 && Scale is not null;
    public string InsertHint => IsWorking ? "Zamieniam plik z biblioteki na model gry." : Scale is null ? $"Wielkość to liczba od {LeastSize} do {MostSize} procent."
        : Selected.Count > 1 ? "Zaznacz jeden element." : "";

    /// <summary>Plik zaznaczonego elementu i jego wielkość.</summary>
    public (string Path, string Name, float Scale)? Choice => CanInsert ? (Path.Combine(Shelf.Folder, Selected[0].Item.File), Selected[0].Name, Scale!.Value) : null;
}

internal sealed partial class MapObjectModel
{
    public MapObjectLibrary Library { get; }

    /// <summary>Zaznaczone miejsce czeka na model, a taki może też przyjść z biblioteki.</summary>
    public bool PicksModel => PlaceType == "Model";

    /// <summary>Klocki na model pokazują bibliotekę zamiast plików gry.</summary>
    public bool FromLibrary
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            if (value)
                Library.Shelf.LoadOnce();
            ShowBranchState();
        }
    }

    public bool ShowsLibrary => PicksModel && FromLibrary;
    public bool ShowsGame => !ShowsLibrary;

    /// <summary>Podpina zaznaczony element biblioteki jako model. Projekt dostaje własną kopię, więc zmiana w bibliotece go nie rusza.</summary>
    public async void InsertLibrary()
    {
        if (!ShowsLibrary || Library.Choice is not { } choice)
            return;
        Library.IsWorking = true;
        try
        {
            await Import(choice.Path, choice.Scale);
        }
        finally
        {
            Library.IsWorking = false;
        }
    }
}
