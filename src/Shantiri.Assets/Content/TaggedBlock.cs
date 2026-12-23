using System.Buffers.Binary;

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

    public IEnumerable<TaggedBlock> FindAll(byte tag)
    {
        var rest = data;
        while (rest.Length >= 2)
        {
            var (found, size, start) = ReadHeader(rest.Span);
            if (found == tag)
                yield return new(rest.Slice(start, size));
            rest = rest[(start + size)..];
        }
    }

    // H5-Render: docs/pseudocode/geometry.md, "Kolekcje": wektor liczb to liczba elementów (1) i surowe dane (2).
    public int CountElements(byte tag, int elementSize)
    {
        if (Find(tag) is not { } vector || vector.Find(1) is not { } count)
            return 0;
        var elements = BinaryPrimitives.ReadInt32LittleEndian(count.Data);
        if (elements < 0 || elements > 0 && (vector.Find(2)?.Data.Length ?? 0) < (long)elements * elementSize)
            throw new InvalidDataException("Plik ma mniej danych, niż zapowiada.");
        return elements;
    }

    private static (byte Tag, int Size, int Start) ReadHeader(ReadOnlySpan<byte> block)
    {
        var isLong = (block[1] & 1) != 0;
        var size = isLong ? BinaryPrimitives.ReadUInt32LittleEndian(block[1..]) : block[1];
        return (block[0], (int)(size >> 1), isLong ? 5 : 2);
    }
}
