using System.Numerics;
using System.Runtime.CompilerServices;
using Shantiri.Core;
using Shantiri.Render.Device;
using static Shantiri.Render.Device.Direct3D9;

namespace Shantiri.Render.Models;

/// <summary>Rysuje jeden model. Pamięta ostatni i jego tekstury, więc obracanie nie wysyła ich ponownie na kartę.</summary>
public sealed class ModelRenderer : IModelRenderer
{
    private const int MaxSide = 4096;

    private readonly Lock _lock = new();
    private Session? _session;
    private bool _isDisposed;

    public TextureImage Draw(ModelContent model, ModelView view)
    {
        var (width, height) = (Math.Clamp(view.Width, 1, MaxSide), Math.Clamp(view.Height, 1, MaxSide));
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            var wasReady = _session is not null;
            try
            {
                return DrawOnce();
            }
            catch (RenderException) when (wasReady)
            {
                // Karta mogła się zresetować, na przykład po aktualizacji sterownika. Próbujemy raz, od zera.
                return DrawOnce();
            }
        }

        TextureImage DrawOnce()
        {
            try
            {
                return (_session ??= new()).Draw(model, view, width, height);
            }
            catch (DllNotFoundException e)
            {
                Close();
                throw new RenderException($"W systemie brakuje biblioteki do rysowania. {e.Message}");
            }
            catch
            {
                Close();
                throw;
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _isDisposed = true;
            Close();
        }
    }

    private void Close()
    {
        _session?.Dispose();
        _session = null;
    }

    /// <summary>Połączenie z kartą i wszystko, co na niej leży.</summary>
    private sealed class Session : IDisposable
    {
        private readonly GraphicsDevice _device = new();
        private readonly List<ComObject> _shared = [];
        private readonly List<ComObject> _modelObjects = [];
        private readonly Dictionary<ModelTexture, ComObject> _textures = new(ReferenceEqualityComparer.Instance);
        private readonly ComObject _white, _declaration, _vertexShader, _plain, _bump, _detail, _gloss;
        private readonly int _samples;
        private ModelContent? _model;
        private PartBuffers[] _parts = [];
        private Canvas? _canvas;

