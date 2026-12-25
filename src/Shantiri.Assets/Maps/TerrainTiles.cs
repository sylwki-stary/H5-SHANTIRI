using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <summary>Układa na mapie pola gruntu, wodę, płyty nad skałą podziemi i ściany na brzegach.</summary>
// H5-Render: docs/engine/14a-terrain-functions.md §4, VA 00B6DF40
internal static class TerrainTiles
{
    private const int PatchSide = 8;
    private static readonly ModelMaterial Black = new() { Color = Vector3.Zero, IsSelfLit = true, CastsShadow = false };

    /// <param name="sea">Materiał morza albo null, gdy gra go nie ma.</param>
    public static void Add(GroundMesher mesher, Terrain terrain, ModelMaterial? sea)
    {
        for (var y = 0; y < terrain.Height; y += PatchSide)
            for (var x = 0; x < terrain.Width; x += PatchSide)
            {
                AddPatch(mesher, terrain, x, y);
                if (sea is not null)
                    AddSea(mesher, terrain, sea, x, y);
            }
        if (terrain.IsUnderground)
            AddPlates(mesher, terrain);
        AddEdges(mesher, terrain);
    }

    private static void AddPatch(GroundMesher mesher, Terrain terrain, int left, int bottom)
    {
        var (all, ground) = (new FlatMesh(), new FlatMesh());
        for (var y = bottom; y < Math.Min(bottom + PatchSide, terrain.Height); y++)
            for (var x = left; x < Math.Min(left + PatchSide, terrain.Width); x++)
            {
                AddTile(all, terrain, x, y);
                var (a, b, c, d) = terrain.GetLevels(x, y);
                var isFlat = a == Terrain.GroundLevel && b == a && c == a && d == a;
                if (!terrain.IsCovered(x, y) && (terrain.IsUnderground ? isFlat : !terrain.IsCliff(x, y)))
                    AddTile(ground, terrain, x, y);
            }
        if (!ground.IsEmpty)
            mesher.AddGround(ground.Vertices, ground.Indices, GroundSource.Tiles);
        mesher.AddRiver(all.Vertices, all.Indices, new Vector2(left, bottom) * 2);
    }

