using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Shantiri.Assets.Content;

namespace Shantiri.Assets.Maps;

/// <param name="Mask">Krycie w narożnikach pól, wiersz po wierszu.</param>
/// <param name="Tile">Ścieżka do obiektu AdvMapTile.</param>
internal sealed record TerrainLayer(byte[] Mask, string Tile);

/// <summary>Grunt w jednym miejscu mapy.</summary>
/// <param name="Full">Wysokość.</param>
/// <param name="Base">Wysokość bez płaskowyżu. Liczą się od niej skały i nachylenie.</param>
/// <param name="Slope">Nachylenie, dodawane do normalnej.</param>
internal readonly record struct GroundPoint(float Full, float Base, Vector2 Slope);

/// <summary>Teren jednego piętra mapy. Pole ma 2 na 2 jednostki, a wysokości i poziomy leżą w narożnikach pól.</summary>
// H5-Render: docs/pseudocode/terrain.md §1 i §2, VA 00C0FAA0 (plik), 00C0EC90 (brakujące tablice), 00C0E5B0 (węzły)
internal sealed class Terrain
{
    /// <summary>Zwykły grunt. Mniejszy poziom jest pod wodą, a 32 i 48 to płaskowyże.</summary>
    public const int GroundLevel = 16;

    public const float SeaHeight = 1.5f;

    private const int MaxSide = 1024;

    private readonly float[] _heights;
    private readonly byte[] _levels, _ramps, _rivers, _cragVariants;
    private readonly bool[] _covered, _dry, _solid;
    private readonly GroundPoint[] _nodes;

    private Terrain(TaggedBlock file, bool isUnderground)
    {
        (Width, Height, IsUnderground) = (ReadNumber(file, 2), ReadNumber(file, 3), isUnderground);
        if (Width is < 1 or > MaxSide || Height is < 1 or > MaxSide)
            throw new InvalidDataException("Teren mapy ma wielkość, której program nie rozumie.");

        var corners = (Width + 1) * (Height + 1);
        _heights = ReadArray<float>(file.Find(5), corners) ?? throw new InvalidDataException("Teren mapy nie ma wysokości.");
        _levels = ReadArray<byte>(file.Find(7), corners) ?? throw new InvalidDataException("Teren mapy nie ma poziomów.");
        _ramps = ReadArray<byte>(file.Find(8), corners) ?? new byte[corners];
        _rivers = ReadArray<byte>(file.Find(10), NodeWidth * NodeHeight) ?? new byte[NodeWidth * NodeHeight];
        var blocks = (Width / 3 + 1) * (Height / 3 + 1);
        _cragVariants = ReadArray<byte>(file.Find(16), blocks * 2) ?? CreateCragVariants(Width / 3 + 1, blocks);
        Layers =
        [
            .. from layer in file.Find(4)?.FindAll(1) ?? []
               let tile = layer.Find(3)?.Find(3) is { } link ? System.Text.Encoding.Latin1.GetString(link.Data).TrimEnd('\0') : ""
               select new TerrainLayer(ReadArray<byte>(layer.Find(2), corners) ?? new byte[corners], tile),
        ];
        (_covered, _dry, _solid) = (new bool[Width * Height], new bool[Width * Height], new bool[NodeWidth * NodeHeight]);
        _nodes = CreateNodes();
    }

    /// <summary>Liczba pól.</summary>
    public int Width { get; }
    public int Height { get; }

    /// <summary>Mówi o tym nazwa pliku. Znacznik w samym pliku bywa zły.</summary>
    public bool IsUnderground { get; }
    public IReadOnlyList<TerrainLayer> Layers { get; }

    /// <summary>Ile jednostek ma jeden stopień poziomu.</summary>
    public float LevelHeight => IsUnderground ? 1.125f : 0.125f;

    // Węzły leżą co pół pola.
    private int NodeWidth => 2 * Width + 1;
    private int NodeHeight => 2 * Height + 1;

    // Treść pliku ma jeszcze jeden blok wokół pól terenu. Badania go nie opisują, sprawdzono to na prawdziwej mapie.
    public static Terrain Read(byte[] file, bool isUnderground) =>
        new(TaggedBlock.OpenFile(file).Find(1) ?? throw new InvalidDataException("Plik terenu nie ma treści."), isUnderground);

    public int GetLevel(int x, int y) => _levels[y * (Width + 1) + x];

    /// <summary>Poziomy rogów w kolejności, której używają skały: (x, y), (x + k, y), (x + k, y + k), (x, y + k).</summary>
    public (int A, int B, int C, int D) GetLevels(int x, int y, int side = 1) =>
        (GetLevel(x, y), GetLevel(x + side, y), GetLevel(x + side, y + side), GetLevel(x, y + side));

