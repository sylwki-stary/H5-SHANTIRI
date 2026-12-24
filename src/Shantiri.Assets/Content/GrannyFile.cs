using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Shantiri.Assets.Files;

namespace Shantiri.Assets.Content;

/// <summary>Plik Granny 2 rozłożony na sekcje i wskaźniki między nimi. Co w nich leży, wie <see cref="GrannyReader"/>.</summary>
// H5-Render: docs/pseudocode/granny.md, sekcja 4 (granny2.dll 5001D540, 5001CEB0).
internal sealed class GrannyFile
{
    /// <summary>Zwykły znacznik wersji. Taki plik gra czyta wprost, bez zamiany układu.</summary>
    public const uint CurrentTag = 0x80000013;

    private const int HeaderStart = 32;
    private const int SectionHeaderSize = 44;
    private const int MaxSectionSize = 256 << 20;

    private static readonly byte[] Magic = Convert.FromHexString("b867b0caf86db10f84728c7e5e19001e");

    private readonly byte[] _header;
    private readonly byte[][] _sections;
    private readonly int[] _sizes; // Po dołożeniu danych tablica sekcji bywa dłuższa od jej treści.
    private readonly Dictionary<Pointer, Pointer> _targets = [];

    internal readonly record struct Pointer(int Section, int Offset)
    {
        public static Pointer operator +(Pointer pointer, int bytes) => pointer with { Offset = pointer.Offset + bytes };
    }

    public GrannyFile(byte[] file)
    {
        if (!file.AsSpan().StartsWith(Magic))
            throw new InvalidDataException("To nie jest plik Granny 2.");
        int Header(int index) => I32(file, HeaderStart + index * 4);
        if (Header(0) != 6)
            throw new InvalidDataException("Nieznana wersja pliku Granny.");
        Tag = (uint)Header(9);

        var table = HeaderStart + Header(3);
        _sections = new byte[Header(4)][];
        _sizes = new int[_sections.Length];
        _header = file[..(table + _sections.Length * SectionHeaderSize)];
        Root = new(Header(7), Header(8));
        for (var i = 0; i < _sections.Length; i++)
        {
            var header = file.AsSpan(table + i * SectionHeaderSize, SectionHeaderSize);
            _sections[i] = Unpack(file, header);
            _sizes[i] = _sections[i].Length;
            var (relocations, count) = (I32(header, 28), I32(header, 32));
            for (var k = 0; k < count; k++)
            {
                var entry = file.AsSpan(relocations + k * 12, 12);
                _targets[new(i, I32(entry, 0))] = new(I32(entry, 4), I32(entry, 8));
            }
        }
    }

    /// <summary>Znacznik układu pól.</summary>
    public uint Tag { get; }

    /// <summary>Główny obiekt pliku.</summary>
    public Pointer Root { get; }

    /// <summary>Plik z jedną sekcją, w której jest tylko główny obiekt wypełniony zerami.</summary>
    public static GrannyFile CreateEmpty()
    {
        const int rootSize = 0x5C, headerSize = 56, tagField = 9;
        var file = new byte[HeaderStart + headerSize + SectionHeaderSize + rootSize];
        Magic.CopyTo(file, 0);
        var start = file.Length - rootSize;
        Set(16, start);
        Set(HeaderStart, 6);
        Set(HeaderStart + 12, headerSize);
        Set(HeaderStart + 16, 1);
        // Opis typów czyta się tylko z plików o innym znaczniku, więc może być pusty. Zero oznacza jego koniec.
        Set(HeaderStart + 24, rootSize - 4);
        Set(HeaderStart + tagField * 4, unchecked((int)CurrentTag));
        var section = HeaderStart + headerSize;
        Set(section + 4, start);
        Set(section + 8, rootSize);
        Set(section + 12, rootSize);
        Set(section + 16, 4);
        return new(file);

        void Set(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
    }

    private static byte[] Unpack(byte[] file, ReadOnlySpan<byte> header)
    {
        var (compression, start, packed, size) = (I32(header, 0), I32(header, 4), I32(header, 8), I32(header, 12));
        if (size is < 0 or > MaxSectionSize)
            throw new InvalidDataException("Plik Granny ma zbyt dużą sekcję.");
        if (size == 0)
            return [];
        var data = file.AsSpan(start, packed);
        return compression switch
        {
            0 => data.ToArray(),
            2 => Oodle1.Unpack(data.ToArray(), [I32(header, 20), I32(header, 24), size]),
            _ => throw new InvalidDataException("Nieznana kompresja pliku Granny."),
        };
    }

    /// <summary>Elementy tablicy zapisanej jako liczba i wskaźnik na tablicę wskaźników.</summary>
    public IEnumerable<Pointer?> Items(Pointer list) => Follow(list + 4) is { } array
        ? Enumerable.Range(0, Int(list)).Select(i => Follow(array + i * 4))
        : [];

    /// <summary>Elementy tablicy zapisanej jako liczba i wskaźnik na elementy leżące jeden za drugim.</summary>
    public T[] ReadList<T>(Pointer list, int size, Func<Pointer, T> read) => Follow(list + 4) is { } start
        ? [.. Enumerable.Range(0, Int(list)).Select(i => read(start + i * size))]
        : [];

    public Pointer? Follow(Pointer at) => _targets.TryGetValue(at, out var target) ? target : null;

    public int Int(Pointer at) => I32(_sections[at.Section], at.Offset);

    public float Float(Pointer at) => BinaryPrimitives.ReadSingleLittleEndian(_sections[at.Section].AsSpan(at.Offset));

    public float[] Floats(Pointer at, int count) => MemoryMarshal.Cast<byte, float>(Bytes(at, count * 4)).ToArray();

    public ReadOnlySpan<byte> Bytes(Pointer at, int count) => _sections[at.Section].AsSpan(at.Offset, count);

    public string Text(Pointer at)
    {
        if (Follow(at) is not { } start)
            return "";
        var text = _sections[start.Section].AsSpan(start.Offset.._sizes[start.Section]);
        var end = text.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? text : text[..end]);
    }

