using System.Runtime.InteropServices;

namespace Shantiri.Render.Sound;

/// <summary>Typy i stałe z mmeapi.h, z których korzysta program.</summary>
internal static unsafe partial class WinMm
{
    public const uint AnyDevice = 0xFFFFFFFF;
    public const int CallbackEvent = 0x50000;
    public const int HeaderDone = 1;

    [LibraryImport("winmm.dll")]
    public static partial int waveOutOpen(out nint device, uint id, in WaveFormat format, nint callback, nint instance, int flags);

    [LibraryImport("winmm.dll")]
    public static partial int waveOutPrepareHeader(nint device, WaveHeader* header, int size);

    [LibraryImport("winmm.dll")]
    public static partial int waveOutUnprepareHeader(nint device, WaveHeader* header, int size);

    [LibraryImport("winmm.dll")]
    public static partial int waveOutWrite(nint device, WaveHeader* header, int size);

    [LibraryImport("winmm.dll")]
    public static partial int waveOutReset(nint device);

    [LibraryImport("winmm.dll")]
    public static partial int waveOutClose(nint device);

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    public struct WaveFormat
    {
        public short Kind, Channels;
        public int Rate, BytesPerSecond;
        public short BlockSize, Bits, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WaveHeader
    {
        public short* Data;
        public int Size, Recorded;
        public nint User;
        public volatile int Flags;
        public int Loops;
        public nint Next, Reserved;
    }
}
