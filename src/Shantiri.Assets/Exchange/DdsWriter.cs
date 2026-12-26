using System.Buffers.Binary;
using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

internal enum DdsFormat
{
    Dxt1,
    Dxt3,
    Dxt5,
    Argb4444,
    Rgb565,
    Argb1555,
    Argb8888,
}

/// <summary>Zapisuje teksturę DDS w formacie, który zna gra, razem z mniejszymi poziomami.</summary>
// Formaty: H5-Render: docs/engine/09c-textures-detail.md, VA 00A9CDC0.
internal static class DdsWriter
{
    private const int HeaderSize = 128;

    /// <summary>Format pliku z gry, w którym da się zapisać nowy obraz. DXT2 i DXT4 przechodzą na DXT3 i DXT5, bo układ bloków mają ten sam.</summary>
    public static DdsFormat FindFormat(byte[] file)
    {
        var (flags, code, bits, green) = (U32(file, 80), U32(file, 84), U32(file, 88), U32(file, 96));
        return (flags & 4) != 0 ? code switch { 0x31545844 => DdsFormat.Dxt1, 0x32545844 or 0x33545844 => DdsFormat.Dxt3, _ => DdsFormat.Dxt5 }
            : bits == 32 ? DdsFormat.Argb8888 : green switch { 0xF0 => DdsFormat.Argb4444, 0x7E0 => DdsFormat.Rgb565, _ => DdsFormat.Argb1555 };
    }

    /// <summary>Najmniejszy format, w którym zmieści się przezroczystość obrazu.</summary>
    public static DdsFormat ChooseFormat(TextureImage image)
    {
        for (var i = 3; i < image.Pixels.Length; i += 4)
            if (image.Pixels[i] != 255)
                return DdsFormat.Dxt5;
        return DdsFormat.Dxt1;
    }

    public static byte[] Write(TextureImage image, DdsFormat format)
    {
        // DXT1 ma tylko pełną przezroczystość albo żadną.
        var levels = CreateLevels(image);
        using var file = new MemoryStream();
        file.Write(CreateHeader(image, format, levels.Count));
        var data = new byte[levels.Count][];
        Parallel.For(0, levels.Count, i => data[i] = Encode(levels[i], format));
        foreach (var level in data)
            file.Write(level);
        return file.ToArray();
    }

    /// <summary>Obraz i coraz mniejsze kopie, aż do jednego piksela.</summary>
    public static List<TextureImage> CreateLevels(TextureImage image)
    {
        var levels = new List<TextureImage> { image };
        while (levels[^1] is { } last && (last.Width > 1 || last.Height > 1))
            levels.Add(Halve(last));
        return levels;
    }

    /// <summary>Ten sam plik z innym obrazem tej samej wielkości. Nagłówek, format i liczba poziomów zostają, więc opis tekstury nadal pasuje.</summary>
    public static byte[] Replace(byte[] old, TextureImage image)
    {
        if (image.Height != U32(old, 12) || image.Width != U32(old, 16))
            throw new ArgumentException("Nowy obraz ma inną wielkość niż zastępowany.", nameof(image));
        var format = FindFormat(old);
        using var file = new MemoryStream();
        var header = old[..HeaderSize];
        if (format is DdsFormat.Dxt3 or DdsFormat.Dxt5) // DXT2 i DXT4 zmieniają nazwę.
            CreateHeader(image, format, 1).AsSpan(84, 4).CopyTo(header.AsSpan(84));
        file.Write(header);
        for (var left = Math.Max(1, U32(old, 28)); left > 0; left--)
        {
            file.Write(Encode(image, format));
            if (image is { Width: 1, Height: 1 })
                break;
            image = Halve(image);
        }
        return file.ToArray();
    }

