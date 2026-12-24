using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta szkielety i klipy zapisane w formacie Granny 2.</summary>
// H5-Render: docs/pseudocode/granny.md, sekcja 4 (granny2.dll 5001D540, 5001CEB0).
internal sealed class GrannyReader
{
    private const int HeaderStart = 32;
    private const int SectionHeaderSize = 44;
    private const int MaxSectionSize = 256 << 20;
    private const int BoneSize = 0x9C;
    private const int BoneTrackSize = 0x40;
    private const int CurveSize = 0x14;

    private static readonly byte[] Magic = Convert.FromHexString("b867b0caf86db10f84728c7e5e19001e");

    // Dwie nowsze wersje mają szkielety i animacje w tych samych miejscach. Najstarsza, z podstawowej gry, nie ma trzech pól, więc następne leżą
    // bliżej: Oversampling animacji, Dimension ścieżki liczb i TransformLODErrors grupy. Tak opisuje to drzewo typów zapisane w samym pliku,
    // a gra według niego zamienia stary plik na nowy układ. H5-Render: docs/pseudocode/granny.md §4 (granny2.dll 5001F810, 5001AA70)
    private const uint OldTag = 0x80000010;

    // Jeden szkielet w grze zapisano wersją nowszą niż biblioteka gry. Według jego drzewa typów szkielet leży tam, gdzie w zwykłej wersji,
    // a inaczej zapisane są tylko krzywe ruchu.
    private const uint NewTag = 0x80000015;

    private readonly bool _isOld;
    private readonly bool _isNew;
    private readonly byte[][] _sections;
    private readonly Dictionary<Pointer, Pointer> _targets = [];
    private readonly Pointer _root;

    private readonly record struct Pointer(int Section, int Offset)
    {
        public static Pointer operator +(Pointer pointer, int bytes) => pointer with { Offset = pointer.Offset + bytes };
    }

    private GrannyReader(byte[] file)
    {
        if (!file.AsSpan().StartsWith(Magic))
            throw new InvalidDataException("To nie jest plik Granny 2.");
        int Header(int index) => I32(file, HeaderStart + index * 4);
        if (Header(0) != 6 || (uint)Header(9) is not (OldTag or 0x80000011 or 0x80000013 or NewTag))
            throw new InvalidDataException("Nieznana wersja pliku Granny.");
        _isOld = (uint)Header(9) == OldTag;
        _isNew = (uint)Header(9) == NewTag;

        var table = HeaderStart + Header(3);
        _sections = new byte[Header(4)][];
        _root = new(Header(7), Header(8));
        for (var i = 0; i < _sections.Length; i++)
        {
            var header = file.AsSpan(table + i * SectionHeaderSize, SectionHeaderSize);
            _sections[i] = Unpack(file, header);
            var (relocations, count) = (I32(header, 28), I32(header, 32));
            for (var k = 0; k < count; k++)
            {
                var entry = file.AsSpan(relocations + k * 12, 12);
                _targets[new(i, I32(entry, 0))] = new(I32(entry, 4), I32(entry, 8));
            }
        }
    }

    public static SkeletonContent ReadSkeleton(byte[] file)
    {
        var granny = new GrannyReader(file);
        // Gra bierze szkielet zawsze przez model (H08 004C34D0).
        if (granny.Items(granny._root + 0x3C).FirstOrDefault() is not { } model || granny.Follow(model + 4) is not { } skeleton)
            throw new InvalidDataException("Plik nie zawiera szkieletu.");
        var count = granny.Int(skeleton + 4);
        if (count == 0 || granny.Follow(skeleton + 8) is not { } bones)
            return new(granny.Text(skeleton), []);
        Bone[] list = [.. Enumerable.Range(0, count).Select(i => granny.ReadBone(bones + i * BoneSize))];
        if (list.Index().Any(bone => bone.Item.Parent < -1 || bone.Item.Parent >= bone.Index))
            throw new InvalidDataException("Kość wskazuje kość nadrzędną, której przed nią nie ma.");
        return new(granny.Text(skeleton), list);
    }

