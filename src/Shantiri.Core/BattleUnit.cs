namespace Shantiri.Core;

/// <summary>Jednostka na makiecie pola bitwy.</summary>
/// <param name="Moves">Ruchy według nazwy, pod którą zna je gra.</param>
/// <param name="Size">Bok zajętego kwadratu w polach, 1 albo 2.</param>
/// <param name="Speed">Ile pól prosto przechodzi w jednej turze.</param>
/// <param name="Jumps">Zamiast iść znika i pojawia się u celu.</param>
public sealed record BattleUnit(string Name, ModelContent Model, IReadOnlyDictionary<string, AnimationContent> Moves, int Size, int Speed, bool Flies, bool Jumps = false)
{
    public AnimationContent? Find(string move) => Moves.GetValueOrDefault(move);
}

/// <summary>Nazwy ruchów, o które bitwa pyta sama.</summary>
public static class BattleMoves
{
    public const string Idle = "idle00", Move = "move", Vanish = "moveStart", Appear = "moveEnd", Hit = "hit", Death = "death";

    /// <summary>Ciosy wręcz. Gra losuje jeden z tych, które jednostka ma.</summary>
    // H5-Render: docs/pseudocode/combat-units-functions.md, VA 00A711F0
    public static IReadOnlyList<string> Attacks { get; } = ["attack00", "attack01"];

    /// <summary>Drobne ruchy w czasie czekania, także po wskazaniu jednostki myszą.</summary>
    // H5-Render: docs/pseudocode/combat-scene-code.md, VA 00A71010
    public static IReadOnlyList<string> Stirs { get; } = ["stir00", "stir01"];

    private static readonly string[] Idles = [Idle, "idle01", "idle02"];

    /// <summary>Długość ruchu w milisekundach. Gdy go nie ma, gra liczy 2 sekundy.</summary>
    // H5-Render: docs/pseudocode/combat-scene.md §4, VA 008B7F10
    // Założenie: długość i chwile trafień uwzględniają SpeedFactor klipu, tak jak przy rysowaniu (docs/pseudocode/animation.md, VA 00892370).
    public static int FindLength(AnimationContent? move) => move is null ? 2000 : (int)(move.Clip.Duration * 1000 / FindPace(move));

    /// <summary>Chwile trafień w milisekundach od początku ruchu. Bez znacznika trafienie jest w połowie.</summary>
    // H5-Render: docs/pseudocode/combat-scene-code.md §1, VA 008B8060
    public static IReadOnlyList<int> FindHits(AnimationContent? move)
    {
        if (move is null)
            return [1000];
        var pace = FindPace(move);
        int[] hits = [.. move.Clip.Markers.Where(marker => marker.Text == "action").Select(marker => (int)(marker.Time * 1000 / pace))];
        return hits.Length > 0 ? hits : [(int)(move.Clip.Duration * 500 / pace)];
    }

    /// <summary>Prędkość marszu i obrotów w jednostkach na milisekundę.</summary>
    // H5-Render: docs/pseudocode/combat-scene-code.md §1, VA 008B85E0
    public static float FindSpeed(AnimationContent? move) => move is { MovementSpeed: > 0 } ? move.MovementSpeed * move.SpeedFactor * 0.001f : 0.003f;

    /// <summary>Jak długo jeden ruch przechodzi w drugi. Zero to cięcie, na przykład przy ataku, trafieniu i śmierci.</summary>
    // H5-Render: docs/pseudocode/animation.md „Wymiana animacji na scenie”, VA 0054D700
    public static int FindBlend(string from, string to) =>
        Idles.Contains(from) ? to == Move || Stirs.Contains(to) ? 300 : 0
        : Idles.Contains(to) ? 300 : 0;

    internal static float FindPace(AnimationContent move) => move.SpeedFactor > 0 ? move.SpeedFactor : 1;
}
