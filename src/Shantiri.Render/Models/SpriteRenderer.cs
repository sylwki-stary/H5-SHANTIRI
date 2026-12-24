using System.Numerics;
using System.Runtime.CompilerServices;
using Shantiri.Core;
using Shantiri.Render.Device;
using static Shantiri.Render.Device.Direct3D9;

namespace Shantiri.Render.Models;

/// <summary>Rysuje cząsteczki. Pamięta ich obrazki na karcie.</summary>
internal sealed class SpriteRenderer : IDisposable
{
    // Tyle rogów da się ponumerować liczbą 16-bitową.
    private const int MaxBatch = 65536 / 4;

    // Obrazków jest w efekcie kilkanaście. Po przekroczeniu granicy program zapomina o wszystkich, bo zostały po innych animacjach.
    private const int MaxPictures = 128;

    private readonly GraphicsDevice _device;
    private readonly ComObject _vertexShader, _shadowVertexShader, _pixelShader, _declaration, _indices;
    private readonly Dictionary<ModelTexture, ComObject> _textures = new(ReferenceEqualityComparer.Instance);
    private readonly List<ComObject> _shared = [];
    private ComObject? _vertices;
    private int _capacity;
    private SpriteQuads _quads = new([], [], []);
    private Vector3 _lightColor;
    private int _next;

    public SpriteRenderer(GraphicsDevice device, byte[] shaders)
    {
        _device = device;
        try
        {
            _vertexShader = Share(device.CreateVertexShader(shaders, "SpriteVertex"));
            _shadowVertexShader = Share(device.CreateVertexShader(shaders, "SpriteShadowVertex"));
            _pixelShader = Share(device.CreatePixelShader(shaders, "Sprite"));
            _declaration = Share(device.CreateVertexDeclaration(
            [
                new(0, 0, ElementType.Float3, 0, ElementUsage.Position, 0),
                new(0, 12, ElementType.Float2, 0, ElementUsage.Texture, 0),
                new(0, 20, ElementType.Color, 0, ElementUsage.Color, 0),
                VertexElement.End,
            ]));
            var indices = new ushort[MaxBatch * 6];
            for (var i = 0; i < MaxBatch; i++)
                for (var k = 0; k < 6; k++)
                    indices[i * 6 + k] = (ushort)(i * 4 + "012023"[k] - '0');
            _indices = Share(device.CreateIndexBuffer(indices, changes: false));
        }
        catch
        {
            Dispose();
            throw;
        }

        ComObject Share(ComObject value)
        {
            _shared.Add(value);
            return value;
        }
    }

    public void Dispose()
    {
        ReleaseTextures();
        _vertices?.Dispose();
        foreach (var item in _shared)
            item.Dispose();
    }

    /// <summary>Wysyła cząsteczki na kartę. Rysują je dopiero dwie następne metody.</summary>
    /// <param name="drops">Krople deszczu.</param>
    /// <param name="lightColor">Kolor dymu w świetle sceny.</param>
    public void Prepare(IReadOnlyList<ParticleSprite> sprites, IReadOnlyList<RainDrop> drops, ViewTransform view, Vector3 lightColor)
    {
        (_quads, _lightColor, _next) = (SpriteQuads.Create(sprites, view, drops), lightColor, 0);
        if (_quads.Depths.Length == 0)
            return;
        Send();
    }

    private void Send()
    {
        if (_textures.Count > MaxPictures)
            ReleaseTextures();
        foreach (var picture in _quads.Pictures)
            if (!_textures.ContainsKey(picture.Texture))
                _textures.Add(picture.Texture, _device.CreateTexture(picture.Texture.Levels));
        if (_vertices is null || _capacity < _quads.Vertices.Length)
        {
            _vertices?.Dispose();
            _vertices = null;
            _capacity = Math.Max(_quads.Vertices.Length, _capacity * 2);
            _vertices = _device.CreateVertexBuffer<SpriteVertex>(new SpriteVertex[_capacity], changes: true);
        }
        _device.WriteVertices<SpriteVertex>(_vertices, _quads.Vertices);
    }

