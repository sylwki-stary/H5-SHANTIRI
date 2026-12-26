using System.Numerics;
using System.Text;
using Shantiri.Core;
using static Shantiri.Render.Device.Direct3D9;

namespace Shantiri.Render.Device;

/// <summary>
/// Karta graficzna przez Direct3D 9Ex, czyli to samo API, z którego korzysta gra. Rysuje do pamięci, bez własnego okna.
/// Numery metod są z d3d9.h.
/// </summary>
internal sealed unsafe class GraphicsDevice : IDisposable
{
    private readonly ComObject _direct3D;
    private readonly ComObject _device;
    private readonly int _adapter;

    /// <param name="adapter">Numer karty w Direct3D 9.</param>
    public GraphicsDevice(int adapter)
    {
        Check(Direct3DCreate9Ex(SdkVersion, out var direct3D), "uruchomienie Direct3D 9");
        _direct3D = new(direct3D);

        // Okno jest potrzebne tylko formalnie: program nic w nim nie rysuje.
        var window = GetDesktopWindow();
        var present = new PresentParameters { Width = 1, Height = 1, BufferCount = 1, SwapEffect = 1, Window = window, Windowed = 1 };
        const uint multithreaded = 4, keepFloatPrecision = 2, hardwareVertices = 0x40, softwareVertices = 0x20;
        nint device = 0;
        var result = 0;
        foreach (var vertices in new[] { hardwareVertices, softwareVertices })
        {
            result = ((delegate* unmanaged[Stdcall]<nint, uint, int, nint, uint, PresentParameters*, void*, nint*, int>)_direct3D.Method(20))(
                _direct3D.Pointer, (uint)adapter, 1, window, multithreaded | keepFloatPrecision | vertices, &present, null, &device);
            if (result >= 0)
                break;
        }
        if (result < 0)
            _direct3D.Dispose();
        Check(result, "połączenie z kartą graficzną");
        _device = new(device);
        _adapter = adapter;
    }

    public void Dispose()
    {
        _device.Dispose();
        _direct3D.Dispose();
    }

    /// <summary>Największa liczba próbek wygładzania, którą karta umie razem z głębią.</summary>
    /// <param name="most">Więcej nie trzeba.</param>
    public int FindSamples(int most)
    {
        foreach (var samples in new[] { 8, 4, 2 })
            if (samples <= most && Supports(FormatColor, samples) && Supports(FormatDepth, samples))
                return samples;
        return 0;

        bool Supports(int format, int samples) =>
            ((delegate* unmanaged[Stdcall]<nint, uint, int, int, int, int, uint*, int>)_direct3D.Method(11))(
                _direct3D.Pointer, (uint)_adapter, 1, format, 1, samples, null) >= 0;
    }

    /// <summary>Najmocniejszy filtr anizotropowy karty albo 1, gdy go nie ma.</summary>
    public int FindMaxAnisotropy()
    {
        const int textureFilterCaps = 64, maxAnisotropy = 108;
        const uint minifyAnisotropic = 0x400;
        return ((uint)ReadLimit(textureFilterCaps) & minifyAnisotropic) != 0 ? Math.Max(1, ReadLimit(maxAnisotropy)) : 1;
    }

    /// <summary>Najdłuższy bok obrazu, na którym karta umie rysować.</summary>
    public int FindMaxSide()
    {
        const int maxWidth = 88, maxHeight = 92, usual = 4096;
        return Math.Min(ReadLimit(maxWidth), ReadLimit(maxHeight)) is > 0 and var side ? side : usual;
    }

    /// <param name="place">Miejsce pola w D3DCAPS9 z d3d9caps.h.</param>
    /// <returns>Zero, gdy karta tego nie podaje.</returns>
    private int ReadLimit(int place)
    {
        const int size = 304;
        var caps = stackalloc byte[size];
        return ((delegate* unmanaged[Stdcall]<nint, void*, int>)_device.Method(7))(_device.Pointer, caps) >= 0 ? *(int*)(caps + place) : 0;
    }

