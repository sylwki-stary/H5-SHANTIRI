using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <summary>Składa jedno piętro mapy przygody: teren, wodę, skały i ustawione obiekty.</summary>
// H5-Render: docs/pseudocode/terrain.md, docs/pseudocode/adventure-scene.md
internal sealed class MapReader(ResourceLibrary library)
{
    // Tyle trwa pasek odtwarzania mapy. Sama mapa nie ma długości, a jej ruch i tak się powtarza.
    private const float Duration = 60;

    // Kamera mapy bierze liczby z pliku autoexec_a2.cfg, którego badania nie widziały. Pole widzenia i granice (odległość od 10 do 70,
    // pochylenie od -55 do -30) podają tylko poradniki graczy, więc są prawdopodobne. Odległość i pochylenie w tych granicach wybrał podgląd.
    // H5-Render: docs/pseudocode/camera-motion.md (mission_camera_limits)
    private const float CameraDistance = 45, CameraPitch = -50, CameraFieldOfView = 50;

    private const string SeaMaterial = "_(Material)/dev/Test/Malkovsky/Water.(Material).xdb", MirrorMaterial = "_(Material)/dev/ReflectiveWater.xdb",
        SurfMaterial = "_(Material)/dev/Test/Malkovsky/Surf.(Material).xdb";
    private const int NamesShown = 3;

    private readonly ModelReader _models = new(library, isOnMap: true);
    private readonly HashSet<string> _problems = [];
    private readonly HashSet<string> _missingObjects = [];
    private Vector4[]? _playerColors;

    /// <summary>Pusta animacja, dzięki której zegar mapy idzie. Ruch mają same obiekty.</summary>
    public static AnimationContent Animation { get; } = new(new("", Duration, 0, [], [], []), 1, 0, []);

    public static bool IsMap(ResourceObject source) => source.Type == "AdvMapDesc";

    /// <param name="underground">Które piętro pokazać, gdy mapa ma dwa.</param>
    public ModelContent Read(ResourceObject source, string name, bool underground)
    {
        var hasSurface = source.Flag("HasSurface", true);
        var hasTwoFloors = hasSurface && source.Flag("HasUnderground");
        underground = hasTwoFloors ? underground : !hasSurface;
        var field = source.Find(underground ? "UndergroundTerrainFileName" : "GroundTerrainFileName");
        if (field?.Link?.File is not { } file)
            throw new InvalidDataException("Gra nie ma pliku z terenem tej mapy.");
        var terrain = library.Read(file, bytes => Terrain.Read(bytes, underground));

        var looks = new MapLooks(library, _models);
        var objects = ReadObjects(source, terrain, looks, underground ? 1 : 0);
        foreach (var item in objects)
            foreach (var (x, y) in item.Holes)
                terrain.Cover(x, y, item.IsWaterBased);
        terrain.MarkSolidSides();

        var tiles = ReadTiles(terrain);
        var mesher = new GroundMesher(terrain, CreateLayers(tiles));
        TerrainTiles.Add(mesher, terrain, ReadWater(source.Flag("ReflectiveWater") ? MirrorMaterial : SeaMaterial, "morza"));
        var surf = Surf.Create(terrain);
        if (surf.Vertices.Length > 0 && ReadWater(SurfMaterial, "przyboju") is { } wave)
            mesher.Add(surf.Vertices, surf.Indices, wave);
        new Crags(terrain, ReadModel, ReadCustomWalls(underground)).Add(mesher);
        foreach (var item in objects)
            AddToGround(mesher, item);

        var ground = CreateGround([.. mesher.Finish()]);
        var props = new List<PlacedModel> { new(ground, Matrix4x4.Identity) };
        var actors = new List<SceneActor>();
        foreach (var item in objects)
        {
            if (item.Look.Model is { } model && item.Look.Motion is null)
                props.Add(new(model, item.Place) { Outline = item.Outline, Source = item.Source });
            else if (item.Look.Model is { } moving)
                actors.Add(new(moving, item.Look.Motion) { Place = item.Place, Outline = item.Outline, Source = item.Source });
            if (item.Look.Effect is { } effect)
                actors.Add(effect with { Place = item.Place, Source = item.Source });
        }

        actors.AddRange(new MapLife(library, looks, terrain).Create(source, surf.Shores));

        var (min, max) = (ground.Min, ground.Max);
        foreach (var (model, place) in props.Skip(1).Concat(actors.Where(actor => actor.Model.Parts.Count > 0 && actor.Route is null).Select(actor => new PlacedModel(actor.Model, actor.Place))))
        {
            var center = Vector3.Transform((model.Min + model.Max) / 2, place);
            var reach = new Vector3(Vector3.TransformNormal(model.Max - model.Min, place).Length() / 2);
            (min, max) = (Vector3.Min(min, center - reach), Vector3.Max(max, center + reach));
        }

        var middle = new Vector2(terrain.Width, terrain.Height);
        // Środek podziemi jest często litą skałą, na której nic nie widać. Podgląd zaczyna więc od najbliższego obiektu.
        if (underground && objects.Count > 0)
            middle = objects.Select(item => new Vector2(item.Place.M41, item.Place.M42)).MinBy(place => Vector2.DistanceSquared(place, middle));
        var camera = new SceneCamera(new(middle, terrain.Sample(middle).Full), CameraDistance, 0, CameraPitch, SceneReader.FindHeightAngle(CameraFieldOfView));
        var scene = new SceneContent(actors, [.. objects.SelectMany(item => item.Lights)], camera, ReadLight(source, underground))
        {
            Props = props,
            IsMap = true,
            HasTwoFloors = hasTwoFloors,
            Marks = [.. objects.Where(item => item.Look.Model is null || item.Look.Ground.Count > 0).Select(item => new SceneMark(item.Source!, item.Place.Translation, [.. TurnGround(item)]))],
            Sounds = MapSounds.Find(terrain, tiles, [.. objects.Where(item => item.Sound is not null).Select(item => new PlacedSoundLink(item.Sound!, item.Place.Translation, IsAlwaysPlaced: true))]),
        };
        if (_missingObjects.Count > 0)
            _problems.Add($"Nie odczytano wyglądu obiektów: {string.Join(", ", _missingObjects.Take(NamesShown))}"
                + (_missingObjects.Count > NamesShown ? $" i jeszcze {_missingObjects.Count - NamesShown}." : "."));
        return new(name, [], min, max, [.. _problems, .. looks.Problems, .. _models.Problems]) { Scene = scene };
    }

