namespace Shantiri.Core;

/// <summary>Komplet: elementy biblioteki, które wybiera się razem, na przykład hełm, tarcza i miecz jednej formacji.</summary>
/// <param name="Id">Stały znacznik. Nazwę można zmienić.</param>
public sealed record LibrarySet(string Id, string Name, IReadOnlyList<LibrarySetItem> Items)
{
    /// <summary>Czy w kompletach jest to samo. Nazwa się nie liczy.</summary>
    public bool HasSame(IReadOnlyList<LibrarySetItem> items) => Items.Count == items.Count && Items.All(item => items.Any(item.IsSame));

    /// <summary>Komplet bez elementów, których już nie ma, albo null, gdy nic by w nim nie zostało.</summary>
    public LibrarySet? Keep(Func<string, bool> isKept) => Items.All(item => isKept(item.Item)) ? this
        : Items.Where(item => isKept(item.Item)).ToArray() is { Length: > 0 } left ? this with { Items = left } : null;

    public override string ToString() => Name;
}

/// <param name="Item">Znacznik elementu biblioteki.</param>
/// <param name="Pieces">Wybrane części pliku według <see cref="LibraryPiece.Key"/> albo null, gdy cały.</param>
public sealed record LibrarySetItem(string Item, IReadOnlyList<string>? Pieces = null)
{
    public bool IsSame(LibrarySetItem other) => Item == other.Item && (Pieces is null ? other.Pieces is null : other.Pieces is not null && Pieces.ToHashSet().SetEquals(other.Pieces));
}

/// <summary>Co wyszło z wczytania paczki.</summary>
/// <param name="Added">Znaczniki nowych elementów.</param>
/// <param name="Known">Znaczniki elementów, które już w bibliotece były.</param>
/// <param name="Changed">Ile z nowych ma w bibliotece inną wersję. Stoją obok siebie, bo program żadnej nie zastępuje.</param>
/// <param name="Sets">Nazwy nowych kompletów.</param>
/// <param name="Problems">Czego nie dało się wczytać.</param>
public sealed record LibraryPackResult(IReadOnlyList<string> Added, IReadOnlyList<string> Known, int Changed, IReadOnlyList<string> Sets, IReadOnlyList<string> Problems);
