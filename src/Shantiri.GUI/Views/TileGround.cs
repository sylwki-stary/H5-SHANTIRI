using System.Numerics;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Rodzaj pola, od którego zależy kolor.</summary>
internal enum TileColor
{
    Blocked,
    Entry,
    Hole,
}

/// <summary>Kolorowe pola mapy pod obiektem w podglądzie 3D.</summary>
internal static class TileGround
{
    // Pole ma 2 jednostki, a obiekt stoi na jego środku. H5-Render: docs/pseudocode/terrain.md §3, VA 00A42F60
    private const float Side = 2, Margin = 0.06f;

    // Tuż nad gruntem, żeby pola nie migały z podstawą modelu.
    private const float Height = 0.03f;
    private const byte Opacity = 150;

    /// <returns>Null, gdy obiekt nie ma żadnych pól.</returns>
    public static PosedModel? Create(MapObjectDesign design, Func<TileColor, Vector3> findColor)
    {
        MapTile[] blocked = [.. design.Blocked.Except(design.Entries)];
        ModelPart[] parts =
        [
            .. new[] { (TileColor.Blocked, blocked), (TileColor.Entry, [.. design.Entries]), (TileColor.Hole, [.. design.Holes.Except(design.Entries).Except(blocked)]) }
                .Where(group => group.Item2.Length > 0).Select(group => CreatePart(group.Item2, findColor(group.Item1))),
        ];
        return parts.Length == 0 ? null
            : new(new("Pola mapy", parts, default, default, []), Matrix4x4.Identity, new([], [.. parts.Select(_ => 1f)]));
    }

    /// <returns>Odległość od punktu do najdalszego rogu pola albo zero, gdy obiekt nie ma pól.</returns>
    public static float FindReach(MapObjectDesign design, Vector3 center) =>
        design.Blocked.Concat(design.Entries).Concat(design.Holes)
            .Select(tile => new Vector3(tile.X * Side - center.X, tile.Y * Side - center.Y, center.Z))
            .Select(offset => new Vector3(MathF.Abs(offset.X) + Side / 2, MathF.Abs(offset.Y) + Side / 2, offset.Z).Length())
            .DefaultIfEmpty(0).Max();

    private static ModelPart CreatePart(MapTile[] tiles, Vector3 color) => CreatePart(tiles.Select(tile => (new Vector2(tile.X, tile.Y) * Side, Side)), color, Opacity);

    /// <summary>Kolorowe kwadraty na gruncie, które nie zasłaniają cieni.</summary>
    /// <param name="squares">Środek i bok każdego.</param>
    internal static ModelPart CreatePart(IEnumerable<(Vector2 Center, float Side)> squares, Vector3 color, byte opacity)
    {
        var vertices = squares.SelectMany(square => new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(corner =>
            new MeshVertex(new(square.Center + new Vector2(corner.Item1, corner.Item2) * (square.Side / 2 - Margin), Height), Vector3.UnitZ, default, default, uint.MaxValue))).ToArray();
        var indices = Enumerable.Range(0, vertices.Length / 4).SelectMany(i => new[] { 0, 1, 2, 0, 2, 3 }.Select(corner => (ushort)(4 * i + corner)));
        var pixel = new TextureImage(1, 1, [Channel(color.Z), Channel(color.Y), Channel(color.X), opacity]);
        return new(new(vertices, [.. indices], []), new()
        {
            Texture = new([pixel], false, false), Alpha = MaterialAlpha.Overlay, IsSelfLit = true, IsTwoSided = true, CastsShadow = false, IsMark = true,
        });

        static byte Channel(float value) => (byte)Math.Clamp(value * 255, 0, 255);
    }
}
