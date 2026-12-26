namespace Shantiri.Core;

/// <summary>Polskie nazwy kości. Szkielety z gry mają angielskie i skrócone, na przykład L_Thig.</summary>
public static class BoneNames
{
    private enum Form
    {
        Masculine,
        Feminine,
        Neuter,
        Plural,
    }

    /// <summary>Słowa, po których widać, że kość albo siatka to broń.</summary>
    public static IReadOnlyList<string> WeaponWords { get; } =
        ["fork", "sword", "axe", "bow", "spear", "staff", "mace", "hammer", "knife", "dagger", "blade", "weapon", "lance", "pike", "halberd", "scythe", "whip", "club"];

    // Dłuższe i dokładniejsze słowa są wcześniej, bo „forearm” zawiera „arm”, „elbow” zawiera „bow”, a „spike” zawiera „pike”.
    private static readonly (string Word, string Name, Form Form)[] Words =
    [
        ("armor", "pancerz", Form.Masculine), ("armour", "pancerz", Form.Masculine), ("forearm", "przedramię", Form.Neuter), ("clavic", "obojczyk", Form.Masculine), ("shoulder", "ramię", Form.Neuter),
        ("elbow", "łokieć", Form.Masculine), ("wrist", "nadgarstek", Form.Masculine), ("thumb", "kciuk", Form.Masculine), ("finger", "palec", Form.Masculine), ("palm", "śródręcze", Form.Neuter),
        ("hand", "dłoń", Form.Feminine), ("shield", "tarcza", Form.Feminine), ("spike", "kolec", Form.Masculine), ("arrow", "strzała", Form.Feminine), .. WeaponWords.Select(word => (word, "broń", Form.Feminine)), ("arm", "ramię", Form.Neuter),
        ("thig", "udo", Form.Neuter), ("knee", "kolano", Form.Neuter), ("calf", "łydka", Form.Feminine), ("shin", "goleń", Form.Feminine), ("ankle", "kostka", Form.Feminine), ("foot", "stopa", Form.Feminine),
        ("toe", "palce stopy", Form.Plural), ("leg", "noga", Form.Feminine), ("spine", "kręgosłup", Form.Masculine), ("chest", "klatka piersiowa", Form.Feminine), ("pelvis", "biodra", Form.Plural), ("hip", "biodra", Form.Plural),
        ("neck", "szyja", Form.Feminine), ("jaw", "szczęka", Form.Feminine), ("beard", "broda", Form.Feminine), ("hair", "włosy", Form.Plural), ("head", "głowa", Form.Feminine), ("skull", "czaszka", Form.Feminine),
        ("wing", "skrzydło", Form.Neuter), ("tail", "ogon", Form.Masculine), ("horn", "róg", Form.Masculine), ("belt", "pas", Form.Masculine), ("bag", "sakiewka", Form.Feminine), ("cloak", "peleryna", Form.Feminine),
        ("cape", "peleryna", Form.Feminine), ("global", "cały model", Form.Masculine), ("root", "cały model", Form.Masculine),
    ];

    /// <summary>Czy po nazwie widać, że kość trzyma broń, strzałę albo tarczę, a nie część ciała.</summary>
    public static bool IsWeapon(string bone) => Words.FirstOrDefault(known => bone.Contains(known.Word, StringComparison.OrdinalIgnoreCase)).Name is "broń" or "strzała" or "tarcza";

    /// <summary>Ta sama część ciała w różnych szkieletach, na przykład L_Clavicle i L_Clavice. Null, gdy nazwa nic nie mówi.</summary>
    /// <param name="all">Nazwy wszystkich kości szkieletu.</param>
    public static string? FindRole(string bone, IReadOnlyCollection<string> all) => Words.FirstOrDefault(known => bone.Contains(known.Word, StringComparison.OrdinalIgnoreCase)) is not { Word: not null } found ? null
        : $"{found.Name}|{BoneSides.IsLeft(bone, all)}|{new string([.. bone.Where(char.IsAsciiDigit)]).TrimStart('0')}|{bone.Contains("twist", StringComparison.OrdinalIgnoreCase)}";

    /// <summary>Polska nazwa razem z nazwą z gry, na przykład „Lewe przedramię (L_ForeArm)”. Nieznana kość ma tylko nazwę z gry.</summary>
    /// <param name="all">Nazwy wszystkich kości szkieletu.</param>
    public static string Describe(string bone, IReadOnlyCollection<string> all)
    {
        if (Words.FirstOrDefault(known => bone.Contains(known.Word, StringComparison.OrdinalIgnoreCase)) is not { Word: not null } found)
            return bone;
        // Gdy szkielet ma osobne udo, kość „leg” jest pod kolanem.
        var name = found.Word == "leg" && all.Any(other => other.Contains("thig", StringComparison.OrdinalIgnoreCase)) ? "goleń" : found.Name;
        if (BoneSides.IsLeft(bone, all) is { } isLeft)
            name = $"{(isLeft ? "lew" : "praw")}{(found.Form switch { Form.Masculine => "y", Form.Feminine => "a", _ => "e" })} {name}";
        var number = new string([.. bone.Reverse().TakeWhile(char.IsAsciiDigit).Reverse()]);
        if (number.Length > 0)
            name += $" {number}";
        if (bone.Contains("twist", StringComparison.OrdinalIgnoreCase))
            name += ", skręt";
        return $"{char.ToUpper(name[0], System.Globalization.CultureInfo.InvariantCulture)}{name[1..]} ({bone})";
    }
}