    /// <summary>Rysuje cząsteczki, których jeszcze nie było, a są dalej niż ta odległość.</summary>
    /// <returns>Prawda, gdy coś narysowano, więc ustawienia karty się zmieniły.</returns>
    public bool DrawFartherThan(float depth)
    {
        var start = _next;
        while (_next < _quads.Depths.Length && _quads.Depths[_next] > depth)
            _next++;
        if (start == _next)
            return false;

        SetStates();
        DrawQuads(start, _next);
        return true;
    }

    public void DrawRest() => DrawFartherThan(float.NegativeInfinity);

    /// <summary>Rysuje cząsteczki na mapie cienia, która ma już ustawiony program punktów i mieszanie. Rogi są te same co na obrazie.</summary>
    // H5-Render: docs/pseudocode/shadows.md §6, VA 004C4FF0
    public void DrawShadows(IReadOnlyList<ParticleSprite> sprites, ViewTransform view)
    {
        if (sprites.Count == 0)
            return;
        Prepare(sprites, [], view, Vector3.One);
        _device.SetVertexDeclaration(_declaration);
        _device.SetVertexShader(_shadowVertexShader);
        _device.SetPixelConstants(4, new Vector4(1, 0, 0, 0)); // obrazek się nie przesuwa
        SetSampler();
        DrawQuads(0, _quads.Depths.Length);
    }

    /// <summary>Rysuje odblaski słońca na gotowym obrazie. Miejsca rogów są już w układzie ekranu.</summary>
    // H5-Render: docs/pseudocode/glow-flares.md §6, VA 00A8E720 (mieszanie ONE i INVSRCALPHA, bez mgły i głębi)
    public void DrawFlares(SpriteQuads quads)
    {
        const int always = 8;
        (_quads, _next) = (quads, 0);
        Send();
        SetStates();
        _device.Set(RenderState.DepthCompare, always);
        _device.SetVertexConstants(0, Vector4.UnitX, Vector4.UnitY, default, Vector4.UnitW);
        _device.SetVertexConstants(50, LightConstants.CreateFog(null));
        DrawQuads(0, quads.Depths.Length);
    }

    private void DrawQuads(int start, int stop)
    {
        while (start < stop)
        {
            var picture = _quads.Pictures[start];
            var end = start + 1;
            while (end < stop && end - start < MaxBatch && _quads.Pictures[end] == picture)
                end++;
            _device.SetTexture(0, _textures[picture.Texture]);
            // Gra mnoży cały obrazek przed użyciem, a tu mnożony jest już wygładzony kolor.
            // H5-Render: docs/pseudocode/particle-shading.md §7, VA 00B73540
            _device.SetPixelConstants(0, new Vector4(picture.TakesLightColor ? _lightColor * 4 : Vector3.One, 1));
            _device.Draw(_vertices!, Unsafe.SizeOf<SpriteVertex>(), (end - start) * 4, _indices, (end - start) * 2, firstVertex: start * 4);
            start = end;
        }
    }

    // H5-Render: docs/pseudocode/particle-shading.md (mieszanie ONE i INVSRCALPHA), docs/engine/13a-effect-functions.md §5, VA 0087E7E0 (głębia)
    private void SetStates()
    {
        const int noCull = 1, one = 2, inverseSourceAlpha = 6, lessOrEqual = 4;
        _device.SetVertexDeclaration(_declaration);
        _device.SetVertexShader(_vertexShader);
        _device.SetPixelShader(_pixelShader);
        _device.Set(RenderState.ColorWrite, 15);
        _device.Set(RenderState.Cull, noCull);
        _device.Set(RenderState.DepthCompare, lessOrEqual);
        _device.Set(RenderState.DepthWrite, 0);
        _device.Set(RenderState.AlphaTest, 0);
        _device.Set(RenderState.Blend, 1);
        _device.Set(RenderState.SourceBlend, one);
        _device.Set(RenderState.TargetBlend, inverseSourceAlpha);
        SetSampler();
    }

    private void SetSampler()
    {
        const int clamp = 3, linear = 2;
        _device.Set(0, SamplerState.AddressU, clamp);
        _device.Set(0, SamplerState.AddressV, clamp);
        foreach (var filter in new[] { SamplerState.Magnify, SamplerState.Minify, SamplerState.Mip })
            _device.Set(0, filter, linear);
    }

    private void ReleaseTextures()
    {
        foreach (var texture in _textures.Values)
            texture.Dispose();
        _textures.Clear();
    }
}
