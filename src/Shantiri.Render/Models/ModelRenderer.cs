using System.Numerics;
using Shantiri.Core;
using Shantiri.Render.Device;
using static Shantiri.Render.Device.Direct3D9;

namespace Shantiri.Render.Models;

/// <summary>Rysuje jeden model razem z modelami jego efektu albo całą scenę. Pamięta ostatnie i ich tekstury, więc obracanie nie wysyła ich ponownie na kartę.</summary>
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
        private const int ReflectionSide = 512;

        private readonly GraphicsDevice _device = new();
        private readonly List<ComObject> _shared = [];
        private readonly List<IDisposable> _modelObjects = [];
        private readonly Dictionary<object, ComObject> _textures = new(ReferenceEqualityComparer.Instance);
        private readonly ComObject _white, _black, _clear, _noShadow, _declaration, _vertexShader, _litVertexShader;
        private readonly ComObject _reflection, _reflectionSurface, _reflectionDepth;
        private readonly ComObject _plain, _bump, _detail, _gloss, _mirror, _transparentMirror;
        private readonly ComObject _clouds, _sky, _layeredWater, _reflectingWater, _terrain;
        private readonly ComObject _lightmapped, _lightmappedDetail, _lightmappedGloss;
        private readonly SpriteRenderer _sprites;
        private readonly ShadowMap _shadowMap;
        private readonly int _samples;

        // Na początku jest model obiektu, a za nim modele efektu. Części wszystkich leżą po kolei na jednej liście.
        private PosedModel[] _scene = [];
        private ModelPart[] _content = [];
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
                _black = Share(_device.CreateTexture([new(1, 1, [0, 0, 0, 255])]));
                _clear = Share(_device.CreateTexture([new(1, 1, [0, 0, 0, 0])]));
                _noShadow = Share(_device.CreateTexture([new(1, 1, [255, 255, 255, 0])]));
                _reflection = Share(_device.CreateTargetTexture(ReflectionSide, ReflectionSide));
                _reflectionSurface = Share(_device.GetSurface(_reflection));
                _reflectionDepth = Share(_device.CreateDepth(ReflectionSide, ReflectionSide, 0));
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
                _litVertexShader = Share(_device.CreateVertexShader(source, "VertexWithLights"));
                _plain = Share(_device.CreatePixelShader(source, "Plain"));
                _bump = Share(_device.CreatePixelShader(source, "Bump"));
                _detail = Share(_device.CreatePixelShader(source, "Detail"));
                _gloss = Share(_device.CreatePixelShader(source, "Gloss"));
                _mirror = Share(_device.CreatePixelShader(source, "Mirror"));
                _transparentMirror = Share(_device.CreatePixelShader(source, "TransparentMirror"));
                _clouds = Share(_device.CreatePixelShader(source, "Clouds"));
                _sky = Share(_device.CreatePixelShader(source, "Sky"));
                _layeredWater = Share(_device.CreatePixelShader(source, "LayeredWater"));
                _reflectingWater = Share(_device.CreatePixelShader(source, "ReflectingWater"));
                _terrain = Share(_device.CreatePixelShader(source, "Terrain"));
                _lightmapped = Share(_device.CreatePixelShader(source, "Lightmapped"));
                _lightmappedDetail = Share(_device.CreatePixelShader(source, "LightmappedDetail"));
                _lightmappedGloss = Share(_device.CreatePixelShader(source, "LightmappedGloss"));
                _shadowMap = new(_device, source);
                _sprites = new(_device, source);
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
            _sprites?.Dispose(); // Null, gdy karta odmówiła już w konstruktorze.
            _shadowMap?.Dispose();
            foreach (var item in _shared)
                item.Dispose();
            _device.Dispose();
        }

        public TextureImage Draw(ModelContent model, ModelView view, int width, int height)
        {
            var still = new ModelPose([], [.. model.Parts.Select(_ => 1f)]);
            // Mgła i kopuła nieba należą do sceny. Pojedynczy model byłby za nimi gorzej widoczny.
            if (model.Scene is null)
                view = view with { Light = view.Light with { Fog = null, SkyDome = null } };
            else if (view.Light.Fog is { } fog)
                view = view with { Background = fog.Color };
            // Kopuła jedzie za kamerą, ale tylko w poziomie. H5-Render: docs/engine/14b-terrain-helpers.md §5, VA 00B24720
            PosedModel[] sky = view.Light.SkyDome is { } dome
                ? [new(dome, Matrix4x4.CreateTranslation(ViewTransform.FindEye(view.Camera) * new Vector3(1, 1, 0)), new([], [.. dome.Parts.Select(_ => 1f)]))] : [];
            Show([new(model, Matrix4x4.Identity, view.Pose ?? still), .. view.Pose?.Models ?? [], .. sky]);
            if (_canvas is null || _canvas.Width != width || _canvas.Height != height)
            {
                _canvas?.Dispose();
                _canvas = null;
                _canvas = new(_device, width, height, _samples);
            }

            // Smugi za bronią w każdej klatce mają inny kształt, więc leżą na karcie tylko przez chwilę.
            var trails = view.Pose?.Trails ?? [];
            var trailBuffers = new List<PartBuffers>();
            try
            {
                foreach (var trail in trails)
                    trailBuffers.Add(new(_device, trail));
                DrawFrame(
                    new([.. _content, .. trails], [.. _parts, .. trailBuffers], [.. _scene.SelectMany(item => item.Pose.Opacity), .. trails.Select(_ => 1f)]),
                    model, view, _canvas);
            }
            finally
            {
                foreach (var buffers in trailBuffers)
                    buffers.Dispose();
            }
            return _device.Read(_canvas.Target, _canvas.Resolved, _canvas.Readable, width, height);
        }

        private void DrawFrame(FrameParts parts, ModelContent model, ModelView view, Canvas canvas)
        {
            var min = parts.Buffers.Aggregate(new Vector3(float.MaxValue), (corner, part) => Vector3.Min(corner, part.Min));
            var max = parts.Buffers.Aggregate(new Vector3(float.MinValue), (corner, part) => Vector3.Max(corner, part.Max));
            var shadow = model.Scene is null ? ShadowProjection.Create(view.Light, min, max)
                : ShadowProjection.CreateForView(view.Light, model.Min, model.Max, ViewTransform.Create(view.Camera, model.Min, 1, (float)canvas.Width / canvas.Height));
            foreach (var sprite in view.Pose?.Sprites ?? [])
            {
                // Deszcz i śnieg przenoszą się w okolicę kamery.
                var (place, reach) = sprite.Area is { } area ? (view.Camera.Target, area.Size.Length()) : (sprite.Position, 0);
                var radius = new Vector3(SpriteQuads.GetRadius(sprite) + reach);
                (min, max) = (Vector3.Min(min, place - radius), Vector3.Max(max, place + radius));
            }
            if (min.X > max.X)
                (min, max) = (model.Min, model.Max); // Efekt, w którym nic teraz nie widać.

            // Na karcie nie może być naraz tekstury i rysowania na niej.
            SetPlainTexture(2, _noShadow);
            SetPlainTexture(3, _black);
            _device.Set(RenderState.Lighting, 0);
            _device.Set(RenderState.DepthTest, 1);
            _device.SetVertexDeclaration(_declaration);
            if (shadow is not null)
            {
                _device.SetVertexConstants(45, shadow.RowU, shadow.RowV, new(shadow.HeightScale));
                _shadowMap.Draw(parts.Content, parts.Opacity, index =>
                {
                    var material = parts.Content[index].Material;
                    SetTexture(0, ShadowMap.HasHoles(material) ? material.Texture : null, _white);
                    SetMotion(material, view.Seconds);
                    parts.Buffers[index].Draw();
                });
                SetPlainTexture(2, _shadowMap.Texture);
            }

            var (center, size) = ((min + max) / 2, Vector3.Distance(min, max) / 2 * 1.05f); // Zapas na kołysanie.
            if (FindWaterLevel(parts) is { } level)
            {
                // Obraz odbicia nie zawiera samej tafli i tego, co jest pod nią. H5-Render: docs/pseudocode/lighting.md §7, VA 00C45680
                const float margin = 0.2f;
                var mirrored = ViewTransform.CreateMirrored(view.Camera, center, size, (float)canvas.Width / canvas.Height, level);
                _device.Begin(_reflectionSurface, _reflectionDepth, new(view.Background, 1));
                _device.SetClipPlane(mirrored.FindClipPlane(new(0, 0, 1, margin - level)));
                DrawScene(parts, view, mirrored, isReflection: true);
                _device.SetClipPlane(null);
                _device.End();
                SetPlainTexture(3, _reflection);
            }

            _device.Begin(canvas.Target, canvas.Depth, new(view.Background, 1));
            DrawScene(parts, view, ViewTransform.Create(view.Camera, center, size, (float)canvas.Width / canvas.Height), isReflection: false);
            _device.End();
        }

        // Jedna płaszczyzna służy wszystkim taflom, tak jak w grze.
        private static float? FindWaterLevel(FrameParts parts)
        {
            float[] levels = [.. parts.Content.Zip(parts.Buffers).Where((_, index) => parts.Opacity[index] > 0)
                .Where(part => IsReflecting(part.First.Material))
                .Select(part => part.First.Material.WaterLevel is not 0 and var level ? level : part.Second.Center.Z)];
            return levels.Length == 0 ? null : levels.Average();
        }

        // Tafla z zerową siłą odbicia byłaby niewidoczna. Podgląd pokazuje ją wtedy bez odbicia, jak gra z wyłączonym odbiciem wody.
        private static bool IsReflecting(ModelMaterial material) => material is { Kind: MaterialKind.ReflectingWater, DielMirror: > 0 };

        private void DrawScene(FrameParts parts, ModelView view, ViewTransform transform, bool isReflection)
        {
            var light = LightConstants.Create(view.Light);
            _sprites.Prepare(view.Pose?.Sprites ?? [], transform, view.Light.Particles);
            _device.SetVertexConstants(0,
            [
                .. transform.Rows, new(transform.Eye, 1), new(light.ToSun, 0), new(light.Ambient, 0), new(light.Light, 0),
                new(light.Shade, 0), new(light.IncidentShadow, 0),
            ]);
            _device.SetPixelConstants(1, new Vector4(light.Gloss, 1));
            _device.SetPixelConstants(5, new Vector4(light.ToSun, 0));
            var hasEnvironment = SetEnvironment(view.Light);
            _device.SetVertexConstants(50, LightConstants.CreateFog(view.Light.Fog));
            _device.SetPixelConstants(9, new Vector4(light.Ambient, 0));
            var pointLights = view.Pose?.Lights ?? [];
            UseModelShader();
            var centers = Array.ConvertAll(parts.Buffers, part => part.Center);
            foreach (var (index, pass) in DrawOrder.SortParts(parts.Content, centers, parts.Opacity, transform.Forward))
            {
                var (part, buffers) = (parts.Content[index], parts.Buffers[index]);
                if (isReflection && IsReflecting(part.Material) || pass == PartPass.Mirror && !hasEnvironment)
                    continue;
                // Cząsteczki i części przezroczyste są w grze w jednej kolejce, od najdalszych.
                if (part.Material.Alpha == MaterialAlpha.Transparent && _sprites.DrawFartherThan(DrawOrder.GetDepth(centers[index], transform.Forward)))
                    UseModelShader();
                var lights = part.Material.IsSelfLit ? [] : LightConstants.FindLights(pointLights, buffers.Min, buffers.Max, part.Lightmap is not null);
                if (lights.Length > 0)
                {
                    _device.SetVertexConstants(12, LightConstants.CreateLitPart(centers[index], buffers.Max - centers[index], part.Mesh.Skin.Length > 0));
                    _device.SetVertexConstants(13, LightConstants.CreatePoints(lights, view.Light.PointLights));
                }
                _device.SetVertexShader(lights.Length > 0 ? _litVertexShader : _vertexShader);
                SetMaterial(part, parts.Opacity[index], pass, light, hasEnvironment, view);
                if (part.Material.Alpha == MaterialAlpha.Transparent)
                    buffers.Sort(transform.Forward);
                buffers.Draw();
            }
            _sprites.DrawRest();

            void UseModelShader() => _device.SetVertexDeclaration(_declaration);
        }

        private void SetMaterial(ModelPart part, float opacity, PartPass pass, LightConstants light, bool hasEnvironment, ModelView view)
        {
            var material = part.Material;
            _device.SetVertexConstants(10, new Vector4(light.Back(material), 0), new(material.Color, material.IsSelfLit ? 1 : 0));
            _device.SetVertexConstants(49, new Vector4(material.UsesVertexAlpha ? 1 : 0, material.Zoom, 0, 0));
            SetStates(material, pass);

            // Bez tekstury zwykły materiał i woda dostają białą, a pozostałe nic. Karta czyta wtedy z tafli krycie 1.
            // H5-Render: docs/pseudocode/water-sky.md §4 (tafla). Dla nieba, chmur, gruntu i śladów to założenie.
            SetTexture(0, material.Texture, material.Kind switch
            {
                MaterialKind.ReflectingWater when IsReflecting(material) => _black,
                MaterialKind.Sky or MaterialKind.Clouds or MaterialKind.Terrain or MaterialKind.Tracks => _clear,
                _ => _white,
            });

            // Gra używa naraz tylko jednej dodatkowej tekstury. Materiał przezroczysty nie używa żadnej poza lustrem.
            // H5-Render: docs/pseudocode/shaders.md §3, VA 00899720; pozostałe rodzaje: docs/pseudocode/water-sky.md §3–§9
            var (shader, extra) = material switch
            {
                _ when pass == PartPass.Mirror => (_mirror, material.Mirror),
                { Kind: MaterialKind.Clouds } => (_clouds, null),
                { Kind: MaterialKind.Sky or MaterialKind.Tracks } => (_sky, null),
                { Kind: MaterialKind.Terrain } => (_terrain, material.Bump),
                { Kind: MaterialKind.Water, Bump: { } bump } => (_layeredWater, bump),
                { Kind: not MaterialKind.Generic } => IsReflecting(material) ? (_reflectingWater, material.Bump) : (_plain, null),
                { Alpha: MaterialAlpha.Transparent } => material.IsMirror && hasEnvironment ? (_transparentMirror, material.Mirror) : (_plain, null),
                { Gloss: { } gloss } => (part.Lightmap is null ? _gloss : _lightmappedGloss, gloss),
                { Detail: { } detail } => (part.Lightmap is null ? _detail : _lightmappedDetail, detail),
                _ when part.Lightmap is not null => (_lightmapped, null),
                { Bump: { } bump } => (_bump, bump),
                _ => (_plain, null),
            };
            SetTexture(1, extra, _white);
            SetTexture(5, part.Lightmap, _white);
            _device.SetPixelShader(shader);
            _device.SetPixelConstants(0, new Vector4(LightConstants.GlossWeights(material.SpecFactor), 0));
            // Test przezroczystości sprawdza samą teksturę, więc w przejściu z głębią krycie nie działa.
            _device.SetPixelConstants(2, new(material.DetailScale), new Vector4(pass == PartPass.Depth ? 1 : opacity));
            _device.SetPixelConstants(6, new Vector4(material.DielMirror, material.MetalMirror, 0, 0));
            // Materiał, który dodaje kolor do tła, znika we mgle do czerni, więc jej nie rozjaśnia.
            // H5-Render: docs/pseudocode/materials.md (mieszanie i mgła), VA 00899350
            var fog = view.Light.Fog is { } found && material.IsInFog ? new Vector4(material.IsAdditive && pass != PartPass.Mirror ? Vector3.Zero : found.Color, 1) : default;
            _device.SetPixelConstants(7, fog, new(material.Color, 0));
            SetMotion(material, view.Seconds);
        }

        private void SetMotion(ModelMaterial material, float seconds)
        {
            _device.SetPixelConstants(4, TextureMotion.Create(material, seconds));
            _device.SetVertexConstants(48, TextureMotion.CreateSway(material, seconds));
        }

        // H5-Render: docs/pseudocode/materials.md, VA 009AE9C0 (mieszanie); docs/pseudocode/water-sky.md §1, VA 009B9050 (głębia)
        // Dwa założenia, bo badania tego nie podają: test alfa przepuszcza piksele od progu w górę,
        // a materiał AM_TRANSPARENT ma ten sam wzór koloru co zwykły.
        // Trzecie założenie dotyczy zanikania: kolor trafia tylko tam, gdzie część zapisała swoją głębię.
        private void SetStates(ModelMaterial material, PartPass pass)
        {
            const int noCull = 1, cullClockwise = 2;
            const int zero = 1, one = 2, sourceColor = 3, sourceAlpha = 5, inverseSourceAlpha = 6;
            const int equal = 3, lessOrEqual = 4, greaterOrEqual = 7, always = 8;
            const int alphaReference = 0x78;

            var alpha = material.Alpha;
            var isLayer = pass is PartPass.Fading or PartPass.Mirror; // Kładzie się na głębi, którą ta część już zapisała.
            _device.Set(RenderState.ColorWrite, pass == PartPass.Depth ? 0 : 15);
            _device.Set(RenderState.Cull, material.IsTwoSided ? noCull : cullClockwise);
            _device.Set(RenderState.DepthCompare, material.Kind == MaterialKind.Sky ? always : alpha == MaterialAlpha.Decal || isLayer ? equal : lessOrEqual);
            _device.Set(RenderState.DepthWrite, !isLayer && alpha is MaterialAlpha.Opaque or MaterialAlpha.Test or MaterialAlpha.OverlayWithDepth ? 1 : 0);
            _device.Set(RenderState.AlphaTest, alpha == MaterialAlpha.Test && !isLayer ? 1 : 0);
            _device.Set(RenderState.AlphaReference, alphaReference);
            _device.Set(RenderState.AlphaCompare, greaterOrEqual);
            _device.Set(RenderState.Blend, !isLayer && alpha is MaterialAlpha.Opaque or MaterialAlpha.Test ? 0 : 1);
            var (source, target) = material.Kind == MaterialKind.Tracks ? (zero, sourceColor)
                : (sourceAlpha, material.IsAdditive && pass != PartPass.Mirror ? one : inverseSourceAlpha);
            _device.Set(RenderState.SourceBlend, source);
            _device.Set(RenderState.TargetBlend, target);
        }

        // H5-Render: docs/pseudocode/shaders.md §2, VA 009ADFC0
        private void SetTexture(int sampler, ModelTexture? texture, ComObject missing)
        {
            const int wrap = 1, clamp = 3;
            _device.SetTexture(sampler, texture is null ? missing : GetTexture(texture, () => _device.CreateTexture(texture.Levels)));
            _device.Set(sampler, SamplerState.AddressU, texture is { WrapX: true } ? wrap : clamp);
            _device.Set(sampler, SamplerState.AddressV, texture is { WrapY: true } ? wrap : clamp);
            SetFilters(sampler, linearMip: true);
        }

        private void SetPlainTexture(int sampler, ComObject texture)
        {
            const int clamp = 3;
            _device.SetTexture(sampler, texture);
            _device.Set(sampler, SamplerState.AddressU, clamp);
            _device.Set(sampler, SamplerState.AddressV, clamp);
            SetFilters(sampler, linearMip: false);
        }

        // H5-Render: docs/pseudocode/shaders.md §5, VA 00898C70
        /// <returns>Fałsz, gdy światło nie ma obrazu otoczenia, więc lustra nie mają czego odbijać.</returns>
        private bool SetEnvironment(SceneLight light)
        {
            if (light.Environment is not { Count: 6 } faces)
                return false;
            _device.SetTexture(4, GetTexture(faces, () => _device.CreateCube([.. new[] { 0, 3, 1, 4, 2, 5 }.Select(index => faces[index].Levels)])));
            SetFilters(4, linearMip: false);
            return true;
        }

        private void SetFilters(int sampler, bool linearMip)
        {
            const int point = 1, linear = 2;
            _device.Set(sampler, SamplerState.Magnify, linear);
            _device.Set(sampler, SamplerState.Minify, linear);
            _device.Set(sampler, SamplerState.Mip, linearMip ? linear : point);
        }

        /// <summary>Wysyła teksturę na kartę przy pierwszym użyciu i trzyma ją tam tak długo, jak model.</summary>
        private ComObject GetTexture(object key, Func<ComObject> create)
        {
            if (!_textures.TryGetValue(key, out var texture))
            {
                texture = create();
                _modelObjects.Add(texture);
                _textures.Add(key, texture);
            }
            return texture;
        }

        /// <summary>Wczytuje modele, których nie było w poprzednim obrazie, i przesuwa ich wierzchołki do bieżącej pozy.</summary>
        private void Show(PosedModel[] scene)
        {
            var isNew = !scene.Select(item => item.Model).SequenceEqual(_scene.Select(item => item.Model), ReferenceEqualityComparer.Instance);
            if (isNew)
                Load([.. scene.SelectMany(item => item.Model.Parts)]);
            var at = 0;
            for (var i = 0; i < scene.Length; i++)
            {
                var (parts, place, pose) = (scene[i].Model.Parts, scene[i].Place, scene[i].Pose);
                if (isNew || place != _scene[i].Place || pose.Bones != _scene[i].Pose.Bones)
                    foreach (var part in _parts.AsSpan(at, parts.Count))
                        part.Move(pose.Bones, place);
                at += parts.Count;
            }
            _scene = scene;
        }

        private void Load(ModelPart[] content)
        {
            ReleaseModel();
            _parts = [.. content.Select(part =>
            {
                var buffers = new PartBuffers(_device, part);
                _modelObjects.Add(buffers);
                return buffers;
            })];
            _content = content;
        }

        private void ReleaseModel()
        {
            foreach (var item in _modelObjects)
                item.Dispose();
            _modelObjects.Clear();
            _textures.Clear();
            (_scene, _content, _parts) = ([], [], []);
        }
    }

    /// <summary>Wszystko, co jest rysowane w jednej klatce, poza cząsteczkami. Trzy listy tej samej długości.</summary>
    private sealed record FrameParts(ModelPart[] Content, PartBuffers[] Buffers, float[] Opacity);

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
