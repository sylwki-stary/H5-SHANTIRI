using System.Numerics;
using System.Runtime.InteropServices;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta szkielety i klipy zapisane w formacie Granny 2.</summary>
// H5-Render: docs/pseudocode/granny.md, sekcje 4 i 6
internal sealed class GrannyReader
{
    public const int BoneSize = 0x9C;
    public const int BoneTrackSize = 0x40;
    public const int CurveSize = 0x14;

    // Dwie nowsze wersje mają szkielety i animacje w tych samych miejscach. Najstarsza, z podstawowej gry, nie ma trzech pól, więc następne leżą
    // bliżej: Oversampling animacji, Dimension ścieżki liczb i TransformLODErrors grupy. Tak opisuje to drzewo typów zapisane w samym pliku,
    // a gra według niego zamienia stary plik na nowy układ. H5-Render: docs/pseudocode/granny.md §4 (granny2.dll 5001F810, 5001AA70)
    public const uint OldTag = 0x80000010;

    // Jeden szkielet w grze zapisano wersją nowszą niż biblioteka gry. Według jego drzewa typów szkielet leży tam, gdzie w zwykłej wersji,
    // a inaczej zapisane są tylko krzywe ruchu.
    private const uint NewTag = 0x80000015;

    private readonly bool _isOld;
    private readonly bool _isNew;
    private readonly GrannyFile _file;

    private GrannyReader(byte[] file)
    {
        _file = new(file);
        if (_file.Tag is not (OldTag or 0x80000011 or GrannyFile.CurrentTag or NewTag))
            throw new InvalidDataException("Nieznana wersja pliku Granny.");
        _isOld = _file.Tag == OldTag;
        _isNew = _file.Tag == NewTag;
    }

    public static SkeletonContent ReadSkeleton(byte[] file)
    {
        var reader = new GrannyReader(file);
        var granny = reader._file;
        // Gra bierze szkielet zawsze przez model (H08 004C34D0).
        if (granny.Items(granny.Root + 0x3C).FirstOrDefault() is not { } model || granny.Follow(model + 4) is not { } skeleton)
            throw new InvalidDataException("Plik nie zawiera szkieletu.");
        var count = granny.Int(skeleton + 4);
        if (count == 0 || granny.Follow(skeleton + 8) is not { } bones)
            return new(granny.Text(skeleton), []);
        Bone[] list = [.. Enumerable.Range(0, count).Select(i => reader.ReadBone(bones + i * BoneSize))];
        if (list.Index().Any(bone => bone.Item.Parent < -1 || bone.Item.Parent >= bone.Index))
            throw new InvalidDataException("Kość wskazuje kość nadrzędną, której przed nią nie ma.");
        return new(granny.Text(skeleton), list);
    }

    public static ClipContent ReadClip(byte[] file)
    {
        var reader = new GrannyReader(file);
        var granny = reader._file;
        if (granny.Items(granny.Root + 0x4C).FirstOrDefault() is not { } clip)
            throw new InvalidDataException("Plik nie zawiera animacji.");
        if (reader._isNew)
            throw new InvalidDataException("Ruch jest zapisany w nowszej wersji Granny, której gra nie używa.");
        IReadOnlyList<BoneTrack> tracks = [];
        IReadOnlyList<NumberTrack> numbers = [];
        var markers = new List<ClipMarker>();
        // Znaczniki gra bierze z pierwszej listy pierwszej grupy (H08 00884BD0), a ruch też z pierwszej grupy.
        if (granny.Items(clip + (reader._isOld ? 0x0C : 0x10)).FirstOrDefault() is { } group)
        {
            tracks = granny.ReadList(group + 0x0C, BoneTrackSize, track =>
                new BoneTrack(granny.Text(track), reader.ReadCurve(track + 0x04, 3), reader.ReadCurve(track + 0x18, 4), reader.ReadCurve(track + 0x2C, 9)));
            var curve = reader._isOld ? 0x04 : 0x08;
            numbers = granny.ReadList(group + 0x04, curve + CurveSize, track => new NumberTrack(granny.Text(track), reader.ReadCurve(track + curve, 1)));
            var lists = group + (reader._isOld ? 0x14 : 0x1C);
            if (granny.Int(lists) > 0 && granny.Follow(lists + 4) is { } texts && granny.Follow(texts + 8) is { } entries)
                for (var i = 0; i < granny.Int(texts + 4); i++)
                    markers.Add(new(granny.Float(entries + i * 8), granny.Text(entries + i * 8 + 4)));
        }
        return new(granny.Text(clip), granny.Float(clip + 4), granny.Float(clip + 8), tracks, numbers, markers);
    }

    // H5-Render: docs/pseudocode/granny-sampling.md §1
    private Bone ReadBone(GrannyFile.Pointer bone)
    {
        const int hasScale = 4;
        var rest = MemoryMarshal.Read<PositionAndRotation>(_file.Bytes(bone + 0x0C, 28));
        var scale = (_file.Int(bone + 8) & hasScale) != 0 ? BoneTransform.CreateScale(_file.Floats(bone + 0x28, 9)) : Matrix4x4.Identity;
        return new(_file.Text(bone), _file.Int(bone + 4), new(rest.Position, rest.Rotation, scale), MemoryMarshal.Read<Matrix4x4>(_file.Bytes(bone + 0x4C, 64)));
    }

    private MotionCurve ReadCurve(GrannyFile.Pointer curve, int size)
    {
        var (degree, knots, points) = (_file.Int(curve), _file.Int(curve + 4), _file.Int(curve + 12));
        if (degree is < 0 or > 3 || knots < 0 || points < 0 || points % size != 0 || (knots > 0 && points != knots * size))
            throw new InvalidDataException("Klip ma nieprawidłową krzywą ruchu.");
        return new(degree, Values(curve + 8, knots), Values(curve + 16, points));

        float[] Values(GrannyFile.Pointer at, int count) => count == 0 ? []
            : _file.Follow(at) is { } start ? _file.Floats(start, count) : throw new InvalidDataException("W klipie brakuje punktów ruchu.");
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct PositionAndRotation(Vector3 Position, Quaternion Rotation);
}
