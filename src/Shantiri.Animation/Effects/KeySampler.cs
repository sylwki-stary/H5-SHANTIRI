using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Animation.Effects;

/// <summary>Wartości nagrania efektu między klatkami.</summary>
// H5-Render: docs/engine/13a-effect-functions.md §3, VA 00BF5FC0, 00BF60E0, 00BF61D0, 00BF5E30, 00BF5F30
internal static class KeySampler
{
    // Cząsteczki po ostatnim kluczu stoją w miejscu, a światła idą dalej w tym samym kierunku.
    public static Vector3 Read(KeyTrack<Vector3> track, float frame, bool clamps = true)
    {
        var (low, high, part) = FindKeys(track.Frames, frame, clamps);
        return track.Values[low] * (1 - part) + track.Values[high] * part;
    }

    public static Vector2 Read(KeyTrack<Vector2> track, float frame)
    {
        var (low, high, part) = FindKeys(track.Frames, frame, clamps: true);
        return track.Values[low] * (1 - part) + track.Values[high] * part;
    }

    public static float Read(KeyTrack<float> track, float frame, bool clamps = true)
    {
        var (low, high, part) = FindKeys(track.Frames, frame, clamps);
        return track.Values[low] * (1 - part) + track.Values[high] * part;
    }

    /// <summary>Numer obrazka zmienia się skokiem.</summary>
    public static int Read(KeyTrack<ushort> track, float frame) => track.Values[FindKeys(track.Frames, frame, clamps: true).Low];

    // Liczby stałoprzecinkowe takie jak w grze. H5-Render: docs/engine/13a-effect-functions.md §3, VA 00B67DB0
    public static uint Read(KeyTrack<uint> track, float frame)
    {
        var (low, high, part) = FindKeys(track.Frames, frame, clamps: true);
        var first = (int)MathF.Round((1 - part) * 16384);
        var second = 16384 - first;
        var result = 0u;
        for (var shift = 0; shift < 32; shift += 8)
        {
            var (a, b) = ((int)(track.Values[low] >> shift & 255) * 257 >> 2, (int)(track.Values[high] >> shift & 255) * 257 >> 2);
            result |= (uint)Math.Clamp((a * first >> 16) + (b * second >> 16) >> 4, 0, 255) << shift;
        }
        return result;
    }

    private static (int Low, int High, float Part) FindKeys(short[] frames, float frame, bool clamps)
    {
        var (low, high) = (0, frames.Length - 1);
        var whole = MathF.Round(frame - 0.5f);
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            if (frames[middle] <= whole)
                low = middle;
            else
                high = middle;
        }
        var length = frames[high] - frames[low];
        var part = length == 0 ? 0 : (frame - frames[low]) / length;
        return (low, high, clamps ? Math.Clamp(part, 0, 1) : part);
    }
}
