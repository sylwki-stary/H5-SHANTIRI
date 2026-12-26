using System.Numerics;
using Shantiri.Core;
using Shantiri.Render.Device;
using static Shantiri.Render.Device.Direct3D9;

namespace Shantiri.Render.Models;

/// <summary>Rysuje jeden model razem z modelami jego efektu albo całą scenę. Pamięta ostatnie i ich tekstury, więc obracanie nie wysyła ich ponownie na kartę.</summary>
public sealed class ModelRenderer : IModelRenderer, IGraphicsOptions
{
    private readonly Lock _lock = new();
    private Session? _session;
    private bool _isDisposed;
    private volatile GraphicsSettings _settings = new();
    private volatile string? _currentCard;

    // Okno zmienia ustawienia bez czekania na obraz, który właśnie powstaje. Następny zauważy zmianę.
    public GraphicsSettings Settings { get => _settings; set => _settings = value; }

    public string? CurrentCard => _currentCard;

    public IReadOnlyList<GraphicsCard> FindCards() => [.. GraphicsCards.Find().Select(entry => entry.Card)];

    public string? TellSystem(GraphicsCard? card)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } program)
            return null;
        try
        {
            GraphicsCards.SavePreference(program, card is null ? null : GraphicsCards.FindPreference(GraphicsCards.Find(), card.Id));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return $"Nie zapisano wyboru karty w ustawieniach Windows. {e.Message}";
        }
    }

    public TextureImage Draw(ModelContent model, ModelView view)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            var settings = _settings;
            if (_session is not null && _session.Settings != settings)
                Close();
            var wasReady = _session is not null;
            try
            {
                return DrawOnce(settings);
            }
            catch (RenderException) when (wasReady)
            {
                // Karta mogła się zresetować, na przykład po aktualizacji sterownika. Próbujemy raz, od zera.
                return DrawOnce(settings);
            }
        }

        TextureImage DrawOnce(GraphicsSettings settings)
        {
            try
            {
                return (_session ??= Open(settings)).Draw(model, view);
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

    public SceneObject? Find(SceneContent scene, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect) =>
        ObjectFinder.Find(scene, camera, pose, point, aspect);

    public ModelHit? Find(ModelContent model, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect) =>
        ObjectFinder.Find(model, camera, pose, point, aspect);

    public void Dispose()
    {
        lock (_lock)
        {
            _isDisposed = true;
            Close();
        }
    }

    /// <summary>Łączy się z wybraną kartą, a gdy odmówi albo jej nie ma, z następną.</summary>
    private Session Open(GraphicsSettings settings)
    {
        var cards = GraphicsCards.Find();
        var adapters = GraphicsCards.Order(cards, settings.Card);
        for (var i = 0; ; i++)
            try
            {
                var session = new Session(settings, adapters[i]);
                _currentCard = cards.FirstOrDefault(entry => entry.Adapter == adapters[i])?.Card.Name;
                return session;
            }
            catch (RenderException) when (i < adapters.Count - 1)
            {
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

        // Zapas na kołysanie i część wysokości obrazu, od której coś warto rysować. To mniej niż punkt na dużym ekranie.
        private const float Margin = 0.5f, MinSize = 0.0005f;

        private readonly GraphicsDevice _device;
        private readonly List<ComObject> _shared = [];
        private readonly List<IDisposable> _modelObjects = [];
        private readonly Dictionary<object, ComObject> _textures = new(ReferenceEqualityComparer.Instance);
        private readonly ComObject _white, _missing, _black, _clear, _noShadow, _declaration, _vertexShader, _litVertexShader;
        private readonly ComObject _reflection, _reflectionSurface, _reflectionDepth;
        private readonly ComObject _plain, _bump, _detail, _gloss, _mirror, _transparentMirror;
        private readonly ComObject _clouds, _sky, _layeredWater, _reflectingWater, _terrain;
        private readonly ComObject _lightmapped, _lightmappedDetail, _lightmappedGloss;
        private readonly ComObject _bare, _bareLightmapped, _bareTerrain;
        private readonly ComObject _outlineVertexShader, _outline;
        private readonly SpriteRenderer _sprites;
        private readonly ShadowMap _shadowMap;
        private readonly int _samples, _maxAnisotropy, _maxSide;
        private int _anisotropy = 1; // Dla bieżącego obrazu. Jeden oznacza zwykły filtr.

        private ModelContent? _root;
        private readonly Dictionary<ModelContent, List<LoadedModel>> _models = new(ReferenceEqualityComparer.Instance);
        private PlacedPart[] _props = [];
        private Vector3 _propsMin, _propsMax;
        private Canvas? _canvas;
        private SunGlare _glare = new();

        public Session(GraphicsSettings settings, int adapter)
        {
            Settings = settings;
            _device = new(adapter);
            try
            {
                using var stream = typeof(ModelRenderer).Assembly.GetManifestResourceStream("Model.hlsl")!;
                var source = new byte[stream.Length];
                stream.ReadExactly(source);

                _samples = _device.FindSamples(settings.Smoothing);
                _maxSide = _device.FindMaxSide();
                _maxAnisotropy = _device.FindMaxAnisotropy();
                _white = Share(_device.CreateTexture([new(1, 1, [255, 255, 255, 255])]));
                _missing = Share(_device.CreateTexture([MissingPicture.Create()]));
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
                _bare = Share(_device.CreatePixelShader(source, "Bare"));
                _bareLightmapped = Share(_device.CreatePixelShader(source, "BareLightmapped"));
                _bareTerrain = Share(_device.CreatePixelShader(source, "BareTerrain"));
                _outlineVertexShader = Share(_device.CreateVertexShader(source, "OutlineVertex"));
                _outline = Share(_device.CreatePixelShader(source, "Outline"));
                _shadowMap = new(_device, source, Math.Clamp(settings.ShadowSide, ShadowMap.LeastSide, _maxSide));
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

        public GraphicsSettings Settings { get; }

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

        public TextureImage Draw(ModelContent model, ModelView view)
        {
            var (width, height) = (Math.Clamp(view.Width, 1, _maxSide), Math.Clamp(view.Height, 1, _maxSide));
            _anisotropy = view.SharpTextures ? _maxAnisotropy : 1;
            var still = new ModelPose([], [.. model.Parts.Select(_ => 1f)]);
            // Mgła, kopuła nieba, odblaski, chmury i deszcz należą do sceny. Pojedynczy model byłby za nimi gorzej widoczny.
            if (model.Scene is null || view.Surface == SurfaceView.Wires)
                view = view with { Light = view.Light with { Fog = null, SkyDome = null, SunFlares = null, Clouds = null, Rain = [] } };
            else if (view.Light.Fog is { } fog)
            {
                fog = fog with { Color = LightConstants.FindFogColor(fog, ViewTransform.Create(view.Camera, model.Min, 1, 1).Forward) };
                view = view with { Light = view.Light with { Fog = fog }, Background = fog.Color };
            }
            if (model.Scene is { IsMap: true, Camera: var start } && view.Camera.Distance - start.Distance is var farther and > 0 && view.Light.Fog is { } thick)
                // Mapę można oddalić bardziej niż w grze. Mgła zostaje wtedy taka, jaką widać z kamery gry, bo inaczej zakryłaby wszystko.
                view = view with { Light = view.Light with { Fog = thick with { Near = thick.Near + farther, Far = thick.Far + farther } } };
            // Kopuła jedzie za kamerą, ale tylko w poziomie. H5-Render: docs/engine/14b-terrain-helpers.md §5, VA 00B24720
            PosedModel[] sky = view.Light.SkyDome is { } dome
                ? [new(dome, Matrix4x4.CreateTranslation(ViewTransform.FindEye(view.Camera) * new Vector3(1, 1, 0)), new([], [.. dome.Parts.Select(_ => 1f)]))] : [];
            var posed = Show(model, [new(model, Matrix4x4.Identity, view.Pose ?? still) { Outline = OutlineColors.Object }, .. view.Pose?.Models ?? [], .. sky]);
            // Krawędzie siatki mają grubość jednego punktu, więc na większym obrazie prawie by zniknęły.
            var detail = view.ShowsEdges || view.Surface == SurfaceView.Wires ? 1 : Math.Clamp(Settings.Detail, 1, (float)_maxSide / Math.Max(width, height));
            if (_canvas is null || _canvas.Width != width || _canvas.Height != height || _canvas.WantedDetail != detail)
            {
                _canvas?.Dispose();
                _canvas = null;
                _canvas = CreateCanvas(width, height, detail);
            }

            // Smugi za bronią w każdej klatce mają inny kształt, więc leżą na karcie tylko przez chwilę.
            var trails = view.Pose?.Trails ?? [];
            var trailBuffers = new List<PartBuffers>();
            try
            {
                foreach (var trail in trails)
                    trailBuffers.Add(new(_device, trail));
                // Nieruchome są pierwsze, bo jest wśród nich grunt, a to, co na nim leży, musi być narysowane po nim.
                DrawFrame([.. _props, .. posed, .. trails.Select((trail, index) => new PlacedPart(trail, trailBuffers[index], Matrix4x4.Identity, 1))], posed.Count + trails.Count, model, view, _canvas);
            }
            finally
            {
                foreach (var buffers in trailBuffers)
                    buffers.Dispose();
            }
            var image = _canvas.Read();
            return view.IsGhostTurn ? GhostTint.Apply(image) : image;
        }

        /// <summary>Gdy karcie brakuje pamięci na najlepszy obraz, wystarczy skromniejszy.</summary>
        private Canvas CreateCanvas(int width, int height, float detail)
        {
            (float Detail, int Samples)[] choices = [.. new[] { (detail, _samples), (1, _samples), (1, Math.Min(_samples, 4)), (1, 0) }.Distinct()];
            for (var i = 0; ; i++)
                try
                {
                    return new(_device, width, height, choices[i].Samples, choices[i].Detail) { WantedDetail = detail };
                }
                catch (RenderException) when (i < choices.Length - 1)
                {
                }
        }

        /// <param name="moving">Ile ostatnich części mogło się zmienić od poprzedniego obrazu.</param>
        private void DrawFrame(PlacedPart[] parts, int moving, ModelContent model, ModelView view, Canvas canvas)
        {
            var (min, max) = (_propsMin, _propsMax);
            foreach (var part in parts.AsSpan(parts.Length - moving))
                (min, max) = (Vector3.Min(min, part.Min), Vector3.Max(max, part.Max));
            var shadow = model.Scene is null ? ShadowProjection.Create(view.Light, min, max)
                : ShadowProjection.CreateForView(view.Light, model.Min, model.Max, ViewTransform.Create(view.Camera, model.Min, 1, (float)canvas.Width / canvas.Height), view.Camera.Distance);
            foreach (var sprite in view.Pose?.Sprites ?? [])
            {
                // Deszcz i śnieg przenoszą się w okolicę kamery.
                var (place, reach) = sprite.Area is { } area ? (view.Camera.Target, area.Size.Length()) : (sprite.Position, 0);
                var radius = new Vector3(SpriteQuads.GetRadius(sprite) + reach);
                (min, max) = (Vector3.Min(min, place - radius), Vector3.Max(max, place + radius));
            }
            if (min.X > max.X)
                (min, max) = (model.Min, model.Max); // Efekt, w którym nic teraz nie widać.

            var (center, size) = ((min + max) / 2, Vector3.Distance(min, max) / 2 * 1.05f); // Zapas na kołysanie.
            var straight = ViewTransform.Create(view.Camera, center, size, (float)canvas.Width / canvas.Height);
            if (view.Surface == SurfaceView.Wires)
            {
                _device.Set(RenderState.Lighting, 0);
                _device.Set(RenderState.DepthTest, 1);
                _device.Begin(canvas.Target, canvas.Depth, new(view.Background, 1));
                _device.SetVertexConstants(0, straight.Rows);
                DrawEdges(parts, straight, view);
                DrawAllOutlines();
                _device.End();
                return;
            }

            // Na karcie nie może być naraz tekstury i rysowania na niej.
            SetPlainTexture(2, _noShadow);
            SetPlainTexture(3, _black);
            SetClouds(shadow is null ? null : view.Light.Clouds, shadow, view.Seconds);
            _device.Set(RenderState.Lighting, 0);
            _device.Set(RenderState.DepthTest, 1);
            _device.SetVertexDeclaration(_declaration);
            if (shadow is not null)
            {
                _device.SetVertexConstants(45, shadow.RowU, shadow.RowV, new(shadow.HeightScale));
                _shadowMap.Draw(parts.Where(part => shadow.Covers(part.Center, part.Half)), part =>
                {
                    var material = part.Content.Material;
                    SetTexture(0, ShadowMap.HasHoles(material) ? material.Texture : null, _white);
                    SetMotion(material, view.Seconds);
                    SetPlace(part, view.Seconds);
                    part.Buffers.Draw();
                }, kind =>
                {
                    var sprites = (view.Pose?.Sprites ?? []).Where(sprite => sprite.Shadow == kind && sprite.Area is null
                        && shadow.Covers(sprite.Position, new(SpriteQuads.GetRadius(sprite)))).ToArray();
                    _sprites.DrawShadows(sprites, ViewTransform.Create(view.Camera, model.Min, 1, 1));
                    _device.SetVertexDeclaration(_declaration);
                });
                SetPlainTexture(2, _shadowMap.Texture);
            }

            var drops = RainDrop.Create(view.Light.Rain, ViewTransform.FindEye(view.Camera), view.Seconds);
            if (FindWaterLevel(parts, straight) is { } level)
            {
                // Obraz odbicia nie zawiera samej tafli i tego, co jest pod nią. H5-Render: docs/pseudocode/lighting.md §7, VA 00C45680
                const float margin = 0.2f;
                var mirrored = ViewTransform.CreateMirrored(view.Camera, center, size, (float)canvas.Width / canvas.Height, level);
                _device.Begin(_reflectionSurface, _reflectionDepth, new(view.Background, 1));
                _device.SetClipPlane(mirrored.FindClipPlane(new(0, 0, 1, margin - level)));
                // Na mapie przygody woda odbija tylko kolor mgły i wirtualne niebo. Tak działa gra bez opcji gfx_true_water_reflection.
                // H5-Render: docs/engine/12b-light-details.md §4, VA 00C45680 i 00C44C70
                if (model.Scene is { IsMap: true })
                    DrawScene(Array.FindAll(parts, part => part.Content.Material.IsVirtualSky), [], view with { Pose = null }, mirrored, isReflection: true);
                else
                    DrawScene(parts, drops, view, mirrored, isReflection: true);
                _device.SetClipPlane(null);
                _device.End();
                SetPlainTexture(3, _reflection);
            }

            _device.Begin(canvas.Target, canvas.Depth, new(view.Background, 1));
            DrawScene(parts, drops, view, straight, isReflection: false);
            if (view.ShowsEdges)
                DrawEdges(parts, straight, view);
            DrawAllOutlines();
            if (view.Light.SunFlares is { } flares && _glare.Update(flares, straight, parts, view.Seconds) is { } quads)
                _sprites.DrawFlares(quads);
            _device.End();

            void DrawAllOutlines()
            {
                var step = model.Scene is null ? 0.03f : 0.1f;
                if (view.ShowsOutlines)
                    DrawOutlines([.. parts.Where(part => part.Outline is not null && straight.Sees(part.Center, part.Half + new Vector3(Margin)))], null, step, view.Seconds);
                if (view.Chosen is { } chosen)
                    DrawOutlines(Array.FindAll(parts, part => part.Source == chosen), OutlineColors.Chosen, step, view.Seconds);
                if (view.ChosenMesh is { } mesh && model.Scene is null)
                    DrawOutlines(Array.FindAll(parts, part => part.Content.MeshName == mesh), OutlineColors.Chosen, step, view.Seconds);
            }
        }

        // Jedna płaszczyzna służy wszystkim widocznym taflom: średnia po ich wierzchołkach. Gra bierze same widoczne wierzchołki,
        // a tutaj liczą się wszystkie z części, którą choć trochę widać. H5-Render: docs/engine/12b-light-details.md §4, VA 00C45680
        private static float? FindWaterLevel(PlacedPart[] parts, ViewTransform view)
        {
            var (sum, count) = (0.0, 0);
            foreach (var part in parts.Where(part => part.Opacity > 0 && IsReflecting(part.Content.Material) && view.Sees(part.Center, part.Half + new Vector3(Margin))))
            {
                var level = part.Content.Material.WaterLevel;
                foreach (var vertex in part.Buffers.Moved)
                    sum += MathF.Abs(level) > 1e-12f ? level : Vector3.Transform(vertex.Position, part.Place).Z;
                count += part.Buffers.Moved.Length;
            }
            return count == 0 ? null : (float)(sum / count);
        }

        // Tafla z zerową siłą odbicia byłaby niewidoczna. Podgląd pokazuje ją wtedy bez odbicia, jak gra z wyłączonym odbiciem wody.
        private static bool IsReflecting(ModelMaterial material) => material is { Kind: MaterialKind.ReflectingWater, DielMirror: > 0 };

        private void DrawScene(PlacedPart[] all, IReadOnlyList<RainDrop> drops, ModelView view, ViewTransform transform, bool isReflection)
        {
            var light = LightConstants.Create(view.Light);
            _sprites.Prepare(FindVisible(view.Pose?.Sprites ?? [], transform), drops, transform, view.Light.Particles);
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
            // Powiększenie nieba nie zgadza się z jego pudełkiem, więc niebo jest rysowane zawsze.
            var parts = Array.FindAll(all, part => part.Content.Material.Kind == MaterialKind.Sky
                || transform.Sees(part.Center, part.Half + new Vector3(Margin)) && transform.FindSize(part.Center, part.Half.Length()) > MinSize);
            var centers = Array.ConvertAll(parts, part => part.Center);
            (PlacedPart? Part, PartPass Pass) last = default;
            foreach (var (index, pass) in DrawOrder.SortParts(Array.ConvertAll(parts, part => part.Content), centers, Array.ConvertAll(parts, part => part.Opacity), transform.Forward))
            {
                var part = parts[index];
                var (content, material) = (part.Content, part.Content.Material);
                if (isReflection && IsReflecting(material) || pass == PartPass.Mirror && (!hasEnvironment || IsBare(material, view)))
                    continue;
                // Cząsteczki i części przezroczyste są w grze w jednej kolejce, od najdalszych.
                if (material.Alpha == MaterialAlpha.Transparent && _sprites.DrawFartherThan(DrawOrder.GetDepth(part.Center, transform.Forward)))
                {
                    UseModelShader();
                    last = default;
                }
                var lights = material.IsSelfLit ? [] : LightConstants.FindLights(pointLights, part.Min, part.Max, content.Lightmap is not null);
                if (lights.Length > 0)
                {
                    _device.SetVertexConstants(12, LightConstants.CreateLitPart(part.Center, part.Half, content.Mesh.Skin.Length > 0));
                    _device.SetVertexConstants(13, LightConstants.CreatePoints(lights, view.Light.PointLights));
                }
                _device.SetVertexShader(lights.Length > 0 ? _litVertexShader : _vertexShader);
                // Ta sama część często stoi w wielu miejscach po kolei. Jej materiał jest już wtedy ustawiony.
                if (last.Part is null || last.Pass != pass || !ReferenceEquals(last.Part.Content, content) || last.Part.Opacity != part.Opacity)
                    SetMaterial(content, part.Opacity, pass, light, hasEnvironment, view);
                last = (part, pass);
                SetPlace(part, view.Seconds);
                if (material.Alpha == MaterialAlpha.Transparent)
                    part.Buffers.Sort(Vector3.TransformNormal(transform.Forward, Matrix4x4.Transpose(part.Place)));
                part.Buffers.Draw();
            }
            _sprites.DrawRest();

            void UseModelShader() => _device.SetVertexDeclaration(_declaration);
        }

        /// <summary>Czy podgląd pokazuje tę część bez tekstury. Świecące dodatki, woda i niebo są samą teksturą, więc zostają.</summary>
        private static bool IsBare(ModelMaterial material, ModelView view) => view.Surface == SurfaceView.Plain
            && material is { Texture: not null, IsAdditive: false, IsMark: false, Kind: MaterialKind.Generic or MaterialKind.Terrain };

        /// <summary>Krawędzie trójkątów: na powierzchni tylko te od strony kamery, a bez niej wszystkie.</summary>
        private void DrawEdges(PlacedPart[] parts, ViewTransform transform, ModelView view)
        {
            const int one = 2, inverseSourceAlpha = 6, lessOrEqual = 4, always = 8, wires = 2, solid = 3, noCull = 1, cullClockwise = 2;
            const float bias = 3e-4f; // Część zakresu głębi.
            var isAlone = view.Surface == SurfaceView.Wires;
            var strength = isAlone ? 0.35f : 0.55f; // Bez powierzchni widać też krawędzie z tyłu, więc nakładają się na siebie.
            _device.SetVertexDeclaration(_declaration);
            _device.SetVertexShader(_outlineVertexShader);
            _device.SetPixelShader(_outline);
            _device.SetVertexConstants(55, new Vector4(0));
            _device.SetPixelConstants(0, new Vector4(view.EdgeColor, 1) * strength);
            // Krawędź leży dokładnie na powierzchni, więc bez przesunięcia w stronę kamery byłaby poszarpana. Jest ono w macierzy,
            // bo ustawienie D3DRS_DEPTHBIAS nie na każdym sterowniku działa dla linii.
            _device.SetVertexConstants(2, transform.Rows[2] - transform.Rows[3] * bias);
            SetTexture(0, null, _white);
            _device.Set(RenderState.Fill, wires);
            _device.Set(RenderState.DepthCompare, isAlone ? always : lessOrEqual);
            _device.Set(RenderState.DepthWrite, 0);
            _device.Set(RenderState.AlphaTest, 0);
            _device.Set(RenderState.ColorWrite, 15);
            _device.Set(RenderState.Blend, 1);
            _device.Set(RenderState.SourceBlend, one);
            _device.Set(RenderState.TargetBlend, inverseSourceAlpha);
            foreach (var part in parts)
            {
                var material = part.Content.Material;
                if (part.Opacity <= 0 || material.IsMark && !isAlone || material.Kind is MaterialKind.Sky or MaterialKind.Clouds || !transform.Sees(part.Center, part.Half + new Vector3(Margin))
                    || transform.FindSize(part.Center, part.Half.Length()) <= MinSize)
                    continue;
                _device.Set(RenderState.Cull, isAlone || material.IsTwoSided ? noCull : cullClockwise);
                _device.SetVertexConstants(49, new Vector4(0, material.Zoom, 0, 0));
                SetMotion(material, view.Seconds);
                SetPlace(part, view.Seconds);
                part.Buffers.Draw();
            }
            _device.Set(RenderState.Fill, solid);
            _device.SetVertexConstants(2, transform.Rows[2]);
        }

        // Najpierw wszystkie obiekty zaznaczają w szablonie swój kształt, a potem powłoki kładą kolor tylko poza nim.
        // H5-Render: docs/engine/13a-effect-functions.md, VA 008F71B0; grubość: ui_combat_hilight_radius i ui_adventure_hilight_radius
        // Dwa założenia, bo badania tego nie rozstrzygają: obrys widać także zza przeszkód, a powłoka barwi każdy punkt tylko raz.
        private void DrawOutlines(PlacedPart[] parts, Vector4? color, float step, float seconds)
        {
            const int one = 2, inverseSourceAlpha = 6, always = 8, greater = 5, keep = 1, replace = 3, bodyMark = 255;
            const float strength = 0.08f;
            parts = Array.FindAll(parts, part => part.Opacity > 0 && part.Content.Material is { Kind: not MaterialKind.Sky, Alpha: MaterialAlpha.Opaque or MaterialAlpha.Test or MaterialAlpha.Transparent });
            if (parts.Length == 0)
                return;
            _device.ClearStencil();
            _device.SetVertexDeclaration(_declaration);
            _device.SetVertexShader(_outlineVertexShader);
            _device.SetPixelShader(_outline);
            _device.Set(RenderState.DepthCompare, always);
            _device.Set(RenderState.DepthWrite, 0);
            _device.Set(RenderState.AlphaTest, 0);
            _device.Set(RenderState.Blend, 1);
            _device.Set(RenderState.SourceBlend, one);
            _device.Set(RenderState.TargetBlend, inverseSourceAlpha);
            _device.Set(RenderState.StencilTest, 1);
            _device.Set(RenderState.StencilPass, replace);
            _device.Set(RenderState.StencilCompare, always);
            _device.Set(RenderState.ColorWrite, 0);
            Draw(bodyMark, 0);
            _device.Set(RenderState.StencilCompare, greater);
            _device.Set(RenderState.ColorWrite, 15);
            for (var shell = 2; shell < 10; shell++)
                Draw(shell, shell * step);
            _device.Set(RenderState.StencilPass, keep);
            _device.Set(RenderState.StencilTest, 0);

            void Draw(int mark, float shift)
            {
                _device.Set(RenderState.StencilReference, mark);
                _device.SetVertexConstants(55, new Vector4(shift));
                foreach (var part in parts)
                {
                    var material = part.Content.Material;
                    _device.Set(RenderState.Cull, material.IsTwoSided ? 1 : 2);
                    _device.SetPixelConstants(0, (color ?? part.Outline!.Value) * strength);
                    _device.SetVertexConstants(49, new Vector4(0, material.Zoom, 0, 0));
                    SetTexture(0, ShadowMap.HasHoles(material) ? material.Texture : null, _white);
                    SetMotion(material, seconds);
                    SetPlace(part, seconds);
                    part.Buffers.Draw();
                }
            }
        }

        // Na mapie jest mnóstwo ognisk i dymów, a widać naraz kilka. Deszcz i śnieg jadą za kamerą, więc zostają.
        private static IReadOnlyList<ParticleSprite> FindVisible(IReadOnlyList<ParticleSprite> sprites, ViewTransform view) =>
            [.. sprites.Where(sprite => sprite.Area is not null || SpriteQuads.GetRadius(sprite) is var radius && view.Sees(sprite.Position, new(radius)) && view.FindSize(sprite.Position, radius) > MinSize)];

        private void SetMaterial(ModelPart part, float opacity, PartPass pass, LightConstants light, bool hasEnvironment, ModelView view)
        {
            var material = part.Material;
            // Krycie zanikającej części mnoży też jej kolor, więc w połowie drogi jest ciemniejsza. Osobna droga części AM_TRANSPARENT
            // i materiałów specjalnych nie jest pod tym względem opisana, więc zakładamy, że tam działa tylko samo krycie.
            // H5-Render: docs/pseudocode/materials.md („Jak wygląda część w trakcie zanikania”), VA 00899720
            var color = material.Color * (material.Kind == MaterialKind.Generic && material.Alpha != MaterialAlpha.Transparent ? opacity : 1);
            _device.SetVertexConstants(10, new Vector4(light.Back(material), 0), new(color, material.IsSelfLit ? 1 : 0));
            _device.SetVertexConstants(49, new Vector4(material.UsesVertexAlpha ? 1 : 0, material.Zoom, material.Kind == MaterialKind.Surf ? 1 : 0, TextureMotion.FindSurfTime(material, view.Seconds)));
            SetStates(material, pass);

            // Bez tekstury zwykły materiał i woda dostają białą, a pozostałe nic. Karta czyta wtedy z tafli krycie 1.
            // H5-Render: docs/pseudocode/water-sky.md §4 (tafla). Dla nieba, chmur, gruntu i śladów to założenie.
            SetTexture(0, material.Texture, material.Kind switch
            {
                _ when material.IsTextureMissing => _missing,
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
            if (pass != PartPass.Mirror && IsBare(material, view))
                (shader, extra) = (material.Kind == MaterialKind.Terrain ? _bareTerrain : part.Lightmap is null ? _bare : _bareLightmapped, null);
            SetTexture(1, extra, _white);
            SetTexture(5, part.Lightmap, _white);
            _device.SetPixelShader(shader);
            _device.SetPixelConstants(0, new Vector4(LightConstants.GlossWeights(material.SpecFactor), 0));
            // Próg testu przezroczystości się nie zmienia, więc część z dziurami pojawia się dopiero przy kryciu 0,47.
            _device.SetPixelConstants(2, new(material.DetailScale), new Vector4(opacity));
            _device.SetPixelConstants(6, new Vector4(material.DielMirror, material.MetalMirror, 0, 0));
            // Materiał, który dodaje kolor do tła, znika we mgle do czerni, więc jej nie rozjaśnia.
            // H5-Render: docs/pseudocode/materials.md (mieszanie i mgła), VA 00899350
            var fog = view.Light.Fog is { } found && material.IsInFog ? new Vector4(material.IsAdditive && pass != PartPass.Mirror ? Vector3.Zero : found.Color, 1) : default;
            _device.SetPixelConstants(7, fog, new(color, 0));
            SetMotion(material, view.Seconds);
        }

        private void SetMotion(ModelMaterial material, float seconds)
        {
            _device.SetPixelConstants(4, TextureMotion.Create(material, seconds));
            _device.SetVertexConstants(48, TextureMotion.CreateSway(material, seconds));
        }

        private void SetPlace(PlacedPart part, float seconds)
        {
            _device.SetVertexConstants(51, part.GetRows());
            if (part.Content.Material.WindSpeed is not null)
                _device.SetVertexConstants(48, TextureMotion.CreateSway(part.Content.Material, seconds, part.FindWindPhase()));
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

        // Obraz chmur powtarza się co 50 jednostek i płynie wzdłuż osi mapy cienia. Po 100 sekundach ruch zaczyna się od nowa.
        // H5-Render: index/historical_reports/SHANTIRI_NATIVE_DEEP_04_2026-12-11.md §8, VA 00C463BA
        private void SetClouds(ModelTexture? clouds, ShadowProjection? shadow, float seconds)
        {
            SetTexture(6, clouds, _white);
            if (clouds is not null && shadow is not null)
                _device.SetPixelConstants(10, shadow.FindCloudPlace(seconds));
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

        // Filtr anizotropowy gra włącza dopiero przy gfx_anisotropic_filter większym od 1, a domyślnie jest 1.
        // Powiększanie zostaje liniowe, bo nie każda karta umie tu więcej, a obraz jest taki sam.
        // H5-Render: docs/pseudocode/shaders.md §2, VA 009ADFC0
        private void SetFilters(int sampler, bool linearMip)
        {
            const int point = 1, linear = 2, anisotropic = 3;
            var isSharp = linearMip && _anisotropy > 1;
            _device.Set(sampler, SamplerState.Magnify, linear);
            _device.Set(sampler, SamplerState.Minify, isSharp ? anisotropic : linear);
            if (isSharp)
                _device.Set(sampler, SamplerState.MaxAnisotropy, _anisotropy);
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

        /// <summary>Wczytuje modele, których nie było w poprzednim obrazie, i ustawia je w bieżącej pozie.</summary>
        private List<PlacedPart> Show(ModelContent root, PosedModel[] scene)
        {
            var models = scene.Select(item => item.Model).ToHashSet(ReferenceEqualityComparer.Instance);
            if (root != _root || models.Count != _models.Count || !_models.Keys.All(models.Contains))
                Load(root, scene);
            foreach (var copy in _models.Values.SelectMany(copies => copies))
                copy.IsTaken = false;

            var result = new List<PlacedPart>();
            foreach (var item in scene)
            {
                var parts = FindCopy(item.Model, item.Pose.Bones).Parts;
                for (var i = 0; i < parts.Length; i++)
                    result.Add(new(item.Model.Parts[i], parts[i], item.Place, item.Pose.Opacity[i], item.Outline, item.Source));
            }
            return result;
        }

        /// <summary>Modele w tej samej pozie mają wspólne dane, a w różnych osobne.</summary>
        private LoadedModel FindCopy(ModelContent model, Matrix4x4[] bones)
        {
            var copies = _models[model];
            var copy = copies.Find(copy => copy.Bones == bones || copy.Bones.Length + bones.Length == 0) ?? copies.Find(copy => !copy.IsTaken);
            if (copy is null)
                copies.Add(copy = Load(model));
            copy.IsTaken = true;
            if (copy.Bones != bones)
                foreach (var part in copy.Parts)
                    part.Move(bones);
            copy.Bones = bones;
            return copy;
        }

        private void Load(ModelContent root, PosedModel[] scene)
        {
            ReleaseModel();
            foreach (var item in scene)
                if (!_models.ContainsKey(item.Model))
                    _models.Add(item.Model, [Load(item.Model)]);

            // Te same części leżą obok siebie, żeby rzadziej zmieniać materiał.
            var props = new List<PlacedPart>();
            foreach (var group in (root.Scene?.Props ?? []).GroupBy(prop => prop.Model, ReferenceEqualityComparer.Instance))
            {
                var (model, parts) = ((ModelContent)group.Key!, Load((ModelContent)group.Key!).Parts);
                for (var i = 0; i < parts.Length; i++)
                    props.AddRange(group.Select(prop => new PlacedPart(model.Parts[i], parts[i], prop.Place, 1, prop.Outline, prop.Source)));
            }
            _props = [.. props];
            foreach (var part in props)
                (_propsMin, _propsMax) = (Vector3.Min(_propsMin, part.Min), Vector3.Max(_propsMax, part.Max));
            _root = root;
        }

        private LoadedModel Load(ModelContent model) => new([.. model.Parts.Select(part =>
        {
            var buffers = new PartBuffers(_device, part);
            _modelObjects.Add(buffers);
            return buffers;
        })]);

        private void ReleaseModel()
        {
            foreach (var item in _modelObjects)
                item.Dispose();
            _modelObjects.Clear();
            _textures.Clear();
            _models.Clear();
            _glare = new();
            (_root, _props, _propsMin, _propsMax) = (null, [], new(float.MaxValue), new(float.MinValue));
        }
    }

    /// <summary>Model na karcie, w jednej pozie.</summary>
    private sealed class LoadedModel(PartBuffers[] parts)
    {
        public PartBuffers[] Parts { get; } = parts;
        public Matrix4x4[] Bones { get; set; } = [];

        /// <summary>Ktoś już używa tej pozy w bieżącym obrazie.</summary>
        public bool IsTaken { get; set; }
    }

    /// <summary>Obrazy potrzebne do narysowania klatki o jednej wielkości.</summary>
    private sealed class Canvas : IDisposable
    {
        private readonly List<ComObject> _surfaces = [];
        private readonly GraphicsDevice _device;
        private readonly ComObject? _large; // Duży obraz po wygładzeniu. Null, gdy powstaje od razu w wielkości okna.
        private readonly ComObject _resolved, _readable;
        private readonly bool _isResized;

        public Canvas(GraphicsDevice device, int width, int height, int samples, float detail)
        {
            (_device, Width, Height, _isResized) = (device, width, height, detail > 1);
            var (drawnWidth, drawnHeight) = ((int)MathF.Ceiling(width * detail), (int)MathF.Ceiling(height * detail));
            try
            {
                Target = Keep(device.CreateRenderTarget(drawnWidth, drawnHeight, samples));
                Depth = Keep(device.CreateDepth(drawnWidth, drawnHeight, samples));
                _large = detail > 1 && samples > 0 ? Keep(device.CreateRenderTarget(drawnWidth, drawnHeight, 0)) : null;
                _resolved = Keep(device.CreateRenderTarget(width, height, 0));
                _readable = Keep(device.CreateReadableSurface(width, height));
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

        /// <summary>O jaki obraz prosił podgląd. Karta mogła mieć za mało pamięci i dostał skromniejszy.</summary>
        public float WantedDetail { get; init; }

        public TextureImage Read()
        {
            if (_large is not null)
                _device.Copy(Target, _large, isResized: false);
            _device.Copy(_large ?? Target, _resolved, _isResized);
            return _device.Read(_resolved, _readable, Width, Height);
        }

        public void Dispose()
        {
            foreach (var surface in _surfaces)
                surface.Dispose();
        }
    }
}