    /// <summary>Dokłada dane na koniec sekcji.</summary>
    public Pointer Add(int section, ReadOnlySpan<byte> data)
    {
        var start = (_sizes[section] + 3) / 4 * 4;
        if (start + data.Length > _sections[section].Length)
            Array.Resize(ref _sections[section], Math.Max(start + data.Length, _sections[section].Length * 2));
        data.CopyTo(_sections[section].AsSpan(start));
        _sizes[section] = start + data.Length;
        return new(section, start);
    }

    public void Set(Pointer at, int value) => BinaryPrimitives.WriteInt32LittleEndian(_sections[at.Section].AsSpan(at.Offset), value);

    public void Set(Pointer at, float value) => BinaryPrimitives.WriteSingleLittleEndian(_sections[at.Section].AsSpan(at.Offset), value);

    /// <param name="target">Dokąd ma prowadzić wskaźnik albo null, gdy ma być pusty.</param>
    public void Point(Pointer at, Pointer? target)
    {
        Set(at, 0);
        if (target is { } place)
            _targets[at] = place;
        else
            _targets.Remove(at);
    }

    /// <summary>Cały plik, z sekcjami bez kompresji. Biblioteka gry przyjmuje obie postacie.</summary>
    // Suma kontrolna obejmuje wszystko od tablicy sekcji. H5-Render: research/reports/RN-06D.md
    public byte[] Write()
    {
        using var file = new MemoryStream();
        var header = (byte[])_header.Clone();
        var table = HeaderStart + I32(header, HeaderStart + 12);
        file.Write(header);
        Span<byte> entry = stackalloc byte[12];
        for (var i = 0; i < _sections.Length; i++)
        {
            var relocations = _targets.Where(entry => entry.Key.Section == i).OrderBy(entry => entry.Key.Offset).ToArray();
            var size = (_sizes[i] + 3) / 4 * 4;
            var start = (int)file.Length;
            file.Write(_sections[i].AsSpan(0, _sizes[i]));
            file.Write(new byte[size - _sizes[i]]);
            // Kompresja, początek, rozmiar w pliku i w pamięci, wyrównanie, dwie granice liczb 16- i 8-bitowych, relokacje.
            Set(i, 0, 0);
            Set(i, 1, start);
            Set(i, 2, size);
            Set(i, 3, size);
            Set(i, 5, size);
            Set(i, 6, size);
            Set(i, 7, (int)file.Length);
            Set(i, 8, relocations.Length);
            foreach (var (from, to) in relocations)
            {
                BinaryPrimitives.WriteInt32LittleEndian(entry, from.Offset);
                BinaryPrimitives.WriteInt32LittleEndian(entry[4..], to.Section);
                BinaryPrimitives.WriteInt32LittleEndian(entry[8..], to.Offset);
                file.Write(entry);
            }
        }
        var result = file.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(HeaderStart + 4), result.Length);
        header.CopyTo(result, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(HeaderStart + 8), Crc32.Get(result.AsSpan(table)));
        return result;

        void Set(int section, int field, int value) => BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(table + section * SectionHeaderSize + field * 4), value);
    }

    private static int I32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt32LittleEndian(data[at..]);
}