        public Session()
        {
            try
            {
                using var stream = typeof(ModelRenderer).Assembly.GetManifestResourceStream("Model.hlsl")!;
                var source = new byte[stream.Length];
                stream.ReadExactly(source);

                _samples = _device.FindSamples();
                _white = Share(_device.CreateTexture([new(1, 1, [255, 255, 255, 255])]));
                _declaration = Share(_device.CreateVertexDeclaration(
                [
                    new(0, 0, ElementType.Float3, 0, ElementUsage.Position, 0),
                    new(0, 12, ElementType.Float3, 0, ElementUsage.Normal, 0),
                    new(0, 24, ElementType.Float2, 0, ElementUsage.Texture, 0),
                    new(0, 32, ElementType.Float2, 0, ElementUsage.Texture, 1),
                    new(0, 40, ElementType.Color, 0, ElementUsage.Color, 0),
                    VertexElement.End,
                ]));
                _vertexShader = Share(_device.CreateVertexShader(source, "Vertex"));
                _plain = Share(_device.CreatePixelShader(source, "Plain"));
                _bump = Share(_device.CreatePixelShader(source, "Bump"));
                _detail = Share(_device.CreatePixelShader(source, "Detail"));
                _gloss = Share(_device.CreatePixelShader(source, "Gloss"));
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
            ReleaseModel();
            _canvas?.Dispose();
            foreach (var item in _shared)
                item.Dispose();
            _device.Dispose();
        }

        public TextureImage Draw(ModelContent model, ModelView view, int width, int height)
        {
            if (_model != model)
                LoadModel(model);
            if (_canvas is null || _canvas.Width != width || _canvas.Height != height)
            {
                _canvas?.Dispose();
                _canvas = null;
                _canvas = new(_device, width, height, _samples);
            }

            var transform = ViewTransform.Create(view.Camera, (model.Min + model.Max) / 2, Vector3.Distance(model.Min, model.Max) / 2, (float)width / height);
            var light = LightConstants.Create(view.Light);
            _device.Begin(_canvas.Target, _canvas.Depth, view.Background);
            _device.SetVertexDeclaration(_declaration);
            _device.SetVertexShader(_vertexShader);
            _device.SetVertexConstants(0,
            [
                .. transform.Rows, new(transform.Eye, 1), new(light.ToSun, 0), new(light.Ambient, 0), new(light.Light, 0),
                new(light.Shade, 0), new(light.IncidentShadow, 0),
            ]);
            _device.SetPixelConstants(1, new Vector4(light.Gloss, 1));
            _device.Set(RenderState.Lighting, 0);
            _device.Set(RenderState.DepthTest, 1);
            foreach (var index in DrawOrder.SortParts(model.Parts, Array.ConvertAll(_parts, part => part.Center), transform.Forward))
                DrawPart(model.Parts[index], _parts[index], light, transform.Forward);
            _device.End();
            return _device.Read(_canvas.Target, _canvas.Resolved, _canvas.Readable, width, height);
        }

        private void DrawPart(ModelPart part, PartBuffers buffers, LightConstants light, Vector3 forward)
        {
            var material = part.Material;
            _device.SetVertexConstants(10, new Vector4(light.Back(material), 0), new(material.Color, material.IsSelfLit ? 1 : 0));
            SetStates(material);
            SetTexture(0, material.Texture);

            // Gra używa naraz tylko jednej dodatkowej tekstury. Materiał przezroczysty nie używa żadnej.
            // H5-Render: docs/pseudocode/shaders.md §3, VA 00899720
            var (shader, extra) = material switch
            {
                { Alpha: MaterialAlpha.Transparent } => (_plain, null),
                { Gloss: { } gloss } => (_gloss, gloss),
                { Detail: { } detail } => (_detail, detail),
                { Bump: { } bump } => (_bump, bump),
                _ => (_plain, null),
            };
            SetTexture(1, extra);
            _device.SetPixelShader(shader);
            _device.SetPixelConstants(0, new Vector4(LightConstants.GlossWeights(material.SpecFactor), 0));
            _device.SetPixelConstants(2, new Vector4(material.DetailScale));

            if (material.Alpha == MaterialAlpha.Transparent)
                _device.WriteIndices(buffers.Indices, DrawOrder.SortTriangles(part.Mesh, forward));
            _device.Draw(buffers.Vertices, Unsafe.SizeOf<MeshVertex>(), part.Mesh.Vertices.Length, buffers.Indices, part.Mesh.Indices.Length / 3);
        }

        // H5-Render: docs/pseudocode/materials.md, VA 009AE9C0 (mieszanie); docs/pseudocode/water-sky.md §1, VA 009B9050 (głębia)
        // Dwa założenia, bo badania tego nie podają: test alfa przepuszcza piksele od progu w górę,
        // a materiał AM_TRANSPARENT ma ten sam wzór koloru co zwykły.
        private void SetStates(ModelMaterial material)
        {
            const int noCull = 1, cullClockwise = 2;
            const int one = 2, sourceAlpha = 5, inverseSourceAlpha = 6;
            const int equal = 3, lessOrEqual = 4, greaterOrEqual = 7;
            const int alphaReference = 0x78;

            var alpha = material.Alpha;
            _device.Set(RenderState.Cull, material.IsTwoSided ? noCull : cullClockwise);
            _device.Set(RenderState.DepthCompare, alpha == MaterialAlpha.Decal ? equal : lessOrEqual);
            _device.Set(RenderState.DepthWrite, alpha is MaterialAlpha.Opaque or MaterialAlpha.Test or MaterialAlpha.OverlayWithDepth ? 1 : 0);
            _device.Set(RenderState.AlphaTest, alpha == MaterialAlpha.Test ? 1 : 0);
            _device.Set(RenderState.AlphaReference, alphaReference);
            _device.Set(RenderState.AlphaCompare, greaterOrEqual);
            _device.Set(RenderState.Blend, alpha is MaterialAlpha.Opaque or MaterialAlpha.Test ? 0 : 1);
            _device.Set(RenderState.SourceBlend, sourceAlpha);
            _device.Set(RenderState.TargetBlend, material.IsAdditive ? one : inverseSourceAlpha);
        }

        // H5-Render: docs/pseudocode/shaders.md §2, VA 009ADFC0
        private void SetTexture(int sampler, ModelTexture? texture)
        {
            const int wrap = 1, clamp = 3, linear = 2;
            _device.SetTexture(sampler, texture is null ? _white : _textures[texture]);
            _device.Set(sampler, SamplerState.AddressU, texture is { WrapX: true } ? wrap : clamp);
            _device.Set(sampler, SamplerState.AddressV, texture is { WrapY: true } ? wrap : clamp);
            foreach (var filter in new[] { SamplerState.Magnify, SamplerState.Minify, SamplerState.Mip })
                _device.Set(sampler, filter, linear);
        }

        private void LoadModel(ModelContent model)
        {
            ReleaseModel();
            foreach (var texture in model.Parts
                .SelectMany(part => new[] { part.Material.Texture, part.Material.Bump, part.Material.Detail, part.Material.Gloss })
                .OfType<ModelTexture>())
                if (!_textures.ContainsKey(texture))
                    _textures.Add(texture, Keep(_device.CreateTexture(texture.Levels)));
            _parts = [.. model.Parts.Select(LoadPart)];
            _model = model;
        }

        private PartBuffers LoadPart(ModelPart part)
        {
            var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var vertex in part.Mesh.Vertices)
                (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
            return new(
                Keep(_device.CreateVertexBuffer<MeshVertex>(part.Mesh.Vertices)),
                Keep(_device.CreateIndexBuffer(part.Mesh.Indices, changes: part.Material.Alpha == MaterialAlpha.Transparent)),
                (min + max) / 2);
        }

        private ComObject Keep(ComObject value)
        {
            _modelObjects.Add(value);
            return value;
        }

        private void ReleaseModel()
        {
            foreach (var item in _modelObjects)
                item.Dispose();
            _modelObjects.Clear();
            _textures.Clear();
            (_model, _parts) = (null, []);
        }
    }

    private sealed record PartBuffers(ComObject Vertices, ComObject Indices, Vector3 Center);

    /// <summary>Obrazy potrzebne do narysowania klatki o jednej wielkości.</summary>
    private sealed class Canvas : IDisposable
    {
        private readonly List<ComObject> _surfaces = [];

        public Canvas(GraphicsDevice device, int width, int height, int samples)
        {
            (Width, Height) = (width, height);
            try
            {
                Target = Keep(device.CreateRenderTarget(width, height, samples));
                Depth = Keep(device.CreateDepth(width, height, samples));
                Resolved = Keep(device.CreateRenderTarget(width, height, 0));
                Readable = Keep(device.CreateReadableSurface(width, height));
            }
            catch
            {
                Dispose();
                throw;
            }

            ComObject Keep(ComObject surface)
            {
                _surfaces.Add(surface);
                return surface;
            }
        }

        public int Width { get; }
        public int Height { get; }
        public ComObject Target { get; }
        public ComObject Depth { get; }
        public ComObject Resolved { get; }
        public ComObject Readable { get; }

        public void Dispose()
        {
            foreach (var surface in _surfaces)
                surface.Dispose();
        }
    }
}
