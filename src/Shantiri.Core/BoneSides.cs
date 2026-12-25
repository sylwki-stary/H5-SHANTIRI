namespace Shantiri.Core;

/// <summary>Szuka kości po drugiej stronie ciała. Gra nie łączy ich w pary, więc zostają nazwy, które dali im graficy.</summary>
public static class BoneSides
{
    /// <summary>Nazwa tej samej kości po drugiej stronie albo ta sama nazwa, gdy szkielet takiej pary nie ma.</summary>
    /// <param name="all">Nazwy wszystkich kości szkieletu.</param>
    public static string FindPair(string bone, IReadOnlyCollection<string> all) =>
        CreateNames(bone).FirstOrDefault(name => name != bone && all.Contains(name)) ?? bone;

    /// <summary>Czy to lewa, czy prawa strona. Null, gdy nazwa o tym nie mówi.</summary>
    public static bool? IsLeft(string bone, IReadOnlyCollection<string> all)
    {
        var pair = FindPair(bone, all);
        if (pair == bone)
            return null;
        var first = bone.Zip(pair).TakeWhile(letters => letters.First == letters.Second).Count();
        return bone[first] is 'L' or 'l';
    }

    private static IEnumerable<string> CreateNames(string bone)
    {
        foreach (var (from, to) in new[] { ("Left", "Right"), ("left", "right"), ("LEFT", "RIGHT"), ("Right", "Left"), ("right", "left"), ("RIGHT", "LEFT") })
            if (bone.Contains(from, StringComparison.Ordinal))
                yield return bone.Replace(from, to, StringComparison.Ordinal);
        // Pojedyncza litera na początku, na końcu albo między podkreśleniami: L_Hand, HandR, Bip_L_Hand.
        for (var i = 0; i < bone.Length; i++)
            if (Swap(bone[i]) is { } other && (i == 0 || i == bone.Length - 1 || bone[i - 1] is '_' or ' ' && bone[i + 1] is '_' or ' '))
                yield return $"{bone[..i]}{other}{bone[(i + 1)..]}";

        static char? Swap(char letter) => letter switch { 'L' => 'R', 'R' => 'L', 'l' => 'r', 'r' => 'l', _ => null };
    }
}
