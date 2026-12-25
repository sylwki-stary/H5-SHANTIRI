using System.Runtime.InteropServices;

namespace Shantiri.Render.Device;

/// <summary>Typy i stałe z d3d9.h, z których korzysta program.</summary>
internal static unsafe partial class Direct3D9
{
    public const uint SdkVersion = 32;

    public const int FormatColor = 21;         // A8R8G8B8
    public const int FormatDepth = 75;         // D24S8
    public const int FormatIndex16 = 101;
    public const int PoolDefault = 0;
    public const int PoolSystemMemory = 2;
    public const int UsageRenderTarget = 1;
    public const int UsageWriteOnly = 8;
    public const int UsageDynamic = 0x200;
    public const int LockDiscard = 0x2000;
    public const int LockReadOnly = 0x10;
    public const int ClearColorAndDepth = 3;
    public const int ClearOnlyDepth = 2;
    public const int ClearOnlyStencil = 4;
    public const int TriangleList = 4;

    [LibraryImport("d3d9.dll")]
    public static partial int Direct3DCreate9Ex(uint version, out nint direct3D);

    [LibraryImport("user32.dll")]
    public static partial nint GetDesktopWindow();

    [LibraryImport("d3dcompiler_47.dll", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int D3DCompile(
        byte[] source, nint size, string? name, nint macros, nint include, string entry, string profile, uint flags, uint effectFlags,
        out nint code, out nint errors);

    [StructLayout(LayoutKind.Sequential)]
    public struct PresentParameters
    {
        public int Width, Height, Format, BufferCount, Samples, SampleQuality, SwapEffect;
        public nint Window;
        public int Windowed, HasDepth, DepthFormat, Flags, RefreshRate, Interval;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LockedRect
    {
        public int Pitch;
        public byte* Bits;
    }

    /// <summary>Pole wierzchołka: strumień 0, położenie w wierzchołku, typ, znaczenie i jego numer.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public readonly record struct VertexElement(short Stream, short Offset, ElementType Type, byte Method, ElementUsage Usage, byte UsageIndex)
    {
        public static readonly VertexElement End = new(0xFF, 0, ElementType.None, 0, 0, 0);
    }

    public enum ElementType : byte
    {
        Float2 = 1,
        Float3 = 2,
        Color = 4,
        None = 17,
    }

    public enum ElementUsage : byte
    {
        Position = 0,
        Normal = 3,
        Texture = 5,
        Color = 10,
    }

    public enum RenderState
    {
        DepthTest = 7,
        Fill = 8,
        DepthWrite = 14,
        AlphaTest = 15,
        SourceBlend = 19,
        TargetBlend = 20,
        Cull = 22,
        DepthCompare = 23,
        AlphaReference = 24,
        AlphaCompare = 25,
        Blend = 27,
        StencilTest = 52,
        StencilPass = 55,
        StencilCompare = 56,
        StencilReference = 57,
        Lighting = 137,
        ClipPlanes = 152,
        ColorWrite = 168,
        BlendOperation = 171,
    }

    public enum SamplerState
    {
        AddressU = 1,
        AddressV = 2,
        Magnify = 5,
        Minify = 6,
        Mip = 7,
        MaxAnisotropy = 10,
    }

    /// <summary>Obiekt COM. Metody są w tablicy, po kolei tak, jak w d3d9.h.</summary>
    public sealed class ComObject(nint pointer) : IDisposable
    {
        private nint _pointer = pointer;

        public nint Pointer => _pointer != 0 ? _pointer : throw new ObjectDisposedException(nameof(ComObject));

        public void* Method(int index) => (*(void***)Pointer)[index];

        public void Dispose()
        {
            var pointer = Interlocked.Exchange(ref _pointer, 0);
            if (pointer != 0)
                Marshal.Release(pointer);
        }
    }
}
