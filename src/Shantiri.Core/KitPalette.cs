namespace Shantiri.Core;

/// <summary>Gotowy kolor do części.</summary>
public sealed record KitColor(string Name, string Color);

/// <summary>
/// Kolory, które pasują do jednej frakcji. Wartości pochodzą z pomiaru materiałów na teksturach jednostek z gry, zwykle to ich środkowe odcienie,
/// a światła i ogień są przyciemnione. Gra rozjaśnia tekstury światłem, więc jaśniejsze kolory wyglądałyby w niej jak plastik.
/// </summary>
/// <param name="Folders">Foldery w ścieżkach modeli z gry, po których widać frakcję.</param>
public sealed record KitPalette(string Name, IReadOnlyList<string> Folders, IReadOnlyList<KitColor> Colors)
{
    /// <summary>Kolory dla modeli spoza frakcji.</summary>
    public static KitPalette Common { get; } = new("Ogólne", [],
    [
        new("Niebieski", "#1c5674"), new("Granatowy", "#1b2c52"), new("Błękitny", "#3b86a8"), new("Turkusowy", "#1b6a6c"),
        new("Zielony", "#33502a"), new("Oliwkowy", "#55551f"), new("Złoty", "#7a5418"), new("Pomarańczowy", "#8a4312"),
        new("Rudy", "#6a2c12"), new("Brązowy", "#4a3020"), new("Beżowy", "#84694a"), new("Czerwony", "#701f1a"),
        new("Bordowy", "#4a1522"), new("Różowy", "#7d3f58"), new("Fioletowy", "#452a5c"), new("Szarobiały", "#7c7a76"),
        new("Stalowy", "#474a50"), new("Czarny", "#1f1d1d"),
    ]);

    public static IReadOnlyList<KitPalette> All { get; } =
    [
        new("Przystań", ["Haven"],
        [
            new("Niebieska tkanina", "#08597e"), new("Niebieski Chłopa", "#10556d"), new("Niebieski jeźdźca", "#215e91"), new("Błękit anioła", "#2f7f96"),
            new("Biała tkanina", "#787676"), new("Czerwień Mściciela", "#6b0c08"), new("Złoto", "#633a00"), new("Stare złoto", "#4a3510"),
            new("Brąz ze złotem", "#7b594a"), new("Skórzany rzemień", "#6b4731"), new("Stal", "#4a4b4a"), new("Ciemna stal", "#312d29"),
        ]),
        new("Inferno", ["Inferno"],
        [
            new("Czerwona skóra", "#541820"), new("Jasna czerwona skóra", "#944542"), new("Brunatna skóra", "#4f2210"), new("Popielna skóra", "#423637"),
            new("Żar", "#a32a18"), new("Płomień", "#a8661c"), new("Zaschnięta krew", "#471210"), new("Kość", "#684636"),
            new("Jasna kość", "#8c7560"), new("Stal", "#392d2f"), new("Osmalona stal", "#1f181a"), new("Fioletowy cień", "#2b1428"),
        ]),
        new("Nekropolis", ["Necropolis"],
        [
            new("Stara kość", "#8c633a"), new("Ciemna kość", "#39271e"), new("Zielona skóra", "#425742"), new("Ciemna zieleń", "#232a21"),
            new("Blada skóra", "#474952"), new("Czarna szata", "#292829"), new("Biała szata", "#7f7d7a"), new("Purpura", "#4a1830"),
            new("Zgaszona czerwień", "#803734"), new("Fiolet Lisza", "#3d2a4e"), new("Stal", "#545157"), new("Brąz", "#422d1b"),
        ]),
        new("Sylwan", ["Preserve", "Sylvan", "Rampart"],
        [
            new("Zielona tkanina", "#2b2d10"), new("Jasna zieleń", "#5a5e19"), new("Leśna zieleń", "#2e4216"), new("Szmaragd", "#0b6a5e"),
            new("Złoty brąz", "#5e4016"), new("Jesienne złoto", "#895d21"), new("Rdza", "#523100"), new("Czerwień dachówki", "#6d342c"),
            new("Niebieski", "#1d5061"), new("Morski", "#003c43"), new("Kora", "#543718"), new("Zimowa kora", "#45412f"),
        ]),
        new("Loch", ["Dungeon"],
        [
            new("Karmazyn", "#4a1c19"), new("Jasny karmazyn", "#81423a"), new("Fiolet", "#422b31"), new("Jasny fiolet", "#8c4663"),
            new("Magenta", "#7b3b58"), new("Morski", "#335450"), new("Ciemna zieleń", "#212b21"), new("Oliwkowa łuska", "#343a16"),
            new("Łuska smoka", "#474d52"), new("Szarobrązowy płaszcz", "#473d34"), new("Czarna skóra", "#21201e"), new("Stal", "#44494f"),
        ]),
        new("Akademia", ["Academy"],
        [
            new("Czerwony płaszcz", "#4a0000"), new("Morelowa szata", "#a55231"), new("Granatowy płaszcz", "#19202b"), new("Błękit rakszasy", "#233689"),
            new("Liliowy", "#5c5488"), new("Nefryt", "#52866b"), new("Złoto", "#684600"), new("Miedź", "#a76a42"),
            new("Śniedź", "#2e4952"), new("Brązowy kaftan", "#65462e"), new("Żelazo", "#4d433a"), new("Obsydian", "#262326"),
        ]),
        new("Forteca", ["Dwarves", "Dwarf", "Fortress"],
        [
            new("Zielony tartan", "#102d21"), new("Jasna zieleń tartanu", "#3a4f29"), new("Czerwony tartan", "#5a0805"), new("Niebieski tartan", "#416189"),
            new("Turkusowy tartan", "#256f8a"), new("Ruda broda", "#762800"), new("Skóra", "#7b3d19"), new("Mosiądz", "#704921"),
            new("Miedź", "#541600"), new("Złoto", "#8a6326"), new("Jasna stal", "#7b8175"), new("Fioletowy bazalt", "#3a3150"),
        ]),
        new("Twierdza", ["Orcs", "Orc", "Stronghold"],
        [
            new("Skóra goblina", "#5a3a26"), new("Śniada skóra", "#864d29"), new("Czerwona skóra", "#622410"), new("Pomarańczowa skóra", "#843900"),
            new("Szkarłat", "#9f3d39"), new("Róg", "#6b2710"), new("Ciemny kubrak", "#2b1d21"), new("Niedźwiedzie futro", "#342416"),
            new("Płowe futro", "#4c3a19"), new("Bandaże", "#63695a"), new("Kość", "#836652"), new("Czarne żelazo", "#292629"),
        ]),
        Common,
    ];

    /// <summary>Paleta frakcji, w której folderze leży model.</summary>
    public static KitPalette Find(string model)
    {
        var folders = model.Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1).ToArray();
        return All.FirstOrDefault(palette => palette.Folders.Any(name => folders.Contains(name, StringComparer.OrdinalIgnoreCase))) ?? Common;
    }

    public override string ToString() => Name;
}