    // Pole to cztery trójkąty wokół środka, a przy rzece każdy z nich dzieli się jeszcze raz.
    // H5-Render: docs/engine/14a-terrain-functions.md §6, VA 00B15090 i 00B151F0
    private static void AddTile(FlatMesh mesh, Terrain terrain, int x, int y)
    {
        var middle = new Vector2(2 * x + 1, 2 * y + 1);
        ReadOnlySpan<Vector2> corners = [middle + new Vector2(-1, -1), middle + new Vector2(1, -1), middle + new Vector2(1, 1), middle + new Vector2(-1, 1)];
        Span<bool> split = stackalloc bool[4];
        for (var i = 0; i < 4; i++)
        {
            var side = (corners[i] + corners[(i + 1) % 4]) / 2;
            split[i] = terrain.IsSplit((int)side.X, (int)side.Y);
        }
        var isWhole = !split.Contains(true);
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % 4]);
            if (isWhole)
            {
                mesh.Add(a, b, middle);
                continue;
            }
            var (side, nearA, nearB) = ((a + b) / 2, (a + middle) / 2, (b + middle) / 2);
            if (split[i])
            {
                mesh.Add(a, side, nearA);
                mesh.Add(middle, nearA, side);
                mesh.Add(b, nearB, side);
                mesh.Add(middle, side, nearB);
            }
            else
            {
                // Sąsiednie pole nie jest tu podzielone, więc bok zostaje cały i nie ma szczeliny.
                mesh.Add(a, nearB, nearA);
                mesh.Add(a, b, nearB);
                mesh.Add(middle, nearA, nearB);
            }
        }
    }

    // H5-Render: docs/engine/14a-terrain-functions.md §10, VA 00883680, 00884260 (róg) i 008843D0 (środek)
    private static void AddSea(GroundMesher mesher, Terrain terrain, ModelMaterial material, int left, int bottom)
    {
        var (vertices, indices) = (new List<MeshVertex>(), new List<int>());
        for (var y = bottom; y < Math.Min(bottom + PatchSide, terrain.Height); y++)
            for (var x = left; x < Math.Min(left + PatchSide, terrain.Width); x++)
            {
                var (a, b, c, d) = terrain.GetLevels(x, y);
                int[] depth = [Depth(a), Depth(b), Depth(c), Depth(d)];
                if (terrain.IsDry(x, y) || depth.Max() == 0)
                    continue;
                var first = vertices.Count;
                AddCorner(x, y, depth[0]);
                AddCorner(x + 1, y, depth[1]);
                AddCorner(x + 1, y + 1, depth[2]);
                AddCorner(x, y + 1, depth[3]);
                Add(x + 0.5f, y + 0.5f, depth.Sum() / 4, new(MathF.Sin(x + 0.5f) * MathF.Sin(y + 0.5f), 1.1f));
                for (var i = 0; i < 4; i++)
                    indices.AddRange([first + i, first + (i + 1) % 4, first + 4]);
            }
        if (vertices.Count > 0)
            mesher.Add([.. vertices], [.. indices], material);

        static int Depth(int level) => Math.Clamp((int)((Terrain.GroundLevel - level) * 15.9375f), 0, 255);

        void AddCorner(int x, int y, int depth) => Add(x, y, depth, GroundMesher.FindSwing(new Vector2(x, y) * 2));

        void Add(float x, float y, int depth, Vector2 swing)
        {
            var place = new Vector2(x, y) * 2;
            vertices.Add(new(new(place, Terrain.SeaHeight), Vector3.UnitZ, new((x - left) / PatchSide, (y - bottom) / PatchSide), swing,
                (uint)depth << 24 | 0xFFFFFF));
        }
    }

    // Czarne płyty zakrywają pełną skałę podziemi. H5-Render: docs/pseudocode/crags-shore.md §4
    private static void AddPlates(GroundMesher mesher, Terrain terrain)
    {
        var veil = Black with { Alpha = MaterialAlpha.Overlay, UsesVertexAlpha = true };
        for (var y = 0; y < terrain.Height; y++)
            for (var x = 0; x < terrain.Width; x++)
            {
                var (a, b, c, d) = terrain.GetLevels(x, y);
                if (a == Terrain.GroundLevel && b == a && c == a && d == a)
                    continue;
                var mesh = new FlatMesh();
                AddTile(mesh, terrain, x, y);
                mesher.AddDraped(Array.ConvertAll(mesh.Vertices, vertex => vertex with { Position = vertex.Position with { Z = -0.5f } }), mesh.Indices, Black, isCrag: false);
                if (a == 32 && b == a && c == a && d == a)
                    mesher.AddDraped(Array.ConvertAll(mesh.Vertices, vertex => vertex with { Color = 0xB3FFFFFF }), mesh.Indices, veil, isCrag: false); // krycie 0,7
            }
    }

    // Brzeg mapy to czarna ściana w dół. H5-Render: docs/engine/14a-terrain-functions.md §4, VA 00B6D950
    private static void AddEdges(GroundMesher mesher, Terrain terrain)
    {
        const float depth = 40;
        var (right, top) = (terrain.Width, terrain.Height);
        for (var x = 0; x < right; x++)
        {
            AddWall(x, 0, x + 1, 0);
            AddWall(x + 1, top, x, top);
        }
        for (var y = 0; y < top; y++)
        {
            AddWall(right, y, right, y + 1);
            AddWall(0, y + 1, 0, y);
        }

        void AddWall(int x0, int y0, int x1, int y1)
        {
            var (a, b) = (new Vector3(x0 * 2, y0 * 2, terrain.GetHeight(x0, y0)), new Vector3(x1 * 2, y1 * 2, terrain.GetHeight(x1, y1)));
            var down = new Vector3(0, 0, -depth);
            mesher.Add([Corner(a), Corner(b), Corner(b + down), Corner(a + down)], [2, 1, 0, 3, 2, 0], Black);
        }

        static MeshVertex Corner(Vector3 position) => new(position, Vector3.UnitZ, default, default, 0xFFFFFFFF);
    }

    /// <summary>Płaska siatka. Trójkąty o wspólnym rogu dzielą jeden wierzchołek.</summary>
    private sealed class FlatMesh
    {
        private readonly Dictionary<Vector2, int> _numbers = [];
        private readonly List<int> _indices = [];

        public bool IsEmpty => _indices.Count == 0;
        public MeshVertex[] Vertices => [.. _numbers.Keys.Select(place => new MeshVertex(new(place, 0), Vector3.UnitZ, default, default, 0xFFFFFFFF))];
        public int[] Indices => [.. _indices];

        public void Add(Vector2 a, Vector2 b, Vector2 c)
        {
            foreach (var place in (ReadOnlySpan<Vector2>)[a, b, c])
            {
                if (!_numbers.TryGetValue(place, out var number))
                    _numbers.Add(place, number = _numbers.Count);
                _indices.Add(number);
            }
        }
    }
}
