using System.Numerics;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Co oznacza kolor pola bitwy.</summary>
internal enum BattleColor
{
    /// <summary>Sama ziemia.</summary>
    Ground,
    Tile,

    /// <summary>Dokąd dojdzie jednostka, która ma ruch.</summary>
    Reach,

    /// <summary>Gdzie stanie po kliknięciu.</summary>
    Goal,

    /// <summary>Jednostka, która ma ruch.</summary>
    Active,

    /// <summary>Przeciwnik pod myszą.</summary>
    Target,
}

/// <summary>Ziemia i znaki na polach makiety.</summary>
// H5-Render: docs/pseudocode/combat-screen-parts-code.md §6 (rodzaje znaków). Kolory gry są w danych interfejsu, a tu są własne, z motywu programu.
internal sealed class BattleGround(Func<BattleColor, Vector3> findColor)
{
    // Ziemia sięga dużo dalej niż pole, żeby nie urywała się w obrazie. Kamera przesuwa się tylko nad jej środkiem.
    private const float HalfWidth = 90, HalfDepth = 90;

    private (string Key, PosedModel Marks)? _known;

    /// <summary>Scena z samą ziemią i kamerą z początku walki.</summary>
    public ModelContent CreateScene()
    {
        MeshVertex[] corners = [.. new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(corner =>
            new MeshVertex(new(corner.Item1 * HalfWidth, corner.Item2 * HalfDepth, 0), Vector3.UnitZ, default, default, uint.MaxValue))];
        var (min, max) = (new Vector3(-HalfWidth, -HalfDepth, 0), new Vector3(HalfWidth, HalfDepth, 0));
        var ground = new ModelContent("Ziemia", [new(new(corners, [0, 1, 2, 0, 2, 3], []), new() { Color = findColor(BattleColor.Ground) })], min, max, []);
        return new("Pole bitwy", [], min / 5, max / 5, []) { Scene = new([], [], BattleCamera.CreateScene(), null) { Props = [new(ground, Matrix4x4.Identity)], IsMap = true } };
    }

    /// <summary>Znaki na polach. Bez zmian oddaje ten sam model, żeby podgląd nie wysyłał go na kartę od nowa.</summary>
    /// <param name="marks">Zaznaczone miejsca. Późniejsze zasłania wcześniejsze.</param>
    public PosedModel CreateMarks(IReadOnlyList<BattleMark> marks)
    {
        var key = string.Join(';', marks.Select(mark => $"{mark.Color}{mark.Tile.X},{mark.Tile.Y},{mark.Size}"));
        if (_known is { } known && known.Key == key)
            return known.Marks;
        var taken = new HashSet<BattleTile>();
        var groups = new Dictionary<BattleColor, List<(Vector2, float)>>();
        foreach (var mark in marks.Reverse().Concat(BattleField.Tiles.Select(tile => new BattleMark(BattleColor.Tile, tile, 1))))
        {
            BattleTile[] cells = [.. BattleField.GetCells(mark.Tile, mark.Size)];
            if (cells.Any(taken.Contains))
            {
                // Duży znak ustępuje mniejszemu tylko tam, gdzie się pokrywają.
                foreach (var cell in cells.Where(taken.Add))
                    Add(mark.Color, cell, 1);
                continue;
            }
            taken.UnionWith(cells);
            Add(mark.Color, mark.Tile, mark.Size);
        }
        ModelPart[] parts = [.. groups.OrderBy(group => group.Key).Select(group => TileGround.CreatePart(group.Value, findColor(group.Key), group.Key == BattleColor.Tile ? (byte)45 : (byte)130))];
        var model = new ModelContent("Znaki na polach", parts, new(-HalfWidth, -HalfDepth, 0), new(HalfWidth, HalfDepth, 0.1f), []);
        _known = (key, new(model, Matrix4x4.Identity, new([], [.. parts.Select(_ => 1f)])));
        return _known.Value.Marks;

        void Add(BattleColor color, BattleTile tile, int size)
        {
            if (!groups.TryGetValue(color, out var group))
                groups.Add(color, group = []);
            group.Add((BattleField.FindCenter(tile, size), size * BattleField.TileSide));
        }
    }
}

/// <summary>Znak na polu.</summary>
/// <param name="Size">Bok w polach. Duża jednostka ma jeden znak na wszystkich swoich polach.</param>
internal sealed record BattleMark(BattleColor Color, BattleTile Tile, int Size);
