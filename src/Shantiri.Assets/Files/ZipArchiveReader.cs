using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Shantiri.Assets.Files;

internal readonly record struct ZipEntry(string Name, uint DosTime, uint Size, uint LocalHeader, bool IsDirectory);

/// <summary>
/// Czyta archiwa gry tak jak silnik. Zwykły ZipArchive z .NET odrzuca data.pak, bo licznik plików w ZIP ma tylko 16 bitów.
/// </summary>
internal static class ZipArchiveReader
{
    private const int EndRecordSize = 22;
    private const int CentralHeaderSize = 0x2E;
    private const int LocalHeaderSize = 30;

    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);
    /// <summary>Kodowanie nazw w nowych archiwach. Gra porównuje nazwy z odwołaniami w stronie kodowej systemu.</summary>
    // H5-Render: docs/pseudocode/xdb.md, HrefToDBID, VA 00B9D3A0 i 00A491A0.
    public static readonly Encoding SystemAnsi = GetSystemAnsi();

    // H5-Render: docs/pseudocode/files.md, VA 0047BEA0 (katalog) i 0047C060 (nazwa).
    // Gra bierze ostatnie 22 bajty bez szukania komentarza, a wpisy czyta do końca katalogu, nie według licznika.
    /// <exception cref="InvalidDataException">Gra odrzuca całe takie archiwum.</exception>
    public static List<ZipEntry> ReadEntries(string path)
    {
        using var file = File.OpenHandle(path);
        var length = RandomAccess.GetLength(file);
        if (length < EndRecordSize)
            throw new InvalidDataException("plik jest za krótki na archiwum");

        var end = Read(file, length - EndRecordSize, EndRecordSize);
        var (size, offset) = (U32(end, 0x0C), U32(end, 0x10));
        if (offset + (long)size > length || size > int.MaxValue)
            throw new InvalidDataException("spis plików wychodzi poza archiwum");

        var directory = Read(file, offset, (int)size);
        var entries = new List<ZipEntry>();
        for (var at = 0; at < directory.Length;)
        {
            var header = directory.AsSpan(at);
            if (header.Length < CentralHeaderSize || U32(header, 0) != 0x02014B50 || U16(header, 0x0A) is not (0 or 8))
                throw new InvalidDataException("spis plików jest uszkodzony albo używa nieznanej kompresji");
            var nameLength = U16(header, 0x1C);
            var next = CentralHeaderSize + nameLength + U16(header, 0x1E) + U16(header, 0x20);
            if (next > header.Length)
                throw new InvalidDataException("spis plików jest ucięty");

            entries.Add(new(
                DecodeName(header.Slice(CentralHeaderSize, nameLength)),
                U32(header, 0x0C), U32(header, 0x18), U32(header, 0x2A), (U32(header, 0x26) & 0x10) != 0));
            at += next;
        }
        return entries;
    }

    // H5-Render: docs/pseudocode/files.md, VA 0047BC70 i 008C7CF0.
    // Metoda i rozmiary pochodzą z nagłówka lokalnego. Gra nie sprawdza CRC.
    public static MemoryStream Open(string path, long localHeader)
    {
        using var file = File.OpenHandle(path);
        var length = RandomAccess.GetLength(file);
        if (localHeader + LocalHeaderSize > length)
            throw new InvalidDataException("Położenie pliku wychodzi poza archiwum.");
        var header = Read(file, localHeader, LocalHeaderSize);
        var (packedSize, size) = (U32(header, 0x12), U32(header, 0x16));
        // H5-Render: docs/engine/02-files.md §2 (zera w archiwum pisanym strumieniowo)
        if ((U16(header, 0x06) & 8) != 0 && packedSize == 0 && size == 0)
            throw new InvalidDataException("Archiwum zapisano strumieniowo, więc przed plikiem nie ma jego rozmiaru. Gra otwiera taki plik jako pusty. Spakuj archiwum innym programem.");
        var start = localHeader + LocalHeaderSize + U16(header, 0x1A) + U16(header, 0x1C);
        if (start + packedSize > length || packedSize > int.MaxValue || size > int.MaxValue)
            throw new InvalidDataException("Dane pliku wychodzą poza archiwum.");

        var packed = Read(file, start, (int)packedSize);
        if (U16(header, 0x08) == 0)
            return new(packed, writable: false);

        // Jeden bajt więcej, żeby wykryć dane dłuższe niż zapowiada nagłówek.
        var content = new byte[size + 1L];
        using var inflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
        if (inflate.ReadAtLeast(content, content.Length, throwOnEndOfStream: false) != size)
            throw new InvalidDataException("Rozpakowany plik ma inny rozmiar, niż podaje archiwum.");
        return new(content, 0, (int)size, writable: false);
    }

    private static byte[] Read(Microsoft.Win32.SafeHandles.SafeFileHandle file, long offset, int count)
    {
        var bytes = new byte[count];
        for (var done = 0; done < count;)
        {
            var read = RandomAccess.Read(file, bytes.AsSpan(done), offset + done);
            if (read == 0)
                throw new EndOfStreamException("Archiwum zmieniło się w trakcie czytania.");
            done += read;
        }
        return bytes;
    }

    // Założenie: gra porównuje surowe bajty i nie podaje kodowania. Nazwy spoza ASCII mają tylko mapy i mody,
    // więc próbujemy UTF-8, a potem strony kodowej systemu.
    private static string DecodeName(ReadOnlySpan<byte> name)
    {
        try
        {
            return StrictUtf8.GetString(name);
        }
        catch (DecoderFallbackException)
        {
            return SystemAnsi.GetString(name);
        }
    }

    private static Encoding GetSystemAnsi()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(0);
    }

    private static ushort U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
}