    public bool IsRamp(int x, int y) => _ramps[y * (Width + 1) + x] != 0;

    public float GetHeight(int x, int y) => _heights[y * (Width + 1) + x];

    /// <summary>Czy skała na tym polu pochodzi z własnych ścian mapy i jaki ma numer odmiany.</summary>
    // H5-Render: docs/pseudocode/crags-shore.md §3, VA 009D63C0
    public (bool IsCustom, int Number) GetCragVariant(int x, int y)
    {
        var at = (y / 3 * (Width / 3 + 1) + x / 3) * 2;
        return (_cragVariants[at] != 0, _cragVariants[at + 1]);
    }

    /// <summary>To pole rysuje obiekt, który na nim stoi, na przykład wejście do kopalni.</summary>
    /// <param name="isWater">Obiekt z WaterBased zastępuje taflę morza, a każdy inny grunt i skały.</param>
    // H5-Render: docs/engine/14a-terrain-functions.md §3, VA 00A42A20; docs/pseudocode/terrain.md §3 (covered i covered2)
    public void Cover(int x, int y, bool isWater)
    {
        if (x >= 0 && y >= 0 && x < Width && y < Height)
            (isWater ? _dry : _covered)[y * Width + x] = true;
    }

    /// <summary>W tym polu nie ma gruntu ani skał.</summary>
    public bool IsCovered(int x, int y) => _covered[y * Width + x];

    /// <summary>W tym polu nie ma tafli morza.</summary>
    public bool IsDry(int x, int y) => _dry[y * Width + x];

    /// <summary>W tym polu stoi ściana, bo sąsiednie narożniki mają różne poziomy i nie ma zjazdu.</summary>
    // H5-Render: docs/engine/14a-terrain-functions.md §4, VA 00B6DF40
    public bool IsCliff(int x, int y)
    {
        return Differs(x, y, x + 1, y) || Differs(x + 1, y, x + 1, y + 1) || Differs(x + 1, y + 1, x, y + 1) || Differs(x, y + 1, x, y);

        bool Differs(int x0, int y0, int x1, int y1) => GetLevel(x0, y0) != GetLevel(x1, y1) && !(IsRamp(x0, y0) && IsRamp(x1, y1));
    }

