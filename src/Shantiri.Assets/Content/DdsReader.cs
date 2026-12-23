using System.Buffers.Binary;
using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta teksturę DDS w formatach, które zna gra.</summary>
internal static class DdsReader
{
    private const int DataStart = 128;
    private const int MaxSide = 16384;

    public static TextureContent Read(byte[] file, int wantedSize)
    {
        var (format, levels) = FindLevels(file);
        // Od największego poziomu w dół, dopóki obraz nie jest mniejszy, niż trzeba.
        var wanted = levels.FindLast(level => Math.Max(level.Width, level.Height) >= wantedSize) ?? levels[0];
        return new(levels[0].Width, levels[0].Height, format.Name, levels.Count, format.Decode(file, wanted));
    }

    /// <summary>Poziomy, których używa gra. Najmniejsze pomija.</summary>
    // H5-Render: docs/engine/09-materials.md, VA 00A9D010
    public static IReadOnlyList<TextureImage> ReadLevels(byte[] file)
    {
        var (format, levels) = FindLevels(file);
        var used = BitOperations.Log2((uint)Math.Min(levels[0].Width, levels[0].Height)) - (format.BytesPerBlock > 0 ? 2 : 0);
        return [.. levels.Take(Math.Max(1, used)).Select(level => format.Decode(file, level))];
    }

    private static (Format Format, List<Level> Levels) FindLevels(byte[] file)
    {
        if (file.Length < DataStart || U32(file, 0) != 0x20534444) // "DDS "
            throw new InvalidDataException("To nie jest plik DDS.");
        var (height, width, mips) = (U32(file, 12), U32(file, 16), U32(file, 28));
        if (width is 0 or > MaxSide || height is 0 or > MaxSide)
            throw new InvalidDataException("Tekstura ma nieprawidłowy rozmiar.");

        var format = FindFormat(file);
        var levels = new List<Level>();
        var (w, h) = ((int)width, (int)height);
        for (long at = DataStart; levels.Count < Math.Max(1, mips);)
        {
            var size = format.SizeOf(w, h);
            if (at + size > file.Length)
                break;
            levels.Add(new(w, h, (int)at, (int)size));
            at += size;
            if (w == 1 && h == 1)
                break;
            (w, h) = (Math.Max(1, w / 2), Math.Max(1, h / 2));
        }
        return levels.Count == 0 ? throw new InvalidDataException("Plik DDS jest krótszy, niż wynika z rozmiaru tekstury.") : (format, levels);
    }

    private sealed record Level(int Width, int Height, int Start, int Size);

    private delegate byte[] Decoder(ReadOnlySpan<byte> data, int width, int height);

    private sealed record Format(string Name, Decoder Decoder, int BytesPerPixel, int BytesPerBlock = 0)
    {
        public TextureImage Decode(byte[] file, Level level) =>
            new(level.Width, level.Height, Decoder(file.AsSpan(level.Start, level.Size), level.Width, level.Height));

        // Poziomy mniejsze od bloku zajmują cały blok. Gra takich nie czyta (H5-Render: docs/engine/09c-textures-detail.md, VA 00A9D010).
        public long SizeOf(int width, int height) =>
            BytesPerBlock > 0 ? (width + 3L) / 4 * ((height + 3L) / 4) * BytesPerBlock : (long)width * height * BytesPerPixel;
    }

    // H5-Render: docs/engine/09c-textures-detail.md, VA 00A9CDC0. Maski kolorów poza zieloną gra pomija.
    private static Format FindFormat(byte[] file)
    {
        var (flags, bits, green) = (U32(file, 80), U32(file, 88), U32(file, 96));
        if ((flags & 4) != 0)
            return U32(file, 84) switch
            {
                0x31545844 => new("DXT1", (data, w, h) => DecodeBlocks(data, w, h, BlockAlpha.None), 0, 8),
                0x32545844 => new("DXT2", (data, w, h) => DecodeBlocks(data, w, h, BlockAlpha.Plain), 0, 16),
                0x33545844 => new("DXT3", (data, w, h) => DecodeBlocks(data, w, h, BlockAlpha.Plain), 0, 16),
                0x34545844 => new("DXT4", (data, w, h) => DecodeBlocks(data, w, h, BlockAlpha.Interpolated), 0, 16),
                0x35545844 => new("DXT5", (data, w, h) => DecodeBlocks(data, w, h, BlockAlpha.Interpolated), 0, 16),
                _ => throw Unsupported(),
            };
        if (bits == 32)
            return new("32 bity", (data, _, _) => data.ToArray(), 4);
        if (bits == 16 && (flags & 0x40) != 0)
            return green switch
            {
                0xF0 => new("16 bitów, 4-4-4-4", (data, _, _) => Decode16(data, c => Pack(c >> 8 & 15, 15, c >> 4 & 15, 15, c & 15, 15, (c >> 12) * 17)), 2),
                0x7E0 => new("16 bitów, 5-6-5", (data, _, _) => Decode16(data, c => Pack(c >> 11, 31, c >> 5 & 63, 63, c & 31, 31, 255)), 2),
                0x3E0 => new("16 bitów, 1-5-5-5", (data, _, _) => Decode16(data, c => Pack(c >> 10 & 31, 31, c >> 5 & 31, 31, c & 31, 31, (c >> 15) * 255)), 2),
                _ => throw Unsupported(),
            };
        throw Unsupported();

        // Gra nie zgłasza błędu, tylko czyta taki plik jak 32-bitowy i pokazuje zły obraz.
        static InvalidDataException Unsupported() => new("Tego formatu DDS gra nie obsługuje. Pokaże zniekształcony obraz.");
    }