    /// <param name="Turn">Obrót w radianach.</param>
    /// <param name="Holes">Pola, na których grunt albo morze rysuje sam obiekt.</param>
    private sealed record MapObject(MapLook Look, Matrix4x4 Place, float Turn, IReadOnlyList<(int X, int Y)> Holes, IReadOnlyList<PointLight> Lights)
    {
        public bool IsWaterBased { get; init; }
        public Vector4? Outline { get; init; }
        public ResourceField? Sound { get; init; }
        public SceneObject? Source { get; init; }
    }

    // Kolejne wiersze tabeli to gracz neutralny, a po nim gracze od pierwszego. Założenie: obrys mają wszystkie obiekty poza ozdobami,
    // bo badania mówią tylko o obiektach interaktywnych. H5-Render: docs/pseudocode/adventure-screen-code.md §6, VA 0058F680 i 0058F850
    private Vector4? FindOutline(ResourceObject source, ResourceObject shared)
    {
        if (shared.Type == "AdvMapStaticShared")
            return null;
        if (shared.Type != "AdvMapHeroShared")
            return OutlineColors.Object;
        _playerColors ??= library.Files.FirstOrDefault(file => file.Name == "PlayerColourSchemes.xdb") is { } table && SceneReader.TryRead(() => library.ReadObject(table)) is { } found
            ? [.. found.Items("objects").Select(row => SceneReader.Part(row, "obj") is { } look && SceneReader.Part(look, "Color") is { } color
                ? new Vector4(Number(color, "x"), Number(color, "y"), Number(color, "z"), Number(color, "w")) : default)] : [];
        return _playerColors.ElementAtOrDefault(ObjectLook.FindOwner(source)) is var own && own.LengthSquared() >= 0.001f ? own : OutlineColors.NeutralHero;

        static float Number(ResourceField color, string name) => FieldValues.ToNumber(SceneReader.Part(color, name));
    }

