using System.Numerics;

namespace Shantiri.Core;

/// <summary>Pole bitwy. Y rośnie w głąb ekranu.</summary>
public readonly record struct BattleTile(int X, int Y);

/// <summary>Zwykłe pole bitwy, czyli nie małe i nie oblężenie. Jego środek leży w punkcie 0, 0.</summary>
/// <remarks>Duża jednostka zajmuje kwadrat, a jej polem jest ten róg, który ma największe X i Y.</remarks>
// H5-Render: docs/pseudocode/combat.md §3, VA 00AF1450; docs/pseudocode/combat-core-functions.md §2, VA 00AF14E0 i 00AF15A0
public static class BattleField
{
    /// <summary>Wymiary razem z brzegiem, na którym jednostki nie stają: po dwie kolumny z boków i po jednym wierszu.</summary>
    public const int Width = 16, Height = 12;
    public const int SideMargin = 2, EndMargin = 1;
    public const float TileSide = 2;

    private const float Left = -(Width / 2 - SideMargin) * TileSide, Bottom = -Height / 2 * TileSide;

    /// <summary>Wszystkie pola, na których może stać jednostka zajmująca jedno pole.</summary>
    public static IEnumerable<BattleTile> Tiles =>
        from y in Enumerable.Range(EndMargin, Height - 2 * EndMargin)
        from x in Enumerable.Range(SideMargin, Width - 2 * SideMargin)
        select new BattleTile(x, y);

    /// <summary>Środek jednostki o boku <paramref name="size"/>, która stoi na tym polu.</summary>
    // H5-Render: docs/pseudocode/combat-unit.md, VA 00A69D80
    public static Vector2 FindCenter(BattleTile tile, int size = 1) =>
        new(Left + TileSide * (tile.X - SideMargin + 0.5f - (size - 1) / 2f), Bottom + TileSide * (tile.Y + 0.5f - (size - 1) / 2f));

    /// <summary>Pole pod punktem. Może leżeć poza polem bitwy.</summary>
    public static BattleTile FindTile(Vector2 point) => new((int)MathF.Floor((point.X - Left) / TileSide) + SideMargin, (int)MathF.Floor((point.Y - Bottom) / TileSide));

    /// <summary>Pola zajęte przez jednostkę.</summary>
    public static IEnumerable<BattleTile> GetCells(BattleTile tile, int size) =>
        from y in Enumerable.Range(0, size)
        from x in Enumerable.Range(0, size)
        select new BattleTile(tile.X - x, tile.Y - y);

    /// <summary>Jednostka mieści się tu w całości.</summary>
    // H5-Render: docs/pseudocode/combat-field.md §2, VA 00B3C9F0
    public static bool Fits(BattleTile tile, int size) =>
        tile.X - size + 1 >= SideMargin && tile.Y - size + 1 >= EndMargin && tile.X < Width - SideMargin && tile.Y < Height - EndMargin;

    /// <summary>Najbliższe miejsce, w którym jednostka się mieści.</summary>
    // H5-Render: docs/pseudocode/combat-screen-code.md, VA 00576630
    public static BattleTile Clamp(BattleTile tile, int size) =>
        new(Math.Clamp(tile.X, SideMargin + size - 1, Width - SideMargin - 1), Math.Clamp(tile.Y, EndMargin + size - 1, Height - EndMargin - 1));

    /// <summary>Jednostki zachodzą na siebie.</summary>
    // H5-Render: docs/pseudocode/combat-field.md §2, VA 00B3C980
    public static bool Overlap(BattleTile a, int sizeA, BattleTile b, int sizeB) =>
        a.X - sizeA < b.X && b.X < a.X + sizeB && a.Y - sizeA < b.Y && b.Y < a.Y + sizeB;