    private static byte[] Decode16(ReadOnlySpan<byte> data, Func<int, uint> convert)
    {
        var pixels = new byte[data.Length * 2];
        for (var i = 0; i < data.Length; i += 2)
            BinaryPrimitives.WriteUInt32LittleEndian(pixels.AsSpan(i * 2), convert(BinaryPrimitives.ReadUInt16LittleEndian(data[i..])));
        return pixels;
    }

    private enum BlockAlpha
    {
        None,
        Plain,
        Interpolated,
    }

    private static byte[] DecodeBlocks(ReadOnlySpan<byte> data, int width, int height, BlockAlpha alpha)
    {
        var pixels = new byte[width * height * 4];
        Span<uint> colors = stackalloc uint[4];
        Span<int> levels = stackalloc int[8];
        var at = 0;
        for (var top = 0; top < height; top += 4)
            for (var left = 0; left < width; left += 4)
            {
                ulong alphaBits = 0;
                if (alpha != BlockAlpha.None)
                {
                    alphaBits = BinaryPrimitives.ReadUInt64LittleEndian(data[at..]);
                    if (alpha == BlockAlpha.Interpolated)
                    {
                        FillLevels(levels, (int)(alphaBits & 255), (int)(alphaBits >> 8 & 255));
                        alphaBits >>= 16;
                    }
                    at += 8;
                }
                FillColors(colors, data[at..], canBeTransparent: alpha == BlockAlpha.None);
                var indexes = U32(data, at + 4);
                at += 8;

                for (var i = 0; i < 16; i++, indexes >>= 2)
                {
                    var color = colors[(int)(indexes & 3)];
                    if (alpha == BlockAlpha.Plain)
                        color = color & 0xFFFFFF | (uint)(alphaBits >> i * 4 & 15) * 17 << 24;
                    else if (alpha == BlockAlpha.Interpolated)
                        color = color & 0xFFFFFF | (uint)levels[(int)(alphaBits >> i * 3 & 7)] << 24;
                    var (x, y) = (left + i % 4, top + i / 4);
                    if (x < width && y < height)
                        BinaryPrimitives.WriteUInt32LittleEndian(pixels.AsSpan((y * width + x) * 4), color);
                }
            }
        return pixels;
    }

    private static void FillColors(Span<uint> colors, ReadOnlySpan<byte> block, bool canBeTransparent)
    {
        int a = BinaryPrimitives.ReadUInt16LittleEndian(block), b = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
        colors[0] = From565(a);
        colors[1] = From565(b);
        if (a > b || !canBeTransparent)
        {
            colors[2] = Mix(colors[0], colors[1], 2, 1);
            colors[3] = Mix(colors[0], colors[1], 1, 2);
        }
        else
        {
            colors[2] = Mix(colors[0], colors[1], 1, 1);
            colors[3] = 0;
        }
    }

    private static void FillLevels(Span<int> levels, int a, int b)
    {
        (levels[0], levels[1]) = (a, b);
        var steps = a > b ? 7 : 5;
        for (var i = 1; i < steps; i++)
            levels[i + 1] = ((steps - i) * a + i * b) / steps;
        if (steps == 5)
            (levels[6], levels[7]) = (0, 255);
    }

    private static uint From565(int color) => Pack(color >> 11, 31, color >> 5 & 63, 63, color & 31, 31, 255);

    private static uint Pack(int red, int maxRed, int green, int maxGreen, int blue, int maxBlue, int alpha) =>
        (uint)(blue * 255 / maxBlue | green * 255 / maxGreen << 8 | red * 255 / maxRed << 16 | alpha << 24);

    private static uint Mix(uint a, uint b, uint partA, uint partB)
    {
        var mixed = 0xFF000000;
        for (var shift = 0; shift < 24; shift += 8)
            mixed |= ((a >> shift & 255) * partA + (b >> shift & 255) * partB) / (partA + partB) << shift;
        return mixed;
    }

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
}
