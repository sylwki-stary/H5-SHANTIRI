using System.Buffers.Binary;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta WAV w formatach, które są w plikach gry: bez kompresji, IMA ADPCM i MS ADPCM.</summary>
internal static class WaveReader
{
    private const int Pcm = 1, MsAdpcm = 2, ImaAdpcm = 0x11, Extensible = 0xFFFE;

    private static readonly int[] ImaSteps =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230,
        253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327,
        3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    ];

    private static readonly int[] ImaStepChanges = [-1, -1, -1, -1, 2, 4, 6, 8];
    private static readonly int[] MsDeltaFactors = [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];

    public static SoundContent Read(byte[] file)
    {
        if (file.Length < 12 || !file.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("To nie jest plik WAV.");
        ReadOnlySpan<byte> format = default, data = default;
        var length = int.MaxValue;
        for (var at = 12; at + 8 <= file.Length;)
        {
            var size = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            // Ostatni kawałek bywa krótszy, niż mówi nagłówek.
            var chunk = file.AsSpan(at + 8, (int)Math.Min(size, file.Length - at - 8));
            var name = file.AsSpan(at, 4);
            if (name.SequenceEqual("fmt "u8))
                format = chunk;
            else if (name.SequenceEqual("fact"u8) && chunk.Length >= 4)
                length = BinaryPrimitives.ReadInt32LittleEndian(chunk);
            else if (name.SequenceEqual("data"u8) && data.IsEmpty)
                data = chunk;
            at += 8 + chunk.Length + (chunk.Length & 1);
        }
        if (format.Length < 16)
            throw new InvalidDataException("Plik WAV nie ma opisu formatu.");

        var (kind, channels, rate, blockSize, bits) = (U16(format, 0), U16(format, 2), BinaryPrimitives.ReadInt32LittleEndian(format[4..]), U16(format, 12), U16(format, 14));
        if (kind == Extensible && format.Length >= 26)
            kind = U16(format, 24);
        if (channels is < 1 or > 8 || rate is < 1000 or > 384000)
            throw new InvalidDataException("Plik WAV ma nieprawidłowy opis formatu.");
        var (samples, title) = (kind, bits) switch
        {
            (Pcm, 8 or 16 or 24) => (ReadPcm(data, bits / 8), $"WAV, {bits} bitów"),
            (ImaAdpcm, 4) => (ReadIma(data, channels, blockSize), "WAV, IMA ADPCM"),
            (MsAdpcm, 4) => (ReadMs(data, channels, blockSize, format), "WAV, MS ADPCM"),
            _ => throw new InvalidDataException($"Program nie odtwarza plików WAV z kodekiem {kind} i {bits} bitami na próbkę."),
        };
        // Ostatni blok ADPCM jest dopełniony, a prawdziwą długość podaje osobny kawałek.
        var wanted = kind == Pcm || length <= 0 ? samples.Length : Math.Min(samples.Length, (long)length * channels);
        return new(channels, rate, samples[..(int)(wanted - wanted % channels)], title);
    }

    private static short[] ReadPcm(ReadOnlySpan<byte> data, int size)
    {
        var samples = new short[data.Length / size];
        for (var i = 0; i < samples.Length; i++)
            // Osiem bitów zapisuje się bez znaku, a z 24 liczą się dwa starsze bajty.
            samples[i] = size == 1 ? (short)(data[i] - 128 << 8) : BinaryPrimitives.ReadInt16LittleEndian(data[(i * size + size - 2)..]);
        return samples;
    }

    /// <summary>Każdy blok zaczyna się od pełnej próbki kanału, a dalej idą na zmianę po cztery bajty na kanał.</summary>
    private static short[] ReadIma(ReadOnlySpan<byte> data, int channels, int blockSize)
    {
        CheckBlock(blockSize, 4 * channels);
        var samples = new List<short>(data.Length * 2);
        for (; data.Length > 4 * channels; data = data[Math.Min(blockSize, data.Length)..])
        {
            var block = data[..Math.Min(blockSize, data.Length)];
            var groups = (block.Length - 4 * channels) / (4 * channels);
            var output = new short[(1 + groups * 8) * channels];
            for (var channel = 0; channel < channels; channel++)
            {
                int value = BinaryPrimitives.ReadInt16LittleEndian(block[(channel * 4)..]);
                var index = Math.Clamp((int)block[channel * 4 + 2], 0, ImaSteps.Length - 1);
                output[channel] = (short)value;
                for (var i = 0; i < groups * 8; i++)
                {
                    var packed = block[(channels + i / 8 * channels + channel) * 4 + i % 8 / 2];
                    var code = i % 2 == 0 ? packed & 15 : packed >> 4;
                    var step = ImaSteps[index];
                    var change = (step >> 3) + ((code & 4) != 0 ? step : 0) + ((code & 2) != 0 ? step >> 1 : 0) + ((code & 1) != 0 ? step >> 2 : 0);
                    value = Math.Clamp((code & 8) != 0 ? value - change : value + change, short.MinValue, short.MaxValue);
                    index = Math.Clamp(index + ImaStepChanges[code & 7], 0, ImaSteps.Length - 1);
                    output[(1 + i) * channels + channel] = (short)value;
                }
            }
            samples.AddRange(output);
        }
        return [.. samples];
    }

    /// <summary>Blok ma dla każdego kanału numer pary współczynników, krok i dwie pełne próbki, od późniejszej.</summary>
    private static short[] ReadMs(ReadOnlySpan<byte> data, int channels, int blockSize, ReadOnlySpan<byte> format)
    {
        var header = 7 * channels;
        CheckBlock(blockSize, header);
        var pairs = new (int First, int Second)[format.Length >= 22 ? Math.Min(U16(format, 20), (format.Length - 22) / 4) : 0];
        for (var i = 0; i < pairs.Length; i++)
            pairs[i] = (BinaryPrimitives.ReadInt16LittleEndian(format[(22 + i * 4)..]), BinaryPrimitives.ReadInt16LittleEndian(format[(24 + i * 4)..]));

        var samples = new List<short>(data.Length * 2);
        var state = new (int First, int Second, int Step, int Last, int Previous)[channels];
        for (; data.Length > header; data = data[Math.Min(blockSize, data.Length)..])
        {
            var block = data[..Math.Min(blockSize, data.Length)];
            for (var c = 0; c < channels; c++)
            {
                var pair = pairs[block[c]];
                state[c] = (pair.First, pair.Second, S16(block, channels + c * 2), S16(block, channels * 3 + c * 2), S16(block, channels * 5 + c * 2));
            }
            samples.AddRange(state.Select(item => (short)item.Previous));
            samples.AddRange(state.Select(item => (short)item.Last));
            for (var i = 0; i < (block.Length - header) * 2; i++)
            {
                var packed = block[header + i / 2];
                var code = i % 2 == 0 ? packed >> 4 : packed & 15;
                ref var item = ref state[i % channels];
                var value = (item.Last * item.First + item.Previous * item.Second) / 256 + (code >= 8 ? code - 16 : code) * item.Step;
                (item.Previous, item.Last) = (item.Last, Math.Clamp(value, short.MinValue, short.MaxValue));
                item.Step = Math.Clamp(item.Step * MsDeltaFactors[code] >> 8, 16, int.MaxValue / 768);
                samples.Add((short)item.Last);
            }
        }
        return [.. samples];
    }

    private static void CheckBlock(int size, int header)
    {
        if (size <= header)
            throw new InvalidDataException("Plik WAV ma nieprawidłowy rozmiar bloku.");
    }

    private static int U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);

    private static int S16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt16LittleEndian(data[at..]);
}
