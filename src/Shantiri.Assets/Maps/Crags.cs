using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <summary>Kształt kawałka skały i to, jak jest obrócony.</summary>
/// <param name="Kind">Numer kształtu, od 0 do 7.</param>
/// <param name="Turn">Liczba obrotów o 90 stopni.</param>
/// <param name="IsMirrored">Po obrocie kawałek jest odbity w poziomie.</param>
internal readonly record struct CragPiece(int Kind, int Turn, bool IsMirrored);

/// <summary>Stawia modele skał tam, gdzie sąsiednie narożniki mają różne poziomy, a w podziemiach także ich pełne ściany.</summary>
// H5-Render: docs/pseudocode/crags-shore.md §1–§3, VA 00882E20 (wybór), 009D5670 (miejsce), 009D63C0 (odmiana)
internal sealed class Crags(Terrain terrain, Func<string, ModelContent?> readModel, IReadOnlyDictionary<int, IReadOnlyList<ModelContent>> customWalls)
{
    private const string SurfaceFolder = "_(Model)/TerrainObjects/Grass/Crags/", CaveFolder = "_(Model)/TerrainObjects/SubTerrain/Dungeonwalls/";

    // Numer w tablicy to rodzaj kawałka. Ujścia rzeki (8) nie ma, bo jego klucz nie może wystąpić w pliku mapy.
    private static readonly string[][] SurfaceModels =
    [
        ["Wall_01", "Wall_02", "Wall_03", "Wall_04"], ["CornerBig_01", "CornerBig_02", "CornerBig_03"],
        ["CornerSmall_01", "CornerSmall_02", "CornerSmall_03"], ["Ramp_p3"], ["Ramp_p2"], ["Down_Ramp_p3"], ["Down_Ramp_p2"], ["Ramp_p1"],
    ];

    private static readonly string[][] CaveModels =
    [
        [.. Enumerable.Range(1, 8).Select(number => $"Dungeonwall0{number}")],
        [.. Enumerable.Range(1, 4).Select(number => $"Dungeonwallinner0{number}")],
        [.. Enumerable.Range(1, 4).Select(number => $"Dungeonwallcorner0{number}")],
    ];

    /// <summary>Poziomy rogów ponad podstawą i to, przy których rogach jest zjazd, dla każdego rodzaju.</summary>
    private static readonly (int[] Levels, bool[] Ramps)[] Patterns =
    [
        ([0, 0, 16, 16], [false, false, false, false]),
        ([0, 16, 16, 16], [false, false, false, false]),
        ([16, 0, 0, 0], [false, false, false, false]),
        ([0, 0, 8, 16], [false, false, true, true]),
        ([0, 0, 0, 8], [false, false, true, true]),
        ([8, 0, 16, 16], [true, true, false, false]),
        ([16, 8, 16, 16], [true, true, false, false]),
        ([16, 0, 8, 16], [false, false, true, true]),
    ];

    private static readonly Dictionary<int, CragPiece> Pieces = CreatePieces();

    private readonly Dictionary<string, ModelContent?> _models = [];

    public void Add(GroundMesher mesher)
    {
        var side = terrain.IsUnderground ? 3 : 1;
        for (var y = 0; y + side <= terrain.Height; y += side)
            for (var x = 0; x + side <= terrain.Width; x += side)
                if (terrain.IsUnderground || !terrain.IsCovered(x, y) && terrain.IsCliff(x, y))
                    if (FindPiece(x, y, side) is var (piece, low) && FindModel(piece.Kind, x, y) is { } model)
                        foreach (var part in model.Parts)
                            Place(mesher, part, piece, x, y, low);
    }

    private (CragPiece Piece, int Low)? FindPiece(int x, int y, int side)
    {
        var (a, b, c, d) = terrain.GetLevels(x, y, side);
        var low = Math.Min(Math.Min(a, b), Math.Min(c, d)) & 0xF0;
        int[] levels = [a - low, b - low, c - low, d - low];
        bool[] ramps = [terrain.IsRamp(x, y), terrain.IsRamp(x + side, y), terrain.IsRamp(x + side, y + side), terrain.IsRamp(x, y + side)];
        var slopes = new bool[4];
        for (var i = 0; i < 4; i++)
            if ((i + 1) % 4 is var j && levels[i] != levels[j] && ramps[i] && ramps[j])
                slopes[i] = slopes[j] = true;
        return Pieces.TryGetValue(CreateKey(levels, slopes), out var piece) ? (piece, low) : null;
    }

