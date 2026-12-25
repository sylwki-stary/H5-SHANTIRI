using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <param name="Mask">Krycie w narożnikach pól.</param>
/// <param name="IsWater">Rzeka albo jezioro w korycie, a nie grunt.</param>
internal sealed record GroundLayer(byte[] Mask, ModelMaterial Material, bool IsWater);

/// <summary>Skąd pochodzi kawałek gruntu. Liczba jest jego miejscem w kolejności rysowania warstwy.</summary>
// H5-Render: docs/engine/14a-terrain-functions.md §4, VA 00B6DF40
internal enum GroundSource
{
    /// <summary>Także rzeka.</summary>
    Tiles = 1,
    Object = 2,
    Crag = 3,
}

/// <summary>Kładzie płaskie siatki na terenie i dzieli je między warstwy gruntu, które przechodzą jedna w drugą.</summary>
// H5-Render: docs/pseudocode/terrain.md §5, VA 009DA180 (wierzchołek), 009DA9F0 (trójkąt); docs/engine/14a-terrain-functions.md §6
internal sealed class GroundMesher(Terrain terrain, IReadOnlyList<GroundLayer> layers)
{
    // Kawałki mapy, których nie widać, nie są rysowane. W grze kawałek ma 16 jednostek, a tu więcej, żeby było ich mniej.
    private const float CellSide = 48;
    private const float TextureSide = 16;

    private readonly SortedDictionary<(int Order, int Cell), PartBuilder> _ground = [];
    private readonly Dictionary<(ModelMaterial Material, int Cell), PartBuilder> _others = [];

    /// <summary>Części w kolejności rysowania: warstwy od najniższej, a po nich reszta.</summary>
    public IEnumerable<ModelPart> Finish() => _ground.Values.Concat(_others.Values).SelectMany(builder => builder.Finish());

    /// <summary>Dodaje siatkę, która dostaje tekstury gruntu. Jej wysokość liczy się od powierzchni terenu.</summary>
    /// <param name="indices">Po trzy na trójkąt.</param>
    public void AddGround(MeshVertex[] vertices, int[] indices, GroundSource source)
    {
        var placed = Array.ConvertAll(vertices, vertex => Place(vertex, source == GroundSource.Crag));
        var weights = Array.ConvertAll(placed, vertex => FindWeights(Flat(vertex.Position)));
        var triangles = layers.Select(_ => new List<int>()).ToArray();
        for (var i = 0; i < indices.Length; i += 3)
        {
            var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
            for (var k = layers.Count - 1; k >= 0; k--)
            {
                var (x, y, z) = (weights[a][k], weights[b][k], weights[c][k]);
                if (x + y + z == 0)
                    continue;
                triangles[k].AddRange([a, b, c]);
                if (x + y + z == 3 * 255)
                    break; // Niższych warstw tu nie widać.
            }
        }

        for (var k = 0; k < layers.Count; k++)
            if (triangles[k].Count > 0)
            {
                var layer = new MeshVertex[placed.Length];
                for (var i = 0; i < layer.Length; i++)
                    layer[i] = placed[i] with { Texture = Flat(placed[i].Position) / TextureSide, Color = Alpha(weights[i][k]) };
                GetLayer(k, source, placed[0].Position).Add(layer, [.. triangles[k]]);
            }
    }

    /// <summary>Dodaje wodę w korytach rzek. Leży trochę poniżej brzegu i nigdy niżej niż morze.</summary>
    /// <param name="origin">Róg kawałka, od którego liczą się współrzędne tekstury.</param>
    public void AddRiver(MeshVertex[] vertices, int[] indices, Vector2 origin)
    {
        const float lift = -0.4f;
        for (var k = 0; k < layers.Count; k++)
        {
            if (!layers[k].IsWater)
                continue;
            var water = Array.ConvertAll(vertices, vertex =>
            {
                var place = Flat(vertex.Position);
                var height = Math.Max(terrain.Sample(place).Full + terrain.FindRiverDepth(place) + lift, Terrain.SeaHeight);
                var weight = terrain.FindWeight(layers[k].Mask, place) == 0 ? 0 : terrain.FindRiverWeight(place);
                return new MeshVertex(new(place, height), Vector3.UnitZ, (place - origin) / TextureSide, FindSwing(place), Alpha(weight));
            });
            var seen = new List<int>();
            for (var i = 0; i < indices.Length; i += 3)
                if (((water[indices[i]].Color | water[indices[i + 1]].Color | water[indices[i + 2]].Color) & 0xFF000000) != 0)
                    seen.AddRange(indices.AsSpan(i, 3));
            if (seen.Count > 0)
                GetLayer(k, GroundSource.Tiles, vertices[0].Position).Add(water, [.. seen]);
        }
    }