    /// <summary>Pola na prostej między dwoma miejscami, bez pierwszego. Ukośny krok wypada możliwie późno.</summary>
    /// <param name="size">Bok jednostki. Duża zajmuje też sąsiednie pola w stronę większych X i Y.</param>
    // H5-Render: docs/pseudocode/combat-field.md §7, VA 00B3F550, 00B406E0 i 00B3F380
    public static IReadOnlySet<BattleTile> GetLine(BattleTile from, BattleTile to, int size)
    {
        var (dx, dy) = (Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        var count = Math.Max(dx, dy) + 1;
        var (sumX, sumY, tile) = (0, 0, from);
        var line = new HashSet<BattleTile>();
        while (tile != to)
        {
            sumX += dx + 1;
            sumY += dy + 1;
            var (stepX, stepY) = (sumX >= count, sumY >= count);
            tile = new(tile.X + (stepX ? Math.Sign(to.X - from.X) : 0), tile.Y + (stepY ? Math.Sign(to.Y - from.Y) : 0));
            sumX -= stepX ? count : 0;
            sumY -= stepY ? count : 0;
            for (var i = 0; i < size; i++)
                for (var j = 0; j < size; j++)
                    line.Add(new(tile.X + i, tile.Y + j));
        }
        return line;
    }

    /// <summary>Miejsca, z których jednostka o boku <paramref name="size"/> dotyka celu, od prawej strony przeciwnie do ruchu wskazówek zegara.</summary>
    // H5-Render: docs/pseudocode/combat-field.md §2, VA 00B3D010
    public static IReadOnlyList<BattleTile> GetRing(BattleTile target, int targetSize, int size)
    {
        var ring = new List<BattleTile>();
        for (var i = 1 - targetSize; i < size; i++)
            ring.Add(new(target.X + size, target.Y + i));
        for (var i = size; i >= -targetSize; i--)
            ring.Add(new(target.X + i, target.Y + size));
        for (var i = size - 1; i > -targetSize; i--)
            ring.Add(new(target.X - targetSize, target.Y + i));
        for (var i = -targetSize; i <= size; i++)
            ring.Add(new(target.X + i, target.Y - targetSize));
        return ring;
    }

    /// <summary>Numer miejsca z <see cref="GetRing"/>, które wskazuje mysz, gdy leży nad celem.</summary>
    // H5-Render: docs/pseudocode/combat-screen-code.md, VA 0053E570
    public static int FindSector(Vector2 offset, int count)
    {
        var step = 360 / count;
        var angle = (int)(MathF.Atan2(offset.Y, offset.X) * 57.2958f) + (count % 8 == 0 ? step / 2 : 0);
        return Math.Clamp((angle % 360 + 360) % 360 / step, 0, count - 1);
    }
}

/// <summary>Pola, na które jednostka dojdzie w jednej turze, i drogi do nich.</summary>
public sealed class BattleReach
{
    // Kolejność rozstrzyga, która z równie krótkich dróg wygra. H5-Render: docs/pseudocode/combat-attack.md §1, VA 00B5F0D0
    private static readonly (int X, int Y)[] Steps = [(0, -1), (0, 1), (-1, 0), (1, 0), (1, -1), (1, 1), (-1, -1), (-1, 1)];
    private const int Straight = 2, Diagonal = 3;

    private readonly Dictionary<BattleTile, (int Cost, BattleTile From)> _found = [];
    private readonly HashSet<BattleTile> _closed = [];
    private readonly BattleTile _start;
    private readonly bool _flies;

    /// <param name="blocked">Miejsca, w których jednostka weszłaby na inną. Lecąca może nad nimi przelecieć, ale nie wyląduje.</param>
    private BattleReach(BattleTile start, int size, int speed, bool flies, Func<BattleTile, bool> blocked)
    {
        (_start, _flies) = (start, flies);
        // Koszt kroku to 2 albo 3, więc wystarczy krótka kolejka na każdy koszt.
        var queues = Enumerable.Range(0, Straight * speed + 1).Select(_ => new Queue<BattleTile>()).ToArray();
        _found.Add(start, (0, start));
        queues[0].Enqueue(start);
        for (var cost = 0; cost < queues.Length; cost++)
            while (queues[cost].TryDequeue(out var tile))
            {
                if (_found[tile].Cost != cost)
                    continue; // Zanim przyszła jego kolej, znalazła się krótsza droga.
                foreach (var (x, y) in Steps)
                {
                    var next = new BattleTile(tile.X + x, tile.Y + y);
                    var total = cost + (x != 0 && y != 0 ? Diagonal : Straight);
                    if (total >= queues.Length || !BattleField.Fits(next, size) || _found.TryGetValue(next, out var known) && known.Cost <= total)
                        continue;
                    if (blocked(next))
                    {
                        if (!flies)
                            continue;
                        _closed.Add(next);
                    }
                    _found[next] = (total, tile);
                    queues[total].Enqueue(next);
                }
            }
    }

    /// <param name="obstacle">Druga jednostka albo null, gdy nic nie stoi na drodze.</param>
    public static BattleReach Find(BattleTile start, int size, int speed, bool flies, (BattleTile Tile, int Size)? obstacle) =>
        new(start, size, Math.Max(0, speed), flies, tile => obstacle is { } other && BattleField.Overlap(tile, size, other.Tile, other.Size));

    /// <summary>Miejsca, na które da się dojść, bez tego, na którym jednostka stoi.</summary>
    public IEnumerable<BattleTile> Tiles => _found.Keys.Where(tile => tile != _start && !_closed.Contains(tile));

    /// <summary>Jednostka może tu stanąć. Na swoim polu stoi zawsze.</summary>
    public bool Contains(BattleTile tile) => _found.ContainsKey(tile) && !_closed.Contains(tile);

    /// <summary>Droga razem z polem, z którego jednostka rusza. Lecąca ma tylko początek i koniec.</summary>
    public IReadOnlyList<BattleTile> GetPath(BattleTile tile)
    {
        if (_flies && tile != _start)
            return [_start, tile];
        var path = new List<BattleTile> { tile };
        for (; tile != _start; path.Add(tile))
            tile = _found[tile].From;
        path.Reverse();
        return path;
    }
}
