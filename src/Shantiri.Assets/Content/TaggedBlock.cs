using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Shantiri.Assets.Content;

/// <summary>Blok pliku CStructureSaver: bloki w blokach, każdy z numerem i długością.</summary>
// H5-Render: docs/pseudocode/tlv.md, VA 00CB62D0 (nagłówek bloku), 00CB6370 (szukanie), 00CB6AE0 (koperta pliku).
internal readonly struct TaggedBlock(ReadOnlyMemory<byte> data)
{
    public ReadOnlySpan<byte> Data => data.Span;

    /// <summary>Blok z treścią całego pliku.</summary>
    public static TaggedBlock OpenFile(byte[] file)
    {
        var envelope = new TaggedBlock(file);
        // Bit 1 flag oznacza spakowaną treść. Pliki gry go nie mają, a badania nie sprawdziły takiego pliku.
        if (envelope.Find(3) is { Data: [var flags, ..] } && (flags & 2) != 0)
            throw new InvalidDataException("Tak spakowanego pliku program nie potrafi odczytać.");
        return envelope.Find(1) ?? throw new InvalidDataException("Plik nie ma treści.");
    }

    public TaggedBlock? Find(byte tag)
    {
        foreach (var block in FindAll(tag))
            return block;
        return null;
    }

    public IEnumerable<TaggedBlock> FindAll(byte tag) => ReadAll().Where(block => block.Tag == tag).Select(block => new TaggedBlock(block.Data));

    /// <summary>Wszystkie bloki po kolei.</summary>
    public IEnumerable<(byte Tag, ReadOnlyMemory<byte> Data)> ReadAll()
    {
        var rest = data;
        while (rest.Length >= 2)
        {
            var (tag, size, start) = ReadHeader(rest.Span);
            yield return (tag, rest.Slice(start, size));
            rest = rest[(start + size)..];
        }
    }

    /// <summary>Tablica liczb albo struktur bez wskaźników. Pusta, gdy bloku nie ma.</summary>
    // H5-Render: docs/pseudocode/geometry.md, "Kolekcje": liczba elementów (1) i surowe dane (2).
    public ReadOnlySpan<T> ReadVector<T>(byte tag) where T : unmanaged
    {
        if (Find(tag) is not { } vector || vector.Find(1) is not { } count)
            return [];
        var elements = BinaryPrimitives.ReadInt32LittleEndian(count.Data);
        if (elements == 0)
            return [];
        var data = MemoryMarshal.Cast<byte, T>(vector.Find(2) is { } block ? block.Data : []);
        return elements < 0 || elements > data.Length
            ? throw new InvalidDataException("Plik ma mniej danych, niż zapowiada.")
            : data[..elements];
    }

    private static (byte Tag, int Size, int Start) ReadHeader(ReadOnlySpan<byte> block)
    {
        var isLong = (block[1] & 1) != 0;
        var size = isLong ? BinaryPrimitives.ReadUInt32LittleEndian(block[1..]) : block[1];
        return (block[0], (int)(size >> 1), isLong ? 5 : 2);
    }
}