    private ModelContent? FindModel(int kind, int x, int y)
    {
        var (isCustom, number) = terrain.GetCragVariant(x, y);
        if (isCustom && customWalls.GetValueOrDefault(kind) is { Count: > 0 } walls)
            return walls[number % walls.Count];
        if ((terrain.IsUnderground ? CaveModels : SurfaceModels).ElementAtOrDefault(kind) is not { } names)
            return null; // W podziemiach nie ma zjazdów.
        var path = $"{(terrain.IsUnderground ? CaveFolder : SurfaceFolder)}{names[number % names.Length]}.(Model).xdb";
        if (!_models.TryGetValue(path, out var model))
            _models.Add(path, model = readModel(path));
        return model;
    }

    private void Place(GroundMesher mesher, ModelPart part, CragPiece piece, int x, int y, int low)
    {
        // Model powierzchni liczy od rogu pola, a podziemi od środka bloku 3 na 3.
        var (side, start) = terrain.IsUnderground ? (0, 3) : (2, 0);
        var vertices = Array.ConvertAll(part.Mesh.Vertices, vertex =>
        {
            var place = Turn(new(vertex.Position.X, vertex.Position.Y), piece, side);
            return vertex with
            {
                Position = new(place.X + 2 * x + start, place.Y + 2 * y + start, vertex.Position.Z + low * terrain.LevelHeight),
                Normal = new(Turn(new(vertex.Normal.X, vertex.Normal.Y), piece, 0), vertex.Normal.Z),
            };
        });
        var indices = Array.ConvertAll(part.Mesh.Indices, index => (int)index);
        if (piece.IsMirrored)
            for (var i = 0; i < indices.Length; i += 3)
                (indices[i], indices[i + 1]) = (indices[i + 1], indices[i]);
        if (part.Material.IsGround)
            mesher.AddGround(vertices, indices, GroundSource.Crag);
        else
            mesher.AddDraped(vertices, indices, part.Material, isCrag: true);
    }

    private static Vector2 Turn(Vector2 place, CragPiece piece, float side)
    {
        var (x, y) = piece.Turn switch
        {
            0 => (place.X, place.Y),
            1 => (side - place.Y, place.X),
            2 => (side - place.X, side - place.Y),
            _ => (place.Y, side - place.X),
        };
        return new(piece.IsMirrored ? side - x : x, y);
    }

    // Tablica gry ma 56 wpisów. Każdy to klucz wzorcowy, obrócony i odbity tak samo jak siatka, więc wystarczą wzorce.
    // Odbicie w pionie z tablicy to obrót o 180 stopni i odbicie w poziomie.
    private static Dictionary<int, CragPiece> CreatePieces()
    {
        Vector2[] corners = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
        var result = new Dictionary<int, CragPiece>();
        foreach (var isMirrored in new[] { false, true })
            for (var kind = 0; kind < Patterns.Length; kind++)
                for (var turn = 0; turn < 4; turn++)
                {
                    var piece = new CragPiece(kind, turn, isMirrored);
                    var (levels, ramps) = (new int[4], new bool[4]);
                    for (var i = 0; i < 4; i++)
                    {
                        var at = Array.IndexOf(corners, Turn(corners[i], piece, 1));
                        (levels[at], ramps[at]) = (Patterns[kind].Levels[i], Patterns[kind].Ramps[i]);
                    }
                    result.TryAdd(CreateKey(levels, ramps), piece);
                }
        return result;
    }

    /// <summary>Jedna liczba z poziomów i zjazdów. Poziomy powyżej 16 nie pasują do żadnego kawałka.</summary>
    private static int CreateKey(int[] levels, bool[] ramps)
    {
        var key = 0;
        for (var i = 0; i < 4; i++)
            key = key << 6 | Math.Min(levels[i], 31) << 1 | (ramps[i] ? 1 : 0);
        return key;
    }

    /// <summary>Liczba układów rogów, dla których jest kawałek skały.</summary>
    internal static int PieceCount => Pieces.Count;
}