    public static ClipContent ReadClip(byte[] file)
    {
        var granny = new GrannyReader(file);
        if (granny.Items(granny._root + 0x4C).FirstOrDefault() is not { } clip)
            throw new InvalidDataException("Plik nie zawiera animacji.");
        if (granny._isNew)
            throw new InvalidDataException("Ruch jest zapisany w nowszej wersji Granny, której gra nie używa.");
        IReadOnlyList<BoneTrack> tracks = [];
        IReadOnlyList<NumberTrack> numbers = [];
        var markers = new List<ClipMarker>();
        // Znaczniki gra bierze z pierwszej listy pierwszej grupy (H08 00884BD0), a ruch też z pierwszej grupy.
        if (granny.Items(clip + (granny._isOld ? 0x0C : 0x10)).FirstOrDefault() is { } group)
        {
            tracks = granny.ReadList(group + 0x0C, BoneTrackSize, track =>
                new BoneTrack(granny.Text(track), granny.ReadCurve(track + 0x04, 3), granny.ReadCurve(track + 0x18, 4), granny.ReadCurve(track + 0x2C, 9)));
            var curve = granny._isOld ? 0x04 : 0x08;
            numbers = granny.ReadList(group + 0x04, curve + CurveSize, track => new NumberTrack(granny.Text(track), granny.ReadCurve(track + curve, 1)));
            var lists = group + (granny._isOld ? 0x14 : 0x1C);
            if (granny.Int(lists) > 0 && granny.Follow(lists + 4) is { } texts && granny.Follow(texts + 8) is { } entries)
                for (var i = 0; i < granny.Int(texts + 4); i++)
                    markers.Add(new(granny.Float(entries + i * 8), granny.Text(entries + i * 8 + 4)));
        }
        return new(granny.Text(clip), granny.Float(clip + 4), granny.Float(clip + 8), tracks, numbers, markers);
    }

    // H5-Render: docs/pseudocode/granny-sampling.md §1
    private Bone ReadBone(Pointer bone)
    {
        const int hasScale = 4;
        var rest = MemoryMarshal.Read<PositionAndRotation>(Bytes(bone + 0x0C, 28));
        var scale = (Int(bone + 8) & hasScale) != 0 ? BoneTransform.CreateScale(Floats(bone + 0x28, 9)) : Matrix4x4.Identity;
        return new(Text(bone), Int(bone + 4), new(rest.Position, rest.Rotation, scale), MemoryMarshal.Read<Matrix4x4>(Bytes(bone + 0x4C, 64)));
    }

    private MotionCurve ReadCurve(Pointer curve, int size)
    {
        var (degree, knots, points) = (Int(curve), Int(curve + 4), Int(curve + 12));
        if (degree is < 0 or > 3 || knots < 0 || points < 0 || points % size != 0 || (knots > 0 && points != knots * size))
            throw new InvalidDataException("Klip ma nieprawidłową krzywą ruchu.");
        return new(degree, Values(curve + 8, knots), Values(curve + 16, points));

        float[] Values(Pointer at, int count) => count == 0 ? []
            : Follow(at) is { } start ? Floats(start, count) : throw new InvalidDataException("W klipie brakuje punktów ruchu.");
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
    private IEnumerable<Pointer?> Items(Pointer list) => Follow(list + 4) is { } array
        ? Enumerable.Range(0, Int(list)).Select(i => Follow(array + i * 4))
        : [];

    /// <summary>Elementy tablicy zapisanej jako liczba i wskaźnik na elementy leżące jeden za drugim.</summary>
    private T[] ReadList<T>(Pointer list, int size, Func<Pointer, T> read) => Follow(list + 4) is { } start
        ? [.. Enumerable.Range(0, Int(list)).Select(i => read(start + i * size))]
        : [];

    private Pointer? Follow(Pointer at) => _targets.TryGetValue(at, out var target) ? target : null;

    private int Int(Pointer at) => I32(_sections[at.Section], at.Offset);

    private float Float(Pointer at) => BinaryPrimitives.ReadSingleLittleEndian(_sections[at.Section].AsSpan(at.Offset));

    private float[] Floats(Pointer at, int count) => MemoryMarshal.Cast<byte, float>(Bytes(at, count * 4)).ToArray();

    private ReadOnlySpan<byte> Bytes(Pointer at, int count) => _sections[at.Section].AsSpan(at.Offset, count);

    private string Text(Pointer at)
    {
        if (Follow(at) is not { } start)
            return "";
        var text = _sections[start.Section].AsSpan(start.Offset);
        var end = text.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? text : text[..end]);
    }

    private static int I32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt32LittleEndian(data[at..]);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct PositionAndRotation(Vector3 Position, Quaternion Rotation);
}
