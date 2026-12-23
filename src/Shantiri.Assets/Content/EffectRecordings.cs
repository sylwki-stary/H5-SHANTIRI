using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta nagrania cząsteczek z bin/Effects i świateł z bin/Lights.</summary>
// H5-Render: docs/pseudocode/effects.md §6
internal static class EffectRecordings
{
    // Nagłówek nie ma znaczników: rozmiar, czas trwania, klatki na sekundę, liczba cząsteczek, a dalej opisy cząsteczek po kolei.
    // H5-Render: docs/pseudocode/effects.md §6, VA 00B67F60
    public static ParticleRecording ReadParticles(byte[] file)
    {
        const int sizeField = 4, header = 16;
        var data = file.AsSpan(sizeField); // Od tego miejsca liczą się położenia kluczy.
        if (BinaryPrimitives.ReadUInt32LittleEndian(file) != data.Length)
            throw new InvalidDataException("Plik cząsteczek ma inny rozmiar, niż zapowiada.");
        var count = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(12));
        var tracks = new List<ParticleTrack>();
        foreach (var info in MemoryMarshal.Cast<byte, ParticleInfo>(file.AsSpan(header))[..count])
            tracks.Add(new(info.Birth, info.Death,
                Convert(Keys<VectorKey>(data, info.Position), key => (key.Frame, key.Value)),
                Convert(Keys<NumberKey>(data, info.Rotation), key => (key.Frame, key.Value)),
                Convert(Keys<PairKey>(data, info.Size), key => (key.Frame, key.Value)),
                Convert(Keys<ColorKey>(data, info.Color), key => (key.Frame, key.Value)),
                Convert(Keys<PictureKey>(data, info.Picture), key => (key.Frame, key.Value))));
        return new(BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(4)), BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(8)), tracks);

        static ReadOnlySpan<T> Keys<T>(ReadOnlySpan<byte> data, KeyList list) where T : unmanaged =>
            MemoryMarshal.Cast<byte, T>(data[list.Offset..])[..list.Count];
    }

    // H5-Render: docs/pseudocode/effects.md §4 i §6, VA 00CADA00. Położenia zapisano z inną osią pionową niż w cząsteczkach: (x, y, z) to w grze (x, -z, y).
    public static LightRecording ReadLight(byte[] file)
    {
        var content = TaggedBlock.OpenFile(file);
        return new(Number(1), Number(2), Number(3),
            Convert(Keys<VectorKey>(4), key => (key.Frame, new Vector3(key.Value.X, -key.Value.Z, key.Value.Y))),
            Convert(Keys<VectorKey>(5), key => (key.Frame, key.Value)),
            Convert(Keys<NumberKey>(6), key => (key.Frame, key.Value)));

        // Klucze są o jeden blok głębiej niż zwykłe tablice.
        ReadOnlySpan<T> Keys<T>(byte tag) where T : unmanaged => content.Find(tag) is { } track ? track.ReadVector<T>(2) : [];
        float Number(byte tag) => content.Find(tag) is { } block ? BinaryPrimitives.ReadSingleLittleEndian(block.Data) : 0;
    }

    private static KeyTrack<TValue> Convert<TKey, TValue>(ReadOnlySpan<TKey> keys, Func<TKey, (short Frame, TValue Value)> split)
    {
        if (keys.IsEmpty)
            throw new InvalidDataException("Nagranie efektu nie ma potrzebnych danych.");
        var (frames, values) = (new short[keys.Length], new TValue[keys.Length]);
        for (var i = 0; i < keys.Length; i++)
            (frames[i], values[i]) = split(keys[i]);
        return new(frames, values);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct ParticleInfo(short Birth, short Death, KeyList Position, KeyList Rotation, KeyList Size, KeyList Color, KeyList Picture);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct KeyList(ushort Count, int Offset);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct VectorKey(short Frame, Vector3 Value);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct NumberKey(short Frame, float Value);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct PairKey(short Frame, Vector2 Value);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct ColorKey(short Frame, uint Value);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct PictureKey(short Frame, ushort Value);
}