    private static byte[] CreateHeader(TextureImage image, DdsFormat format, int levels)
    {
        var header = new byte[HeaderSize];
        var isPacked = format <= DdsFormat.Dxt5;
        var bits = format == DdsFormat.Argb8888 ? 32 : 16;
        var size = isPacked ? (image.Width + 3) / 4 * ((image.Height + 3) / 4) * (format == DdsFormat.Dxt1 ? 8 : 16) : image.Width * bits / 8;
        const uint caps = 1, height = 2, width = 4, pitch = 8, pixelFormat = 0x1000, mipCount = 0x20000, linearSize = 0x80000;
        Set(0, 0x20534444); // "DDS "
        Set(4, 124);
        Set(8, caps | height | width | pixelFormat | mipCount | (isPacked ? linearSize : pitch));
        Set(12, (uint)image.Height);
        Set(16, (uint)image.Width);
        Set(20, (uint)size);
        Set(28, (uint)levels);
        Set(76, 32);
        const uint hasAlpha = 1, hasCode = 4, isRgb = 0x40;
        if (isPacked)
        {
            Set(80, hasCode);
            Set(84, format switch { DdsFormat.Dxt1 => 0x31545844, DdsFormat.Dxt3 => 0x33545844, _ => 0x35545844u });
        }
        else
        {
            var (red, green, blue, alpha) = format switch
            {
                DdsFormat.Argb4444 => (0xF00u, 0xF0u, 0xFu, 0xF000u),
                DdsFormat.Rgb565 => (0xF800u, 0x7E0u, 0x1Fu, 0u),
                DdsFormat.Argb1555 => (0x7C00u, 0x3E0u, 0x1Fu, 0x8000u),
                _ => (0xFF0000u, 0xFF00u, 0xFFu, 0xFF000000u),
            };
            Set(80, isRgb | (alpha != 0 ? hasAlpha : 0));
            Set(88, (uint)bits);
            Set(92, red);
            Set(96, green);
            Set(100, blue);
            Set(104, alpha);
        }
        Set(108, 0x401008); // Tekstura z mniejszymi poziomami.
        return header;

        void Set(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(at), value);
    }

    /// <summary>Obraz o boku będącym potęgą dwójki. Większy zmniejsza, mniejszy powiększa, zawsze do najbliższego rozmiaru.</summary>
    // Gra liczy poziomy z logarytmu boku. H5-Render: docs/engine/09-materials.md, VA 00A9D010
    public static TextureImage FitSize(TextureImage image)
    {
        const int maxSide = 4096;
        var (width, height) = (Round(image.Width), Round(image.Height));
        if (width == image.Width && height == image.Height)
            return image;
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                Average(image, x * (double)image.Width / width, (x + 1) * (double)image.Width / width, y * (double)image.Height / height, (y + 1) * (double)image.Height / height)
                    .CopyTo(result.AsSpan((y * width + x) * 4));
        return new(width, height, result);

        static int Round(int side) => Math.Clamp(1 << (int)Math.Round(Math.Log2(side)), 4, maxSide);
    }

    private static TextureImage Halve(TextureImage image)
    {
        var (width, height) = (Math.Max(1, image.Width / 2), Math.Max(1, image.Height / 2));
        var (stepX, stepY) = (image.Width / width, image.Height / height);
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                Average(image, x * stepX, (x + 1) * stepX, y * stepY, (y + 1) * stepY).CopyTo(result.AsSpan((y * width + x) * 4));
        return new(width, height, result);
    }

    // Kolor pikseli przezroczystych nie liczy się do średniej, bo inaczej na brzegu wycięcia pojawia się obwódka.
    private static byte[] Average(TextureImage image, double left, double right, double top, double bottom)
    {
        Span<double> sum = stackalloc double[4];
        Span<double> plain = stackalloc double[3];
        var (area, covered) = (0d, 0d);
        for (var y = (int)top; y < Math.Min(image.Height, Math.Ceiling(bottom)); y++)
            for (var x = (int)left; x < Math.Min(image.Width, Math.Ceiling(right)); x++)
            {
                var part = (Math.Min(right, x + 1) - Math.Max(left, x)) * (Math.Min(bottom, y + 1) - Math.Max(top, y));
                var pixel = image.Pixels.AsSpan((y * image.Width + x) * 4, 4);
                var alpha = part * pixel[3] / 255;
                for (var i = 0; i < 3; i++)
                    (sum[i], plain[i]) = (sum[i] + alpha * pixel[i], plain[i] + part * pixel[i]);
                (sum[3], area, covered) = (sum[3] + part * pixel[3], area + part, covered + alpha);
            }
        return [Channel(sum[0], plain[0]), Channel(sum[1], plain[1]), Channel(sum[2], plain[2]), (byte)Math.Round(sum[3] / area)];

        byte Channel(double weighted, double all) => (byte)Math.Clamp(Math.Round(covered > 1e-6 ? weighted / covered : all / area), 0, 255);
    }

    private static byte[] Encode(TextureImage image, DdsFormat format)
    {
        if (format > DdsFormat.Dxt5)
            return EncodePixels(image, format);
        var blockSize = format == DdsFormat.Dxt1 ? 8 : 16;
        var (columns, rows) = ((image.Width + 3) / 4, (image.Height + 3) / 4);
        var result = new byte[columns * rows * blockSize];
        Parallel.For(0, rows, row =>
        {
            Span<byte> pixels = stackalloc byte[64];
            for (var column = 0; column < columns; column++)
            {
                for (var i = 0; i < 16; i++)
                {
                    var (x, y) = (Math.Min(image.Width - 1, column * 4 + i % 4), Math.Min(image.Height - 1, row * 4 + i / 4));
                    image.Pixels.AsSpan((y * image.Width + x) * 4, 4).CopyTo(pixels[(i * 4)..]);
                }
                var block = result.AsSpan((row * columns + column) * blockSize, blockSize);
                if (format == DdsFormat.Dxt3)
                    WritePlainAlpha(block, pixels);
                else if (format == DdsFormat.Dxt5)
                    WriteAlpha(block, pixels);
                WriteColors(block[^8..], pixels, canBeTransparent: format == DdsFormat.Dxt1);
            }
        });
        return result;
    }