    /// <summary>Kładzie na terenie siatkę z własnym materiałem.</summary>
    // H5-Render: docs/engine/14a-terrain-functions.md §6, VA 009D9BF0
    public void AddDraped(MeshVertex[] vertices, int[] indices, ModelMaterial material, bool isCrag) =>
        Add(Array.ConvertAll(vertices, vertex => Place(vertex, isCrag)), indices, material);

    /// <summary>Dodaje siatkę, która ma już swoje miejsce na mapie.</summary>
    public void Add(MeshVertex[] vertices, int[] indices, ModelMaterial material)
    {
        if (indices.Length == 0)
            return;
        var key = (material, FindCell(vertices[0].Position));
        if (!_others.TryGetValue(key, out var builder))
            _others.Add(key, builder = new(material));
        builder.Add(vertices, indices);
    }

    /// <summary>Kierunek, w którym kołysze się wierzchołek wody. Sąsiednie są od siebie niezależne.</summary>
    // Gra bierze go z tablicy liczb losowych. Tu kąt wychodzi z tego samego skrótu położenia. H5-Render: docs/engine/14a-terrain-functions.md §6, VA 00BCF6A0
    public static Vector2 FindSwing(Vector2 place)
    {
        var (sin, cos) = MathF.SinCos((int)(place.X * 543.42145f + place.Y * 432.43256f) % 65536);
        return new(sin, cos);
    }

    private static uint Alpha(int weight) => (uint)weight << 24 | 0xFFFFFF;

    private static Vector2 Flat(Vector3 position) => new(position.X, position.Y);

    private MeshVertex Place(MeshVertex vertex, bool isCrag)
    {
        // Zaokrąglenie daje sąsiednim kawałkom te same punkty.
        var place = new Vector2(MathF.Round(vertex.Position.X * 200), MathF.Round(vertex.Position.Y * 200)) * 0.005f;
        var ground = terrain.Sample(place);
        var normal = vertex.Normal + new Vector3(ground.Slope, 0);
        return vertex with
        {
            Position = new(place, vertex.Position.Z + (isCrag ? ground.Base : ground.Full)),
            Normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitZ,
        };
    }

    private int[] FindWeights(Vector2 place)
    {
        // Na zboczach podziemi grunt gaśnie ku szczytowi skały.
        var height = terrain.IsUnderground ? terrain.FindLevel(place) : Terrain.GroundLevel;
        var result = new int[layers.Count];
        for (var k = 0; k < result.Length; k++)
        {
            // Najniższa warstwa zawsze kryje wszystko.
            var weight = layers[k].IsWater ? 0 : k == 0 ? 255 : terrain.FindWeight(layers[k].Mask, place);
            result[k] = weight == 0 ? 0 : Math.Clamp((int)(weight * (24 - height) / 8), 1, 255);
        }
        return result;
    }

    private PartBuilder GetLayer(int layer, GroundSource source, Vector3 position)
    {
        var key = (layer * 4 | (int)source, FindCell(position));
        if (!_ground.TryGetValue(key, out var builder))
            _ground.Add(key, builder = new(layers[layer].Material));
        return builder;
    }

    private int FindCell(Vector3 position)
    {
        var (x, y) = ((int)(position.X / CellSide), (int)(position.Y / CellSide));
        return y * (int)(terrain.Width * 2 / CellSide + 2) + x;
    }
}
