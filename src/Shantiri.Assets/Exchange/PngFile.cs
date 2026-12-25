using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Obrazy PNG: zapis przy eksporcie i odczyt tego, co zapisał edytor. Nie potrzebuje żadnej biblioteki.</summary>
// Format: specyfikacja PNG, W3C.
internal static class PngFile
{
    private const int MaxSide = 16384;
    private static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    // Obraz z przeplotem jest zapisany jako siedem mniejszych. Kolumny: początek i odstęp w poziomie, potem w pionie.
    private static readonly (int X, int StepX, int Y, int StepY)[] Interlaced =
        [(0, 8, 0, 8), (4, 8, 0, 8), (0, 4, 4, 8), (2, 4, 0, 4), (0, 2, 2, 4), (1, 2, 0, 2), (0, 1, 1, 2)];

    public static bool IsPng(ReadOnlySpan<byte> file) => file.StartsWith(Signature);

    /// <param name="isQuick">Obraz jest tylko na chwilę, więc szybkość liczy się bardziej niż wielkość pliku.</param>
    public static byte[] Write(TextureImage image, bool isQuick = false)
    {
        // Bez przezroczystości wystarczą trzy bajty na piksel.
        var hasAlpha = false;
        for (var i = 3; i < image.Pixels.Length && !hasAlpha; i += 4)
            hasAlpha = image.Pixels[i] != 255;
        var size = hasAlpha ? 4 : 3;
        var stride = image.Width * size;
        byte[] above = new byte[stride], row = new byte[stride], best = new byte[stride], attempt = new byte[stride];

        using var packed = new MemoryStream();
        using (var deflate = new ZLibStream(packed, isQuick ? CompressionLevel.Fastest : CompressionLevel.Optimal, leaveOpen: true))
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    var pixel = image.Pixels.AsSpan((y * image.Width + x) * 4, 4);
                    (row[x * size], row[x * size + 1], row[x * size + 2]) = (pixel[2], pixel[1], pixel[0]);
                    if (hasAlpha)
                        row[x * size + 3] = pixel[3];
                }
                // Filtr, po którym zostają najmniejsze różnice, zwykle najlepiej się pakuje.
                var (bestFilter, bestSum) = (0, long.MaxValue);
                foreach (var filter in isQuick ? (ReadOnlySpan<int>)[1] : [1, 2, 4])
                {
                    var sum = 0L;
                    for (var i = 0; i < stride; i++)
                    {
                        var (left, corner) = i < size ? ((byte)0, (byte)0) : (row[i - size], above[i - size]);
                        attempt[i] = (byte)(row[i] - Predict(filter, left, above[i], corner));
                        sum += Math.Abs((int)(sbyte)attempt[i]);
                    }
                    if (sum < bestSum)
                        (bestFilter, bestSum, best, attempt) = (filter, sum, attempt, best);
                }
                deflate.WriteByte((byte)bestFilter);
                deflate.Write(best);
                (above, row) = (row, above);
            }

        using var file = new MemoryStream();
        file.Write(Signature);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), image.Height);
        (header[8], header[9]) = (8, (byte)(hasAlpha ? 6 : 2));
        WriteChunk(file, "IHDR", header);
        WriteChunk(file, "IDAT", packed.ToArray());
        WriteChunk(file, "IEND", []);
        return file.ToArray();
    }

    /// <exception cref="InvalidDataException">Obraz jest uszkodzony.</exception>
    public static TextureImage Read(byte[] file)
    {
        if (!IsPng(file))
            throw new InvalidDataException("To nie jest obraz PNG.");
        try
        {
            return ReadChunks(file);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException or EndOfStreamException)
        {
            throw new InvalidDataException("Obraz PNG jest uszkodzony.", e);
        }
    }

    private static TextureImage ReadChunks(byte[] file)
    {
        ReadOnlySpan<byte> header = [], palette = [], transparent = [];
        using var packed = new MemoryStream();
        for (var at = Signature.Length; at + 8 <= file.Length;)
        {
            var size = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            var kind = Encoding.ASCII.GetString(file, at + 4, 4);
            var data = file.AsSpan(at + 8, size);
            if (kind == "IHDR")
                header = data;
            else if (kind == "PLTE")
                palette = data;
            else if (kind == "tRNS")
                transparent = data;
            else if (kind == "IDAT")
                packed.Write(data);
            else if (kind == "IEND")
                break;
            at += size + 12;
        }

        var (width, height) = (BinaryPrimitives.ReadInt32BigEndian(header), BinaryPrimitives.ReadInt32BigEndian(header[4..]));
        var (bits, color, isInterlaced) = (header[8], header[9], header[12] != 0);
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            throw new InvalidDataException("Obraz PNG ma nieprawidłowy rozmiar.");
        var samples = color switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => throw new InvalidDataException("Obraz PNG ma nieznany rodzaj kolorów.") };
        if (bits is not (1 or 2 or 4 or 8 or 16))
            throw new InvalidDataException("Obraz PNG ma nieznaną głębię kolorów.");

        packed.Position = 0;
        using var data2 = new ZLibStream(packed, CompressionMode.Decompress);
        var pixels = new byte[width * height * 4];
        var step = Math.Max(1, samples * bits / 8);
        foreach (var (startX, stepX, startY, stepY) in isInterlaced ? Interlaced : [(0, 1, 0, 1)])
        {
            var (columns, rows) = ((width - startX + stepX - 1) / stepX, (height - startY + stepY - 1) / stepY);
            if (columns <= 0 || rows <= 0)
                continue;
            byte[] row = new byte[(columns * samples * bits + 7) / 8], above = new byte[row.Length];
            for (var y = 0; y < rows; y++)
            {
                var filter = data2.ReadByte();
                data2.ReadExactly(row);
                for (var i = 0; i < row.Length; i++)
                {
                    var (left, corner) = i < step ? ((byte)0, (byte)0) : (row[i - step], above[i - step]);
                    row[i] += Predict(filter, left, above[i], corner);
                }
                for (var x = 0; x < columns; x++)
                    SetPixel(pixels.AsSpan(((startY + y * stepY) * width + startX + x * stepX) * 4, 4), row, x, palette, transparent);
                (row, above) = (above, row);
            }
        }
        return new(width, height, pixels);

        void SetPixel(Span<byte> pixel, byte[] row, int x, ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparent)
        {
            Span<int> raw = stackalloc int[4];
            for (var i = 0; i < samples; i++)
            {
                var at = (x * samples + i) * bits;
                raw[i] = bits switch
                {
                    16 => row[at / 8] << 8 | row[at / 8 + 1],
                    8 => row[at / 8],
                    _ => row[at / 8] >> 8 - bits - at % 8 & (1 << bits) - 1,
                };
            }
            if (color == 3)
            {
                var entry = palette.Slice(raw[0] * 3, 3);
                (pixel[0], pixel[1], pixel[2], pixel[3]) = (entry[2], entry[1], entry[0], raw[0] < transparent.Length ? transparent[raw[0]] : (byte)255);
                return;
            }
            var isGray = color is 0 or 4;
            // Jeden kolor może być oznaczony jako przezroczysty.
            var isHidden = color is 0 or 2 && transparent.Length >= samples * 2;
            for (var i = 0; i < samples && isHidden; i++)
                isHidden = raw[i] == BinaryPrimitives.ReadUInt16BigEndian(transparent[(i * 2)..]);
            (pixel[2], pixel[1], pixel[0]) = isGray ? (ToByte(raw[0]), ToByte(raw[0]), ToByte(raw[0])) : (ToByte(raw[0]), ToByte(raw[1]), ToByte(raw[2]));
            pixel[3] = isHidden ? (byte)0 : color == 4 ? ToByte(raw[1]) : color == 6 ? ToByte(raw[3]) : (byte)255;
        }

        byte ToByte(int value) => bits switch { 16 => (byte)((value * 255 + 32767) / 65535), 8 => (byte)value, _ => (byte)(value * 255 / ((1 << bits) - 1)) };
    }

    private static byte Predict(int filter, byte left, byte above, byte corner)
    {
        switch (filter)
        {
            case 0:
                return 0;
            case 1:
                return left;
            case 2:
                return above;
            case 3:
                return (byte)((left + above) / 2);
            case 4:
                var (byLeft, byAbove, byCorner) = (Math.Abs(above - corner), Math.Abs(left - corner), Math.Abs(left + above - 2 * corner));
                return byLeft <= byAbove && byLeft <= byCorner ? left : byAbove <= byCorner ? above : corner;
            default:
                throw new InvalidDataException("Obraz PNG jest uszkodzony.");
        }
    }

    private static void WriteChunk(Stream file, string kind, byte[] data)
    {
        var chunk = new byte[data.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        Encoding.ASCII.GetBytes(kind, chunk.AsSpan(4));
        data.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(data.Length + 8), Crc32.Get(chunk.AsSpan(4, data.Length + 4)));
        file.Write(chunk);
    }
}