    /// <summary>Boki zakrytych pól i pól z różnicą poziomów nie są dzielone przy rzece, bo skały i modele mają zwykłe boki.</summary>
    // H5-Render: docs/engine/14a-terrain-functions.md §6, VA 00C0E940
    public void MarkSolidSides()
    {
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var (a, b, c, d) = GetLevels(x, y);
                if (IsCovered(x, y) || a != b || b != c || c != d)
                    foreach (var (i, j) in new[] { (1, 0), (2, 1), (1, 2), (0, 1) })
                        _solid[(2 * y + j) * NodeWidth + 2 * x + i] = true;
            }
    }

    /// <summary>Czy grunt przy tym węźle jest dzielony gęściej, bo płynie tędy rzeka.</summary>
    public bool IsSplit(int i, int j) => _rivers[j * NodeWidth + i] != 0 && !_solid[j * NodeWidth + i];

    /// <summary>Grunt w tym miejscu. Punkt spoza mapy dostaje jej brzeg.</summary>
    // H5-Render: docs/engine/14a-terrain-functions.md §6, VA 009D9BF0 i 009D9F40
    public GroundPoint Sample(Vector2 place)
    {
        var (i, j, fx, fy) = Locate(place.X, place.Y, NodeWidth, NodeHeight);
        var at = j * NodeWidth + i;
        ref readonly var a = ref _nodes[at];
        ref readonly var b = ref _nodes[at + 1];
        ref readonly var c = ref _nodes[at + NodeWidth];
        ref readonly var d = ref _nodes[at + NodeWidth + 1];
        return new(Mix(a.Full, b.Full, c.Full, d.Full, fx, fy), Mix(a.Base, b.Base, c.Base, d.Base, fx, fy),
            Vector2.Lerp(Vector2.Lerp(a.Slope, b.Slope, fx), Vector2.Lerp(c.Slope, d.Slope, fx), fy));
    }

    /// <summary>Wysokość, na której stoi obiekt. Koryta rzeki tu nie ma.</summary>
    // H5-Render: docs/pseudocode/terrain.md §7, VA 00BCF910 (surowe wysokości, co całe pole)
    public float FindStand(Vector2 place)
    {
        var (i, j, fx, fy) = Locate(place.X / 2, place.Y / 2, Width + 1, Height + 1);
        var height = Mix(GetHeight(i, j), GetHeight(i + 1, j), GetHeight(i, j + 1), GetHeight(i + 1, j + 1), fx, fy);
        return IsUnderground ? height - (FindLevel(place) - GroundLevel) * LevelHeight : height;
    }

    public float FindLevel(Vector2 place)
    {
        var (i, j, fx, fy) = Locate(place.X / 2, place.Y / 2, Width + 1, Height + 1);
        return Mix(GetLevel(i, j), GetLevel(i + 1, j), GetLevel(i, j + 1), GetLevel(i + 1, j + 1), fx, fy);
    }

    /// <summary>Krycie warstwy, od 0 do 255. Maska jest podwajana w narożnikach, a dopiero potem uśredniana.</summary>
    // H5-Render: docs/engine/14a-terrain-functions.md §6, VA 009DA3E0; terra_quality = 0
    public int FindWeight(byte[] mask, Vector2 place) => Weigh(mask, Width + 1, Height + 1, place / 2, value => Math.Min(255, 2 * value));

    /// <summary>Krycie wody w korycie rzeki, od 0 do 255.</summary>
    // H5-Render: docs/engine/14a-terrain-functions.md §6, VA 009DA500
    public int FindRiverWeight(Vector2 place) => Weigh(_rivers, NodeWidth, NodeHeight, place, value => Math.Min(255, 4 * Math.Max(0, value - 50)));

    /// <summary>Głębokość koryta w jednostkach.</summary>
    public float FindRiverDepth(Vector2 place)
    {
        var (i, j, fx, fy) = Locate(place.X, place.Y, NodeWidth, NodeHeight);
        var at = j * NodeWidth + i;
        return Mix(_rivers[at], _rivers[at + 1], _rivers[at + NodeWidth], _rivers[at + NodeWidth + 1], fx, fy) / 128;
    }

    private static int Weigh(byte[] values, int width, int height, Vector2 place, Func<byte, int> convert)
    {
        var (i, j, fx, fy) = Locate(place.X, place.Y, width, height);
        var at = j * width + i;
        return (int)Mix(convert(values[at]), convert(values[at + 1]), convert(values[at + width]), convert(values[at + width + 1]), fx, fy);
    }

    private static (int I, int J, float X, float Y) Locate(float x, float y, int width, int height)
    {
        var (i, j) = (Math.Clamp((int)x, 0, width - 2), Math.Clamp((int)y, 0, height - 2));
        return (i, j, Math.Clamp(x - i, 0, 1), Math.Clamp(y - j, 0, 1));
    }

    private static float Mix(float a, float b, float c, float d, float x, float y) => (a * (1 - x) + b * x) * (1 - y) + (c * (1 - x) + d * x) * y;

    private GroundPoint[] CreateNodes()
    {
        var (full, low) = (new float[NodeWidth * NodeHeight], new float[NodeWidth * NodeHeight]);
        for (var j = 0; j < NodeHeight; j++)
            for (var i = 0; i < NodeWidth; i++)
            {
                var (x0, y0, x1, y1) = (i / 2, j / 2, (i + 1) / 2, (j + 1) / 2);
                var at = j * NodeWidth + i;
                var river = _rivers[at] / 128f;
                full[at] = Average(GetHeight) - river;
                low[at] = Average((x, y) => GetHeight(x, y) - GetLevel(x, y) * LevelHeight) - river;

                float Average(Func<int, int, float> get) => (get(x0, y0) + get(x1, y0) + get(x0, y1) + get(x1, y1)) / 4;
            }

        var nodes = new GroundPoint[full.Length];
        for (var j = 0; j < NodeHeight; j++)
            for (var i = 0; i < NodeWidth; i++)
            {
                var at = j * NodeWidth + i;
                var isInside = i > 0 && j > 0 && i < NodeWidth - 1 && j < NodeHeight - 1;
                nodes[at] = new(full[at], low[at], isInside ? new(low[at - 1] - low[at + 1], low[at - NodeWidth] - low[at + NodeWidth]) : default);
            }
        return nodes;
    }

    // Starsze pliki nie mają odmian skał. H5-Render: docs/pseudocode/crags-shore.md §3, VA 00C0EC90
    private static byte[] CreateCragVariants(int width, int count)
    {
        var result = new byte[count * 2];
        for (var i = 0; i < count; i++)
            result[i * 2 + 1] = (byte)(i % width * 67 + i / width * 123);
        return result;
    }

    private static int ReadNumber(TaggedBlock block, byte tag) => block.Find(tag) is { Data.Length: >= 4 } number ? BinaryPrimitives.ReadInt32LittleEndian(number.Data) : 0;

    /// <returns>Null, gdy tablicy brakuje albo ma inną wielkość. Gra też bierze wtedy wartości początkowe.</returns>
    private static T[]? ReadArray<T>(TaggedBlock? block, int count) where T : unmanaged =>
        block?.Find(3) is { } data && MemoryMarshal.Cast<byte, T>(data.Data) is var values && values.Length == count ? values.ToArray() : null;
}