    private List<MapObject> ReadObjects(ResourceObject source, Terrain terrain, MapLooks looks, int floor)
    {
        var result = new List<MapObject>();
        var outside = 0;
        var known = new Dictionary<string, (ResourceObject? Shared, ResourceField? Sound)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, field) in source.Items("objects").Index().Where(item => SceneReader.IsSet(item.Item)))
        {
            if (SceneReader.TryRead(() => library.ReadObject(field)) is not { } item)
            {
                _missingObjects.Add(SceneReader.FileOf(field));
                continue;
            }
            if ((int)item.Number("Floor") != floor || item.Find("Shared") is not { } sharedField || !SceneReader.IsSet(sharedField))
                continue; // Obiekt bez wspólnego opisu nie ma wyglądu.
            var key = sharedField.Link is { } link ? $"{link.Path}#{link.ObjectId}" : $"#{item.GetHashCode()}";
            if (!known.TryGetValue(key, out var description))
            {
                var found = SceneReader.TryRead(() => library.ReadObject(sharedField));
                known.Add(key, description = (found, found is null ? null : MapSounds.Find(library, found)));
            }
            var (shared, sound) = description;
            var look = shared is null ? null : SceneReader.TryRead(() => looks.Read(item, shared, key));
            if (shared is null || look is null)
                _missingObjects.Add(SceneReader.FileOf(sharedField));
            else if (Place(item, shared, look, terrain) is var placed && IsFarOutside(placed.Place.Translation, terrain))
                outside++;
            else
                result.Add(placed with { Outline = FindOutline(item, shared), Sound = sound, Source = new(index + 1, field) });
        }
        if (outside > 0)
            _problems.Add($"Podgląd pomija obiekty, które stoją daleko poza mapą: {outside}.");
        return result;
    }

    // Jedna z map gry ma trzy kępy trawy trzy miliardy pól dalej. Przez nie cała mapa byłaby za mała, żeby ją zobaczyć.
    // Granica jest wyborem podglądu: obiekt liczy się, dopóki stoi nie dalej od brzegu niż wynosi bok mapy.
    private static bool IsFarOutside(Vector3 place, Terrain terrain)
    {
        var (width, height) = (2 * terrain.Width, 2 * terrain.Height);
        return !(place.X >= -width && place.X <= 2 * width && place.Y >= -height && place.Y <= 2 * height);
    }

    // Pole ma 2 jednostki, a obiekt stoi na jego środku. H5-Render: docs/pseudocode/terrain.md §3, VA 00A42F60; docs/pseudocode/adventure-floors.md (wysokość)
    // Dwa założenia, bo badania tego nie rozstrzygają: obiekt z WaterBased stoi najniżej na powierzchni morza,
    // a grunt pod obiektem nie jest dociskany, choć gra zna takie pole.
    private static MapObject Place(ResourceObject source, ResourceObject shared, MapLook look, Terrain terrain)
    {
        var position = source.Vector("Pos");
        var turn = source.Number("Rot");
        var place = new Vector2(2 * position.X + 1, 2 * position.Y + 1);
        var height = terrain.FindStand(place);
        if (shared.Flag("WaterBased"))
            height = Math.Max(height, Terrain.SeaHeight);

        // H5-Render: docs/pseudocode/adventure-treasures.md, VA 00A80000 (skala)
        var scale = source.Number("ScalePercent", 100) is var percent and > 0 ? percent / 100 : 1;
        var rotation = source.Flag("TerrainAligned") || shared.Flag("TerrainAligned") ? Tilt(terrain.Sample(place).Slope, turn) : Matrix4x4.CreateRotationZ(turn);
        var matrix = Matrix4x4.CreateScale(scale) * rotation * Matrix4x4.CreateTranslation(new(place, height + position.Z));

        var (sin, cos) = SnapTurn(turn);
        return new(look, matrix, turn,
        [
            .. from tile in shared.Items("holeTiles")
               let x = FieldValues.ToNumber(SceneReader.Part(tile, "x"))
               let y = FieldValues.ToNumber(SceneReader.Part(tile, "y"))
               select ((int)MathF.Round(position.X + x * cos - y * sin), (int)MathF.Round(position.Y + x * sin + y * cos)),
        ],
        [
            .. from item in source.Items("pointLights")
               let light = new ResourceObject("Light", default, null, item.Fields)
               where light.Number("Radius") > 0
               select new PointLight(Vector3.Transform(light.Vector("Pos"), matrix), light.Number("Radius"), light.Vector("Color")) { IsStill = true },
        ])
        {
            IsWaterBased = shared.Flag("WaterBased"),
        };
    }

    /// <summary>Pochyla obiekt razem ze zboczem.</summary>
    // H5-Render: docs/pseudocode/adventure-scene.md §1, VA 004B5E90; nachylenie VA 00C0EBB0
    private static Matrix4x4 Tilt(Vector2 slope, float turn)
    {
        if (slope == Vector2.Zero)
            return Matrix4x4.CreateRotationZ(turn);
        var (angle, direction) = (MathF.PI / 2 - MathF.Atan2(2, slope.Length()), MathF.Atan2(slope.Y, slope.X) + MathF.PI / 2);
        return Matrix4x4.CreateRotationZ(turn - direction) * Matrix4x4.CreateRotationX(angle) * Matrix4x4.CreateRotationZ(direction);
    }

    // Grunt obraca się tylko o wielokrotność 90 stopni. H5-Render: docs/engine/14a-terrain-functions.md §4, VA 00B6D480
    private static (float Sin, float Cos) SnapTurn(float turn)
    {
        var (sin, cos) = MathF.SinCos(turn);
        return MathF.Abs(cos) <= MathF.Abs(sin) ? (sin < 0 ? -1 : 1, 0) : (0, cos < 0 ? -1 : 1);
    }

    // Wysokość obiektu się tu nie liczy: siatka leży na gruncie. H5-Render: docs/engine/14a-terrain-functions.md §7, VA 008C6480
    private static void AddToGround(GroundMesher mesher, MapObject item)
    {
        foreach (var part in TurnGround(item))
        {
            var indices = Array.ConvertAll(part.Mesh.Indices, index => (int)index);
            if (part.Material.IsGround)
                mesher.AddGround(part.Mesh.Vertices, indices, GroundSource.Object);
            else
                mesher.AddDraped(part.Mesh.Vertices, indices, part.Material, isCrag: false);
        }
    }

    /// <summary>Części, które leżą na gruncie, na swoim miejscu mapy. Wysokość jest jeszcze ta z modelu.</summary>
    private static IEnumerable<ModelPart> TurnGround(MapObject item)
    {
        var (sin, cos) = SnapTurn(item.Turn);
        return item.Look.Ground.Select(part => part with
        {
            Mesh = part.Mesh with
            {
                Vertices = Array.ConvertAll(part.Mesh.Vertices, vertex => vertex with
                {
                    Position = Turn(vertex.Position) + item.Place.Translation with { Z = 0 },
                    Normal = Turn(vertex.Normal),
                }),
            },
        });

        Vector3 Turn(Vector3 value) => new(value.X * cos - value.Y * sin, value.X * sin + value.Y * cos, value.Z);
    }

    private static ModelContent CreateGround(ModelPart[] parts)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var part in parts)
            foreach (var vertex in part.Mesh.Vertices)
                (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        return new("Teren", parts, min, max, []);
    }

    /// <summary>Warstwy od najniższej. Te same rodzaje kafelków układają się między sobą według Priority.</summary>
    // H5-Render: docs/engine/14a-terrain-functions.md §2, VA 00C0F4A0; docs/pseudocode/materials.md, VA 00B710F0 (materiał kafelka)
    private List<GroundTile> ReadTiles(Terrain terrain)
    {
        var tiles = new List<GroundTile>();
        foreach (var layer in terrain.Layers)
        {
            // W pliku jest ścieżka od głównego folderu i nazwa typu za znakiem #.
            var path = layer.Tile.Split('#')[0].TrimStart('/');
            if (library.GetFile(path) is { } file && SceneReader.TryRead(() => library.ReadObject(file)) is { } tile)
                tiles.Add(new(layer, tile, tile.Text("Type") switch
                {
                    "TT_DIRT_ROAD" or "TT_GRAVEL_ROAD" or "TT_COBBLESTONE_ROAD" => 1,
                    "TT_BIG_WATER" => 3,
                    "TT_SMALL_WATER" => 4,
                    _ => 0,
                }));
            else
                _problems.Add($"Nie odczytano kafelka terenu: {path[(path.LastIndexOf('/') + 1)..]}.");
        }
        for (var i = 0; i < tiles.Count; i++)
            for (var j = i + 1; j < tiles.Count; j++)
                if (tiles[i].Kind == tiles[j].Kind && tiles[j].Tile.Number("Priority") < tiles[i].Tile.Number("Priority"))
                    (tiles[i], tiles[j]) = (tiles[j], tiles[i]);
        return tiles;
    }

    private List<GroundLayer> CreateLayers(IReadOnlyList<GroundTile> tiles)
    {
        var result = new List<GroundLayer>();
        foreach (var (layer, tile, kind) in tiles)
            if (kind >= GroundTile.Water)
                result.Add(new(layer.Mask, ReadRiver(tile), IsWater: true));
            else if (tile.Text("Type") != "TT_NONE" && ReadTexture(tile, "Texture") is { } texture)
                result.Add(new(layer.Mask, CreateGroundMaterial(texture), IsWater: false));
        if (!result.Any(layer => !layer.IsWater))
            result.Insert(0, new([], CreateGroundMaterial(null), IsWater: false)); // Bez kafelków grunt jest szary.
        return result;
    }

    // Założenie: grunt nie rzuca cienia, bo wtedy każdy pagórek zaciemniałby sam siebie. Skały i obiekty rzucają go według swoich materiałów.
    private static ModelMaterial CreateGroundMaterial(ModelTexture? texture) => new()
    {
        Texture = texture,
        Color = texture is null ? new(0.5f) : Vector3.One,
        Alpha = MaterialAlpha.OverlayWithDepth,
        UsesVertexAlpha = true,
        CastsShadow = false,
    };

    // H5-Render: docs/engine/14a-terrain-functions.md §4, VA 00B6DF40 (woda kafelka), 00898D70 (bez materiału)
    private ModelMaterial ReadRiver(ResourceObject tile)
    {
        if (tile.Find("Material") is { } field && SceneReader.IsSet(field))
            return _models.ReadMaterial(field) with { IsFlowing = true };
        var (texture, bump) = (ReadTexture(tile, "Texture"), tile.Find("SecondTexture")?.Link?.Path);
        return new()
        {
            Texture = texture,
            // Gdy obie tekstury są tą samą, to jeden obraz, a nie arkusz klatek.
            Kind = bump is not null && bump == tile.Find("Texture")?.Link?.Path ? MaterialKind.Water : MaterialKind.AnimatedWater,
            Alpha = MaterialAlpha.Overlay,
            UsesVertexAlpha = true,
            CastsShadow = false,
            IsFlowing = true,
        };
    }

    // Tekstura gruntu powtarza się co 16 jednostek. W grze zaczyna się od nowa w każdym kawałku, co daje ten sam obraz.
    private ModelTexture? ReadTexture(ResourceObject tile, string field)
    {
        if (tile.Find(field) is not { } found || !SceneReader.IsSet(found))
            return null;
        if (ModelReader.ReadTexture(library, found) is { } texture)
            return texture with { WrapX = true, WrapY = true };
        _problems.Add($"Nie odczytano tekstury terenu: {SceneReader.FileOf(found)}.");
        return null;
    }

    // H5-Render: docs/pseudocode/water-sky.md §8, VA 00B6DF40
    private ModelMaterial? ReadWater(string path, string name)
    {
        if (library.GetFile(path) is { } file)
            return _models.ReadMaterial(new("Water", path, []) { Link = new(path, file, null, IsMissing: false) }) with { IsFlowing = true };
        _problems.Add($"Gra nie ma materiału {name}.");
        return null;
    }

    private ModelContent? ReadModel(string path)
    {
        var model = library.GetFile(path) is { } file ? SceneReader.TryRead(() => _models.Read(file.Name, library.ReadObject(file))) : null;
        if (model is null)
            _problems.Add($"Nie odczytano modelu skały: {path[(path.LastIndexOf('/') + 1)..]}.");
        return model;
    }

    // Nazwy pól są odwrotne do nazw zwykłych narożników, ale tak czyta je gra. H5-Render: docs/pseudocode/crags-shore.md §3, VA 009D5AF0
    private Dictionary<int, IReadOnlyList<ModelContent>> ReadCustomWalls(bool underground)
    {
        if (library.GetFile($"UI/CustomMapData/CustomWalls{(underground ? "" : "2")}.xdb") is not { } file || SceneReader.TryRead(() => library.ReadObject(file)) is not { } walls)
            return [];
        return new[] { (0, "Wall"), (1, "SmallCorner"), (2, "BigCorner") }.ToDictionary(kind => kind.Item1, kind => (IReadOnlyList<ModelContent>)
        [
            .. from field in walls.Items(kind.Item2)
               let model = SceneReader.TryRead(() => library.ReadObject(field) is { } found ? _models.Read(SceneReader.FileOf(field), found) : null)
               where model is not null
               select model,
        ]);
    }

    // Gra wybiera światło według pory. Podgląd bierze pierwsze z listy, a gdy jest pusta, światło całej mapy.
    private SceneLight? ReadLight(ResourceObject source, bool underground)
    {
        var field = source.Items(underground ? "UndergroundAmbientLights" : "GroundAmbientLights").FirstOrDefault(SceneReader.IsSet)
            ?? source.Find(underground ? "UndergroundAmbientLight" : "AmbientLight");
        if (field is null || !SceneReader.IsSet(field))
            return null;
        if (SceneReader.TryRead(() => library.ReadObject(field) is { } light ? LightReader.Read(library, SceneReader.FileOf(field), light) : null) is { } found)
            return found;
        _problems.Add($"Nie odczytano światła mapy: {SceneReader.FileOf(field)}.");
        return null;
    }
}