    private static byte[] EncodePixels(TextureImage image, DdsFormat format)
    {
        if (format == DdsFormat.Argb8888)
            return image.Pixels;
        var result = new byte[image.Width * image.Height * 2];
        for (var i = 0; i < result.Length / 2; i++)
        {
            var (blue, green, red, alpha) = (image.Pixels[i * 4], image.Pixels[i * 4 + 1], image.Pixels[i * 4 + 2], image.Pixels[i * 4 + 3]);
            var value = format switch
            {
                DdsFormat.Argb4444 => Scale(alpha, 15) << 12 | Scale(red, 15) << 8 | Scale(green, 15) << 4 | Scale(blue, 15),
                DdsFormat.Rgb565 => Scale(red, 31) << 11 | Scale(green, 63) << 5 | Scale(blue, 31),
                _ => Scale(alpha, 1) << 15 | Scale(red, 31) << 10 | Scale(green, 31) << 5 | Scale(blue, 31),
            };
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(i * 2), (ushort)value);
        }
        return result;
    }

    private static int Scale(int value, int max) => (value * max + 127) / 255;

    private static void WritePlainAlpha(Span<byte> block, ReadOnlySpan<byte> pixels)
    {
        for (var i = 0; i < 8; i++)
            block[i] = (byte)(Scale(pixels[i * 8 + 3], 15) | Scale(pixels[i * 8 + 7], 15) << 4);
    }

    private static void WriteAlpha(Span<byte> block, ReadOnlySpan<byte> pixels)
    {
        int min = 255, max = 0;
        for (var i = 3; i < 64; i += 4)
            (min, max) = (Math.Min(min, pixels[i]), Math.Max(max, pixels[i]));
        // Osiem stopni od największej wartości do najmniejszej. Skrajne kody to 0 i 1, a pośrednie idą od 2 do 7.
        (block[0], block[1]) = ((byte)max, (byte)min);
        var codes = 0UL;
        for (var i = 0; i < 16 && max > min; i++)
        {
            var step = (int)Math.Round((max - pixels[i * 4 + 3]) * 7d / (max - min));
            codes |= (ulong)(step == 0 ? 0 : step == 7 ? 1 : step + 1) << i * 3;
        }
        for (var i = 0; i < 6; i++)
            block[2 + i] = (byte)(codes >> i * 8);
    }

    /// <summary>Dwa kolory z ich odcieniami pośrednimi, dobrane tak, żeby suma błędów w bloku była jak najmniejsza.</summary>
    private static void WriteColors(Span<byte> block, ReadOnlySpan<byte> pixels, bool canBeTransparent)
    {
        Span<Vector3> colors = stackalloc Vector3[16];
        var (count, hidden) = (0, 0);
        for (var i = 0; i < 16; i++)
            if (canBeTransparent && pixels[i * 4 + 3] < 128)
                hidden |= 1 << i;
            else
                colors[count++] = new(pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4]);
        if (count == 0)
        {
            // Pierwszy kolor nie większy od drugiego oznacza blok z przezroczystością, a kod 3 piksel przezroczysty.
            BinaryPrimitives.WriteUInt64LittleEndian(block, 0xFFFFFFFF_00000000);
            return;
        }
        var visible = colors[..count];
        var steps = hidden == 0 ? 3 : 2;
        var (a, b) = FindEnds(visible);
        var (best, bestError) = ((A: 0, B: 0), float.MaxValue);
        const int rounds = 4;
        for (var round = 0; round < rounds; round++)
        {
            var packed = (A: Pack(a), B: Pack(b));
            if (GetError(visible, packed, steps) is var error && error < bestError)
                (best, bestError) = (packed, error);
            else if (round > 0)
                break;
            if (!Refine(visible, packed, steps, ref a, ref b))
                break;
        }

        // Kolejność kolorów wybiera rodzaj bloku.
        var (first, second) = hidden == 0 ? (Math.Max(best.A, best.B), Math.Min(best.A, best.B)) : (Math.Min(best.A, best.B), Math.Max(best.A, best.B));
        Span<Vector3> palette = stackalloc Vector3[4];
        var size = FillPalette(palette, first, second, steps);
        var codes = 0u;
        for (var i = 0; i < 16; i++)
        {
            var color = new Vector3(pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4]);
            codes |= ((hidden >> i & 1) != 0 ? 3u : first == second ? 0 : (uint)FindNearest(palette[..size], color)) << i * 2;
        }
        BinaryPrimitives.WriteUInt16LittleEndian(block, (ushort)first);
        BinaryPrimitives.WriteUInt16LittleEndian(block[2..], (ushort)second);
        BinaryPrimitives.WriteUInt32LittleEndian(block[4..], codes);
    }

    /// <summary>Skrajne kolory wzdłuż kierunku, w którym kolory bloku różnią się najbardziej.</summary>
    private static (Vector3, Vector3) FindEnds(ReadOnlySpan<Vector3> colors)
    {
        var mean = Vector3.Zero;
        foreach (var color in colors)
            mean += color / colors.Length;
        // Początkiem jest kolor najdalszy od średniej. Stały kierunek mógłby być prostopadły do szukanego i zgubić cały odcień.
        var axis = Vector3.Zero;
        foreach (var color in colors)
            if ((color - mean).LengthSquared() > axis.LengthSquared())
                axis = color - mean;
        if (axis.LengthSquared() < 1e-6f)
            return (mean, mean);
        for (var round = 0; round < 8; round++)
        {
            var next = Vector3.Zero;
            foreach (var color in colors)
                next += (color - mean) * Vector3.Dot(color - mean, axis);
            if (next.LengthSquared() < 1e-6f)
                break;
            axis = Vector3.Normalize(next);
        }
        axis = Vector3.Normalize(axis);
        var (min, max) = (float.MaxValue, float.MinValue);
        foreach (var color in colors)
            (min, max) = (Math.Min(min, Vector3.Dot(color - mean, axis)), Math.Max(max, Vector3.Dot(color - mean, axis)));
        return (mean + axis * max, mean + axis * min);
    }

    /// <summary>Najlepsze końce dla dotychczasowego podziału pikseli, metodą najmniejszych kwadratów.</summary>
    private static bool Refine(ReadOnlySpan<Vector3> colors, (int A, int B) ends, int steps, ref Vector3 a, ref Vector3 b)
    {
        Span<Vector3> palette = stackalloc Vector3[4];
        var size = FillPalette(palette, ends.A, ends.B, steps);
        var (aa, ab, bb, sumA, sumB) = (0f, 0f, 0f, Vector3.Zero, Vector3.Zero);
        foreach (var color in colors)
        {
            var code = FindNearest(palette[..size], color);
            var part = code switch { 0 => 1f, 1 => 0, _ => steps == 2 ? 0.5f : code == 2 ? 2 / 3f : 1 / 3f };
            (aa, ab, bb) = (aa + part * part, ab + part * (1 - part), bb + (1 - part) * (1 - part));
            (sumA, sumB) = (sumA + color * part, sumB + color * (1 - part));
        }
        var determinant = aa * bb - ab * ab;
        if (Math.Abs(determinant) < 1e-6f)
            return false;
        (a, b) = ((sumA * bb - sumB * ab) / determinant, (sumB * aa - sumA * ab) / determinant);
        return true;
    }

    private static float GetError(ReadOnlySpan<Vector3> colors, (int A, int B) ends, int steps)
    {
        Span<Vector3> palette = stackalloc Vector3[4];
        var size = FillPalette(palette, ends.A, ends.B, steps);
        var error = 0f;
        foreach (var color in colors)
            error += Vector3.DistanceSquared(color, palette[FindNearest(palette[..size], color)]);
        return error;
    }

    private static int FillPalette(Span<Vector3> palette, int a, int b, int steps)
    {
        (palette[0], palette[1]) = (Unpack(a), Unpack(b));
        if (steps == 2)
        {
            palette[2] = (palette[0] + palette[1]) / 2;
            return 3;
        }
        (palette[2], palette[3]) = ((palette[0] * 2 + palette[1]) / 3, (palette[0] + palette[1] * 2) / 3);
        return 4;
    }

    private static int FindNearest(ReadOnlySpan<Vector3> palette, Vector3 color)
    {
        var (best, bestDistance) = (0, float.MaxValue);
        for (var i = 0; i < palette.Length; i++)
            if (Vector3.DistanceSquared(palette[i], color) is var distance && distance < bestDistance)
                (best, bestDistance) = (i, distance);
        return best;
    }

    private static int Pack(Vector3 color)
    {
        color = Vector3.Clamp(color, Vector3.Zero, new(255));
        return (int)MathF.Round(color.X * 31 / 255) << 11 | (int)MathF.Round(color.Y * 63 / 255) << 5 | (int)MathF.Round(color.Z * 31 / 255);
    }

    private static Vector3 Unpack(int color) => new((color >> 11) * 255 / 31, (color >> 5 & 63) * 255 / 63, (color & 31) * 255 / 31);

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
}