    public ComObject CreateTexture(IReadOnlyList<TextureImage> levels) => CreateFilled(pool => CreateTexture(levels, pool), source =>
    {
        for (var level = 0; level < levels.Count; level++)
        {
            LockedRect rect;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, LockedRect*, void*, uint, int>)source.Method(19))(
                source.Pointer, (uint)level, &rect, null, 0), "zapis tekstury");
            CopyRows(levels[level], rect);
            ((delegate* unmanaged[Stdcall]<nint, uint, int>)source.Method(20))(source.Pointer, (uint)level);
        }
    });

    /// <summary>Tekstura z sześciu kwadratowych ścian tej samej wielkości.</summary>
    /// <param name="faces">Ściany w kolejności, której używa karta: +X, -X, +Y, -Y, +Z, -Z.</param>
    public ComObject CreateCube(IReadOnlyList<IReadOnlyList<TextureImage>> faces) => CreateFilled(pool => CreateCube(faces[0][0].Width, faces[0].Count, pool), source =>
    {
        for (var face = 0; face < faces.Count; face++)
            for (var level = 0; level < faces[face].Count; level++)
            {
                LockedRect rect;
                Check(((delegate* unmanaged[Stdcall]<nint, int, uint, LockedRect*, void*, uint, int>)source.Method(19))(
                    source.Pointer, face, (uint)level, &rect, null, 0), "zapis otoczenia");
                CopyRows(faces[face][level], rect);
                ((delegate* unmanaged[Stdcall]<nint, int, uint, int>)source.Method(20))(source.Pointer, face, (uint)level);
            }
    });

    private ComObject CreateCube(int side, int levels, int pool)
    {
        nint texture;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, int, int, nint*, void*, int>)_device.Method(25))(
            _device.Pointer, (uint)side, (uint)levels, 0, FormatColor, pool, &texture, null), "utworzenie otoczenia");
        return new(texture);
    }

    private ComObject CreateFilled(Func<int, ComObject> create, Action<ComObject> fill)
    {
        var target = create(PoolDefault);
        try
        {
            using var source = create(PoolSystemMemory);
            fill(source);
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)_device.Method(31))(_device.Pointer, source.Pointer, target.Pointer), "wysłanie tekstury");
            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    private static void CopyRows(TextureImage image, LockedRect rect)
    {
        for (var y = 0; y < image.Height; y++)
            image.Pixels.AsSpan(y * image.Width * 4, image.Width * 4).CopyTo(new(rect.Bits + y * rect.Pitch, image.Width * 4));
    }

    private ComObject CreateTexture(IReadOnlyList<TextureImage> levels, int pool) => CreateTexture(levels[0].Width, levels[0].Height, levels.Count, 0, pool);

    /// <summary>Tekstura, na której da się rysować.</summary>
    public ComObject CreateTargetTexture(int width, int height) => CreateTexture(width, height, 1, UsageRenderTarget, PoolDefault);

    private ComObject CreateTexture(int width, int height, int levels, int usage, int pool)
    {
        nint texture;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, int, int, nint*, void*, int>)_device.Method(23))(
            _device.Pointer, (uint)width, (uint)height, (uint)levels, (uint)usage, FormatColor, pool, &texture, null), "utworzenie tekstury");
        return new(texture);
    }

    /// <summary>Obraz tekstury jako cel rysowania.</summary>
    public ComObject GetSurface(ComObject texture)
    {
        nint surface;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)texture.Method(18))(texture.Pointer, 0, &surface), "wybór tekstury do rysowania");
        return new(surface);
    }

    /// <param name="changes">Wierzchołki będą się poruszać.</param>
    public ComObject CreateVertexBuffer<T>(ReadOnlySpan<T> vertices, bool changes) where T : unmanaged
    {
        nint buffer;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, int, nint*, void*, int>)_device.Method(26))(
            _device.Pointer, (uint)(vertices.Length * sizeof(T)), (uint)(UsageWriteOnly | (changes ? UsageDynamic : 0)), 0, PoolDefault, &buffer, null), "utworzenie bufora wierzchołków");
        var result = new ComObject(buffer);
        Write(result, vertices, changes ? LockDiscard : 0);
        return result;
    }

    /// <param name="changes">Trójkąty będą zapisywane przy każdym rysowaniu.</param>
    public ComObject CreateIndexBuffer(ReadOnlySpan<ushort> indices, bool changes)
    {
        nint buffer;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int, int, nint*, void*, int>)_device.Method(27))(
            _device.Pointer, (uint)(indices.Length * 2), (uint)(UsageWriteOnly | (changes ? UsageDynamic : 0)), FormatIndex16, PoolDefault, &buffer, null),
            "utworzenie bufora trójkątów");
        var result = new ComObject(buffer);
        Write(result, indices, changes ? LockDiscard : 0);
        return result;
    }

    public void WriteVertices<T>(ComObject buffer, ReadOnlySpan<T> vertices) where T : unmanaged => Write(buffer, vertices, LockDiscard);

    public void WriteIndices(ComObject buffer, ReadOnlySpan<ushort> indices) => Write(buffer, indices, LockDiscard);

    private static void Write<T>(ComObject buffer, ReadOnlySpan<T> data, int flags) where T : unmanaged
    {
        void* target;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, void**, uint, int>)buffer.Method(11))(
            buffer.Pointer, 0, (uint)(data.Length * sizeof(T)), &target, (uint)flags), "zapis bufora");
        data.CopyTo(new(target, data.Length));
        ((delegate* unmanaged[Stdcall]<nint, int>)buffer.Method(12))(buffer.Pointer);
    }

    public ComObject CreateVertexDeclaration(ReadOnlySpan<VertexElement> elements)
    {
        nint declaration;
        fixed (VertexElement* first = elements)
            Check(((delegate* unmanaged[Stdcall]<nint, VertexElement*, nint*, int>)_device.Method(86))(_device.Pointer, first, &declaration), "opis wierzchołka");
        return new(declaration);
    }

    public ComObject CreateVertexShader(byte[] source, string entry) => CreateShader(source, entry, "vs_3_0", 91);

    public ComObject CreatePixelShader(byte[] source, string entry) => CreateShader(source, entry, "ps_3_0", 106);

    private ComObject CreateShader(byte[] source, string entry, string profile, int method)
    {
        const uint optimize = 1 << 15;
        var result = D3DCompile(source, source.Length, null, 0, 0, entry, profile, optimize, 0, out var code, out var errors);
        using var codeBlob = code == 0 ? null : new ComObject(code);
        using var errorBlob = errors == 0 ? null : new ComObject(errors);
        if (result < 0 || codeBlob is null)
            throw new RenderException($"Nie przygotowano programu karty graficznej {entry}. {(errorBlob is null ? "" : Encoding.UTF8.GetString(BlobData(errorBlob)))}");
        nint shader;
        fixed (byte* bytes = BlobData(codeBlob))
            Check(((delegate* unmanaged[Stdcall]<nint, byte*, nint*, int>)_device.Method(method))(_device.Pointer, bytes, &shader), "utworzenie programu karty graficznej");
        return new(shader);
    }

    private static ReadOnlySpan<byte> BlobData(ComObject blob) => new(
        ((delegate* unmanaged[Stdcall]<nint, void*>)blob.Method(3))(blob.Pointer),
        (int)((delegate* unmanaged[Stdcall]<nint, nint>)blob.Method(4))(blob.Pointer));

    public ComObject CreateRenderTarget(int width, int height, int samples) => CreateTarget(28, FormatColor, width, height, samples);

    public ComObject CreateDepth(int width, int height, int samples) => CreateTarget(29, FormatDepth, width, height, samples);

    private ComObject CreateTarget(int method, int format, int width, int height, int samples)
    {
        nint surface;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int, int, uint, int, nint*, void*, int>)_device.Method(method))(
            _device.Pointer, (uint)width, (uint)height, format, samples, 0, 0, &surface, null), "utworzenie obrazu");
        return new(surface);
    }

    public ComObject CreateReadableSurface(int width, int height)
    {
        nint surface;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int, int, nint*, void*, int>)_device.Method(36))(
            _device.Pointer, (uint)width, (uint)height, FormatColor, PoolSystemMemory, &surface, null), "utworzenie obrazu do odczytu");
        return new(surface);
    }

    /// <param name="background">Czerwony, zielony, niebieski i krycie, od 0 do 1.</param>
    public void Begin(ComObject target, ComObject depth, Vector4 background)
    {
        Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)_device.Method(37))(_device.Pointer, 0, target.Pointer), "wybór obrazu");
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)_device.Method(39))(_device.Pointer, depth.Pointer), "wybór głębi");
        Check(((delegate* unmanaged[Stdcall]<nint, int>)_device.Method(41))(_device.Pointer), "początek rysowania");
        var color = Vector4.Clamp(background, Vector4.Zero, Vector4.One) * 255 + new Vector4(0.5f);
        Clear(ClearColorAndDepth, (uint)color.W << 24 | (uint)color.X << 16 | (uint)color.Y << 8 | (uint)color.Z);
    }

    public void ClearDepth() => Clear(ClearOnlyDepth, 0);

    public void ClearStencil() => Clear(ClearOnlyStencil, 0);

    private void Clear(int what, uint color) =>
        Check(((delegate* unmanaged[Stdcall]<nint, uint, void*, uint, uint, float, uint, int>)_device.Method(43))(
            _device.Pointer, 0, null, (uint)what, color, 1, 0), "czyszczenie obrazu");

    public void End() => Check(((delegate* unmanaged[Stdcall]<nint, int>)_device.Method(42))(_device.Pointer), "koniec rysowania");

    /// <summary>Kopiuje obraz na karcie: scala próbki wygładzania albo zmienia wielkość. Obu naraz nie każda karta umie.</summary>
    public void Copy(ComObject from, ComObject to, bool isResized)
    {
        const int none = 0, linear = 2;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, nint, void*, int, int>)_device.Method(34))(
            _device.Pointer, from.Pointer, null, to.Pointer, null, isResized ? linear : none), "wygładzenie obrazu");
    }

    /// <summary>Kopiuje obraz do zwykłej pamięci.</summary>
    public TextureImage Read(ComObject resolved, ComObject readable, int width, int height)
    {
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)_device.Method(32))(_device.Pointer, resolved.Pointer, readable.Pointer), "odczyt obrazu");
        LockedRect rect;
        Check(((delegate* unmanaged[Stdcall]<nint, LockedRect*, void*, uint, int>)readable.Method(13))(readable.Pointer, &rect, null, LockReadOnly), "odczyt obrazu");
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            new ReadOnlySpan<byte>(rect.Bits + y * rect.Pitch, width * 4).CopyTo(pixels.AsSpan(y * width * 4));
        ((delegate* unmanaged[Stdcall]<nint, int>)readable.Method(14))(readable.Pointer);
        return new(width, height, pixels);
    }

    // Te wywołania nie zawodzą przy poprawnych argumentach, a utratę karty zgłasza rysowanie i odczyt obrazu.
    public void Set(RenderState state, int value) =>
        ((delegate* unmanaged[Stdcall]<nint, int, uint, int>)_device.Method(57))(_device.Pointer, (int)state, (uint)value);

    public void Set(int sampler, SamplerState state, int value) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, int, uint, int>)_device.Method(69))(_device.Pointer, (uint)sampler, (int)state, (uint)value);

    public void SetTexture(int sampler, ComObject texture) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)_device.Method(65))(_device.Pointer, (uint)sampler, texture.Pointer);

    /// <summary>Od tej chwili rysuje tylko to, co jest po dodatniej stronie płaszczyzny. Null przywraca rysowanie wszystkiego.</summary>
    /// <param name="plane">Płaszczyzna w układzie obrazu, czyli po przejściu przez program wierzchołków.</param>
    public void SetClipPlane(Vector4? plane)
    {
        if (plane is { } value)
            ((delegate* unmanaged[Stdcall]<nint, uint, float*, int>)_device.Method(55))(_device.Pointer, 0, (float*)&value);
        Set(RenderState.ClipPlanes, plane is null ? 0 : 1);
    }

    public void SetVertexDeclaration(ComObject declaration) => SetObject(87, declaration);

    public void SetVertexShader(ComObject shader) => SetObject(92, shader);

    public void SetPixelShader(ComObject shader) => SetObject(107, shader);

    private void SetObject(int method, ComObject value) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, int>)_device.Method(method))(_device.Pointer, value.Pointer);

    public void SetVertexConstants(int start, params ReadOnlySpan<Vector4> values) => SetConstants(94, start, values);

    public void SetPixelConstants(int start, params ReadOnlySpan<Vector4> values) => SetConstants(109, start, values);

    private void SetConstants(int method, int start, ReadOnlySpan<Vector4> values)
    {
        fixed (Vector4* first = values)
            ((delegate* unmanaged[Stdcall]<nint, uint, float*, uint, int>)_device.Method(method))(_device.Pointer, (uint)start, (float*)first, (uint)values.Length);
    }

    /// <param name="firstVertex">Wierzchołek, od którego liczą się numery w trójkątach.</param>
    public void Draw(ComObject vertices, int vertexSize, int vertexCount, ComObject indices, int triangleCount, int firstVertex = 0)
    {
        ((delegate* unmanaged[Stdcall]<nint, uint, nint, uint, uint, int>)_device.Method(100))(_device.Pointer, 0, vertices.Pointer, 0, (uint)vertexSize);
        SetObject(104, indices);
        Check(((delegate* unmanaged[Stdcall]<nint, int, int, uint, uint, uint, uint, int>)_device.Method(82))(
            _device.Pointer, TriangleList, firstVertex, 0, (uint)vertexCount, 0, (uint)triangleCount), "rysowanie");
    }

    private static void Check(int result, string action)
    {
        if (result < 0)
            throw new RenderException($"Karta graficzna odmówiła: {action} (błąd {result:X8}).");
    }
}
