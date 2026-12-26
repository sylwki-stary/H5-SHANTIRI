namespace Shantiri.Core;

/// <summary>Nazwa ruchu, który gra sama odtwarza, gdy jednostka go ma.</summary>
/// <param name="When">Kiedy to robi.</param>
public sealed record MoveName(string Name, string When);

/// <summary>Ruch, którego jednostka nie ma w grze. Jego przepis leży między zmienionymi ruchami, pod kluczem zrobionym z nazwy.</summary>
public static class NewMove
{
    private const char Mark = '+'; // Klucz ruchu z gry zaczyna się od ścieżki.

    /// <summary>Przepis, od którego zaczyna nowy ruch: nieruchoma postawa.</summary>
    public static MoveEdit Start { get; } = new() { Mix = new() { Base = MoveMix.Stance } };

    /// <summary>Nazwy, o które gra pyta w bitwie.</summary>
    // H5-Render: docs/pseudocode/combat-units-functions.md (VA 00A711F0), docs/pseudocode/combat-scene-code.md §3 (VA 00A71010, 00A72220) i §4
    public static IReadOnlyList<MoveName> Names { get; } =
    [
        new("attack00", "Atak wręcz. Gdy jednostka ma też attack01, gra losuje jeden z nich."),
        new("attack01", "Drugi atak wręcz. Gra losuje między nim a attack00."),
        new("stir00", "Ożywienie postawy, gdy jednostka czeka. Gdy jednostka ma też stir01, gra losuje jeden z nich."),
        new("stir01", "Drugie ożywienie postawy. Gra losuje między nim a stir00."),
        new("happy", "Radość, na przykład gdy ginie wróg."),
        new("victory", "Wielka radość po wygranej. Bez tego ruchu gra odtwarza happy."),
        new("sorrow", "Smutek, na przykład gdy ginie sojusznik."),
        new("defeat", "Przegrana. Jednostka zostaje w ostatniej pozie. Bez tego ruchu gra odtwarza sorrow."),
        new("buff", "Dobry czar albo zdolność na sobie i swoich. Bez tego ruchu gra odtwarza cast."),
        new("cast", "Rzucanie czaru. Gra odtworzy go tylko u jednostki, która czaruje."),
        new("specability", "Zdolność specjalna. Gra odtworzy ją tylko u jednostki, która ma taką zdolność."),
        new("rangeattack", "Strzał. Gra odtworzy go tylko u jednostki, która strzela."),
        new("hit", "Otrzymanie ciosu."),
        new("death", "Śmierć. Jednostka zostaje w ostatniej pozie."),
    ];

    public static bool IsNew(string key) => key.StartsWith(Mark);

    /// <summary>Animacja, której w grze nie ma, więc jej odwołanie donikąd nie prowadzi.</summary>
    public static ModelAnimation Create(string name) => new(name, "Nowy ruch", new("", "", []) { Link = new($"{Mark}{name}", null, null, true) });

    /// <summary>Nazwa z klucza, który ma animacja z <see cref="Create"/>.</summary>
    public static string FindName(string key) => key.TrimStart(Mark).TrimEnd('#');

    /// <summary>Gra porównuje nazwy litera po literze, a w pliku bezpieczne są tylko zwykłe litery i cyfry.</summary>
    // H5-Render: docs/engine/07b-animation-code.md, SAnimSet::Find, VA 00C84B60
    public static bool IsValidName(string name) => name.Length is > 0 and <= 40 && name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_');
}
