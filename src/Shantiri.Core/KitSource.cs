namespace Shantiri.Core;

/// <summary>Skąd w bibliotece jest część zestawu. Dzięki temu program wie, że plik ma już nowszą wersję, i umie z niej zrobić tę samą część.</summary>
/// <param name="Item">Znacznik elementu biblioteki.</param>
/// <param name="Stamp">Wersja pliku, z której powstała część.</param>
/// <param name="Piece">Która to część pliku, tak jak w <see cref="LibraryPiece.Key"/>.</param>
/// <param name="Limit">Najwięcej trójkątów, do ilu program uprościł cały plik, albo null, gdy wziął go bez zmian.</param>
public sealed record KitSource(string Item, string Stamp, string Piece, int? Limit = null)
{
    private const string Mark = ".biblioteka-", Extension = ".glb";

    /// <summary>
    /// Nazwa pliku części w zestawie. Każda wersja ma własny, więc „Cofnij” może wrócić do poprzedniej. Nieużywane znikają przy starcie programu.
    /// </summary>
    public static string CreateName(string part, byte[] content) =>
        $"{ModelKitStore.Clean(part, "Część")}{Mark}{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))[..8].ToLowerInvariant()}{Extension}";

    /// <summary>Czy ten plik zapisał program jako część z biblioteki.</summary>
    public static bool IsNameOf(string file) => file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && file.LastIndexOf(Mark, StringComparison.Ordinal) is > 0 and var at
        && file[(at + Mark.Length)..^Extension.Length] is { Length: 8 } hash && hash.All(char.IsAsciiHexDigit);
}

/// <summary>Część po podmianie na nową wersję z biblioteki.</summary>
/// <param name="Lost">Czego nie dało się przenieść na nową siatkę, na przykład „malowanie”. Puste, gdy przeszło wszystko.</param>
public sealed record PartRenewal(KitPart Part, IReadOnlyList<string> Lost);
