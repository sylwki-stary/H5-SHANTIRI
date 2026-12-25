using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Składa model z części. Punktem wyjścia jest oryginał z gry albo wersja z moda, której kopię ma zestaw: złożony wygląd to scena, w której zamiast wymienionych trójkątów są siatki
/// użytkownika. Do plików gry zamienia ją ten sam importer co modele z Blendera, więc nietknięte trójkąty zachowują bajty z gry.
/// </summary>
internal sealed class ModelWorkshop : IModelWorkshop
{
    // Rozsunięte części mają być osobno, ale nadal w obrazie.
    private const float SpreadDistance = 0.22f;
    private const float BrushSize = 0.1f;

    private readonly ResourceLibrary _game, _clean;
    private readonly ResourceLibrary _base; // Oryginały, a przy zestawie od wersji z moda także jej pliki.
    private readonly IReadOnlyDictionary<string, byte[]>? _copied;
    private readonly Dictionary<string, byte[]> _copies = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, byte[]> _original;
    private readonly ExchangeSource _source;
    private readonly KitMesh _mesh;
    private readonly string _folder;
    private readonly IAnimator _animator;
    private readonly Func<byte[], TextureImage>? _decode;
    private readonly float _size;
    private readonly Lazy<GltfScene> _scene;
    private readonly Lock _lock = new();
    private readonly Dictionary<(ModelMaterial, Vector3), ModelMaterial> _tints = [];
    private readonly Dictionary<string, (DateTime Time, ReadyPart Part)> _ready = [];
    private readonly Dictionary<string, (ReadyPart Part, KitPart Known, byte[] Cut, PlacedPart Placed)> _placed = [];
    private readonly Lazy<(PartPlacer Placer, PartRig Rig, BodyCover Cover)> _tools;
    private readonly Dictionary<string, (ReadyPart Source, string Key, ReadyPart Part)> _dyed = [];
    private readonly Dictionary<string, RelativeModel> _relatives = [];
    private readonly Dictionary<string, (byte[] Cut, ReadyPart Part)> _borrowed = [];
    private readonly Dictionary<string, (byte[] Cut, ReadyPart Part)> _painted = [];
    private readonly Lazy<ImportedVertex[][]> _vertices;
    private (ReadyPart? Source, ReadyPart Part, Dictionary<int, TextureMap> Maps) _textures = (null, null!, []);

    public ModelWorkshop(ResourceLibrary game, ModelKit kit, string folder, IAnimator animator, Func<byte[], TextureImage>? decode)
    {
        var model = kit.Model;
        (_game, _folder, _animator, _decode) = (game, folder, animator, decode);
        _clean = ModelExchange.FindOriginal(game);
        Model = game.GetFile(model) ?? throw new InvalidDataException($"Gra nie ma już modelu {model}, dla którego powstał ten zestaw.");
        // Ruchu części nie zmieniają, więc klipy zostają z gry bez czytania.
        var source = ModelExchange.ReadGame(_clean, _clean.GetFile(model) ?? Model, out _original, _ => false);
        _copied = kit.Copy is null ? null : ReadCopy(kit.Copy);
        _base = _copied is null ? _clean : _clean.WithFiles(_copied);
        _source = _copied is null ? source : ModelExchange.ReadGame(_base, _base.GetFile(model)!, out _, _ => false);
        _mesh = new(_source.Parts);
        _size = Math.Max(1e-3f, Vector3.Distance(_source.Content.Min, _source.Content.Max));
        _tools = new(CreateTools);
        _vertices = new(() => [.. _source.Parts.Select(part => GamePiece.ReadVertices(part).ToArray())]);
        _scene = new(() => new ModelExporter(_source, animator).Export().Scene);
    }

    /// <summary>Pliki wersji modelu z moda.</summary>
    private IReadOnlyDictionary<string, byte[]> ReadCopy(string name)
    {
        if (_copies.TryGetValue(name, out var known))
            return ExchangeNotes.ReadFiles(known);
        var path = Path.Combine(_folder, name);
        return File.Exists(path) ? ExchangeNotes.ReadFiles(File.ReadAllBytes(path)) : throw new InvalidDataException($"W folderze zestawu nie ma pliku {name} z wersją modelu z moda.");
    }

    public (IReadOnlyList<KitSlot> Slots, byte[] Cut) Propose() => CutPlanner.Plan(_source, _mesh);

    public ResourceFile Model { get; }
    public string Shape => _mesh.Shape;
    public IReadOnlyList<string> Bones => [.. _source.Skeleton?.Bones.Select(bone => bone.Name) ?? []];
    public float Height => Math.Max(1e-3f, _source.Content.Max.Z - _source.Content.Min.Z);

    public KitView Show(ModelKit kit, KitLook look, float spread = 0) => Build(kit, look, spread, null);

    public KitView ShowCut(ModelKit kit, IReadOnlyList<Vector3> colors, float spread = 0)
    {
        var view = Build(kit, new(), spread, null);
        var numbers = kit.Slots.Index().ToDictionary(slot => slot.Item.Id, slot => slot.Index);
        return view with { Model = view.Model with { Parts = [.. view.Model.Parts.Zip(view.Pieces, (part, piece) => part with { Material = Tint(part.Material, colors[numbers[piece.Slot!] % colors.Count]) })] } };
    }

    /// <summary>Kolor miejsca z jasnością tekstury, żeby było widać, gdzie kończy się twarz, a zaczyna kaptur.</summary>
    private ModelMaterial Tint(ModelMaterial material, Vector3 color)
    {
        lock (_lock)
        {
            if (_tints.TryGetValue((material, color), out var known))
                return known;
            var image = material.Texture?.Levels[0] ?? new(16, 16, [.. Enumerable.Repeat<byte>(128, 16 * 16 * 4)]);
            var pixels = new byte[image.Pixels.Length];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var light = 0.45f + (image.Pixels[i] + image.Pixels[i + 1] + image.Pixels[i + 2]) / (3 * 255f);
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (Scale(color.Z * light), Scale(color.Y * light), Scale(color.X * light), 255);
            }
            return _tints[(material, color)] = new() { Texture = (material.Texture ?? new([image], true, true)) with { Levels = [new(image.Width, image.Height, pixels)] }, IsTwoSided = material.IsTwoSided, IsDynamic = material.IsDynamic };
        }

        static byte Scale(float value) => (byte)Math.Clamp(value * 255, 0, 255);
    }

    public KitView ShowPart(ModelKit kit, string? slot, string? part)
    {
        CheckShape(kit);
        var view = Finish(part is not null ? CreateOwn(slot, part, Place(kit, part), Vector3.Zero) : CreateOriginal(kit, FindSlot(kit, slot), Vector3.Zero, []));
        return view with { Bones = NameBones(view.Model.Parts.SelectMany(shown => shown.Mesh.Skin).SelectMany(ModelExporter.ReadInfluences)) };
    }

    /// <summary>Kość ma w części co najmniej taki udział. Mniejszy to ślad po wygładzaniu wag.</summary>
    private const float SmallestPull = 0.02f;

    public IReadOnlyList<ModelBone> Skeleton => field ??= _source.Skeleton is { } skeleton ? ModelBones.Find(skeleton, _source.Parts.Select(part => part.Content)) : [];

    public IReadOnlySet<string> FindBones(KitView view, Func<KitPiece, bool> isChosen) =>
        NameBones(view.Pieces.Index().Where(piece => isChosen(piece.Item)).SelectMany(piece => view.Model.Parts[piece.Index].Mesh.Skin).SelectMany(ModelExporter.ReadInfluences)).ToHashSet();

    public IReadOnlyList<KitPiece> FindPieces(KitView view, string bone)
    {
        var joint = Bones.Index().First(known => known.Item == bone).Index;
        return [.. view.Pieces.Select((piece, number) => (Piece: piece, Skin: view.Model.Parts[number].Mesh.Skin))
            .Select(part => (part.Piece, Pull: part.Skin.SelectMany(ModelExporter.ReadInfluences).Where(influence => influence.Joint == joint).Sum(influence => influence.Weight) / Math.Max(1, part.Skin.Length)))
            .Where(part => part.Pull >= SmallestPull).OrderByDescending(part => part.Pull).Select(part => part.Piece)];
    }

    private string[] NameBones(IEnumerable<GltfInfluence> influences) => _source.Skeleton is not { } skeleton ? []
        : [.. influences.GroupBy(influence => influence.Joint, influence => influence.Weight).OrderByDescending(bone => bone.Sum()).Select(bone => skeleton.Bones[bone.Key].Name)];

    public byte[] Paint(ModelKit kit, int triangle, float brush, int slot)
    {
        CheckShape(kit);
        if (kit.Slots[kit.Cut[triangle]].IsWhole || kit.Slots[slot].IsWhole)
            return kit.Cut;
        var (center, radius) = (_mesh.GetCenter(triangle), brush * BrushSize * _size);
        var cut = (byte[])kit.Cut.Clone();
        // Tylko po powierzchni, żeby pędzel na brzuchu nie malował pleców.
        var waiting = new Queue<int>([triangle]);
        var seen = new HashSet<int> { triangle };
        while (waiting.TryDequeue(out var next))
        {
            cut[next] = (byte)slot;
            foreach (var other in _mesh.Neighbors[next])
                if (Vector3.Distance(_mesh.GetCenter(other), center) <= radius && !kit.Slots[kit.Cut[other]].IsWhole && seen.Add(other))
                    waiting.Enqueue(other);
        }
        return cut;
    }

    public void Export(ModelKit kit, string? slot, string path)
    {
        CheckShape(kit);
        // W edytorze przydają się też animacje, bo na nich widać, czy część dobrze się zgina.
        var source = ModelExchange.ReadGame(_base, _source.File, out _);
        var scene = new ModelExporter(source, _animator).Export().Scene;
        var (nodes, meshes, names) = (scene.Nodes.Where(node => node.Mesh < 0).ToList(), new List<GltfMesh>(), new UniqueNames());
        foreach (var (number, item) in kit.Slots.Index())
            foreach (var group in _source.Parts.Index().GroupBy(part => part.Item.Mesh))
            {
                GltfPrimitive[] parts = [.. group.Select(part => Pick(ModelExporter.CreatePart(part.Item), FindTriangles(kit, number, part.Index))).Where(part => part.Indices.Length > 0)];
                if (parts.Length == 0)
                    continue;
                var name = names.Add((item.Id == slot ? "" : PartReader.Pattern) + ModelEdits.Clean(item.Name));
                nodes.Add(new(name, 0, GltfTransform.Identity, meshes.Count, scene.Skins.Count > 0 && parts.Any(part => part.Skin.Length > 0) ? 0 : -1));
                meshes.Add(new(name, parts));
            }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, GltfWriter.Write(scene with { Nodes = nodes, Meshes = meshes }));
    }

    public string? GuessSlot(ModelKit kit, string path)
    {
        CheckShape(kit);
        var meshes = PartReader.ReadMeshes(_source, ReadScene(path), out _);
        if (kit.Slots.FirstOrDefault(slot => meshes.Any(mesh => MaterialImporter.IsNameOf(mesh.Node, ModelEdits.Clean(slot.Name)))) is { } named)
            return named.Id;
        if (FindWhole(kit, [.. meshes.SelectMany(mesh => mesh.Vertices).SelectMany(vertex => vertex.Skin).Select(influence => influence.Joint)]) is { } whole)
            return whole.Id;
        const float enough = 0.5f;
        return kit.Slots.Index().Select(slot => (slot.Item.Id, Edge: CreateEdge(kit, slot.Index))).Where(slot => slot.Edge.Count > 0)
            .Select(slot => (slot.Id, Share: (float)slot.Edge.CountMatches(meshes) / slot.Edge.Count)).Where(slot => slot.Share >= enough).OrderByDescending(slot => slot.Share).FirstOrDefault().Id;
    }

    // Osobna siatka, na przykład broń, ma zwykle własną kość. Część, którą poruszają tylko takie kości, zastępuje tę siatkę.
    private KitSlot? FindWhole(ModelKit kit, HashSet<int> bones)
    {
        var owners = Enumerable.Range(0, _mesh.Count).GroupBy(triangle => kit.Cut[triangle])
            .Select(slot => (Slot: kit.Slots[slot.Key], Bones: slot.SelectMany(triangle => FindBones(triangle)).ToHashSet())).ToArray();
        return bones.Count == 0 ? null : owners.FirstOrDefault(owner => owner.Slot.IsWhole && bones.IsSubsetOf(owner.Bones)
            && !owners.Any(other => other.Slot != owner.Slot && other.Bones.Overlaps(bones))).Slot;
    }

    private IEnumerable<int> FindBones(int triangle)
    {
        var content = _source.Parts[_mesh.PartOf[triangle]].Content;
        return content.Skin.Length == 0 ? [] : Enumerable.Range(0, 3).Select(corner => content.Indices[_mesh.GetLocal(triangle) * 3 + corner])
            .SelectMany(vertex => ModelExporter.ReadInfluences(content.Skin[vertex])).Select(influence => influence.Joint);
    }

    public PartCheck Check(ModelKit kit, string path, string? slot, bool isPulled) => Check(kit, ReadScene(path), Path.GetFileNameWithoutExtension(path), slot, isPulled);

    private PartCheck Check(ModelKit kit, GltfScene scene, string name, string? slot, bool isPulled)
    {
        CheckShape(kit);
        var edge = slot is null ? null : CreateEdge(kit, FindSlot(kit, slot));
        var reader = new PartReader(_source, _decode);
        var part = reader.Read(scene, name, edge, isPulled, out var open);
        const string id = "nowa";
        var look = slot is null ? new KitLook { Additions = [id] } : new KitLook().Choose(slot, id);
        var bones = NameBones(part.Meshes.SelectMany(mesh => mesh.Vertices).SelectMany(vertex => vertex.Skin));
        return new(Build(kit, look, 0, part), slot, part.Meshes.Sum(mesh => mesh.Indices.Length / 3), bones, reader.Textures, edge?.Count ?? 0, open, reader.Notes)
        {
            Content = PartReader.Write(part, _scene.Value, name),
            Group = slot is null ? _tools.Value.Rig.GuessGroup(part) : null,
        };
    }

    // Części innych jednostek

    public IReadOnlyList<RelativePart> FindParts(ModelKit kit, string model, ModelCopy? copy = null)
    {
        CheckShape(kit);
        if (copy is not null)
            lock (_lock)
                _copies[copy.Name] = copy.Content;
        var relative = OpenRelative(model, copy?.Name);
        var (file, own) = (_clean.GetFile(model)!, _clean.GetFile(kit.Model)!);
        // Ulepszenie z dodatku do gry bywa zapisane pod nazwą zwykłej jednostki, tylko w innym folderze.
        var name = file.ShortName == own.ShortName ? $"{file.ShortName} ({file.Folder[(file.Folder.LastIndexOf('/') + 1)..]})" : file.ShortName;
        if (file.Path == own.Path)
            name = copy is null ? $"{file.ShortName} z gry" : file.ShortName;
        if (copy is not null)
            name += " z moda";
        return [.. relative.Split(kit, _source, _mesh).AsParallel().AsOrdered().Select(piece =>
        {
            var edge = FindEdge(kit, piece.Slot);
            var origin = new KitOrigin(model, relative.Mesh.Shape, KitOrigin.Pack(piece.Triangles)) { Copy = copy?.Name };
            var ready = relative.Build(origin.Has, name, edge, out var open);
            return new RelativePart(new(ModelKit.CreateId(), $"{piece.Name}, {name}", piece.Slot?.Id, "", ready.Meshes.Sum(mesh => mesh.Indices.Length / 3))
            {
                Origin = origin,
                Group = piece.Slot is null ? _tools.Value.Rig.GuessGroup(ready) : null,
            }, edge?.Count ?? 0, open);
        })];
    }

    public PartCheck Take(ModelKit kit, IModelWorkshop workshop, ModelKit from, string part)
    {
        var (other, known) = ((ModelWorkshop)workshop, from.FindPart(part) ?? throw new InvalidDataException("Tej części nie ma już w tamtym zestawie."));
        if (other._source.Skeleton is not { } bones || _source.Skeleton is not { } skeleton)
            throw new InvalidDataException("Części można przenosić tylko między modelami, które mają szkielet.");
        // Kolory zostają ustawieniem, żeby dało się je dalej zmieniać. Położenie i ruch liczą się na tamtym ciele, więc trafiają do siatki.
        var ready = Embed(new BoneMatch(bones, skeleton).Move(other.Place(from.WithPart(known with { Dyes = [] }), part).Part));
        var slot = known.Slot is null ? null : from.Slots.First(slot => slot.Id == known.Slot) is { IsWhole: true } whole ? kit.Slots.FirstOrDefault(slot => slot.IsWhole && slot.Name == whole.Name)
            : kit.Slots.FirstOrDefault(slot => slot.Id == known.Slot);
        return Check(kit, GltfReader.Read(PartReader.Write(ready, _scene.Value, known.Name)), known.Name, slot?.Id, isPulled: true);
    }

    public PartCheck Take(ModelKit kit, ResourceFile model)
    {
        var source = ModelExchange.ReadGame(_game, _game.GetFile(model.Path) ?? model, out _, _ => false);
        // Kości z innego szkieletu nic tu nie znaczą, więc dodatek trzyma się w całości najbliższej kości tej jednostki.
        ImportedVertex[][] vertices = [.. source.Parts.Select(part => GamePiece.ReadVertices(part).Select(vertex => vertex with { Skin = [] }).ToArray())];
        var part = GamePiece.Embed(GamePiece.Pick(source, new(source.Parts), vertices, _ => true, model.ShortName), source);
        // Materiał z gry o tej samej nazwie co w tej jednostce wyglądałby na jej własny.
        part = part with { Materials = [.. part.Materials.Select(material => material with { Name = $"{model.ShortName}_{material.Name}", Game = null })] };
        return Check(kit, GltfReader.Read(PartReader.Write(part, _scene.Value, model.ShortName)), model.ShortName, null, isPulled: false);
    }

    /// <summary>Tekstura z gry, z której korzysta część, trafia do jej pliku, bo ten model jej nie ma.</summary>
    private static ReadyPart Embed(ReadyPart part)
    {
        var (materials, images) = (part.Materials.ToArray(), part.Images.ToList());
        foreach (var (index, mesh) in part.Meshes.Index())
            if (materials[mesh.Material].Image < 0 && part.Looks[index].Texture is { } texture)
            {
                images.Add(new(materials[mesh.Material].Name, PngFile.Write(texture.Levels[0])));
                materials[mesh.Material] = materials[mesh.Material] with { Image = images.Count - 1, WrapX = texture.WrapX, WrapY = texture.WrapY, IsTwoSided = part.Looks[index].IsTwoSided };
            }
        return part with { Materials = materials, Images = images };
    }

    private RelativeModel OpenRelative(string model, string? copy)
    {
        lock (_lock)
        {
            var key = $"{model}|{copy}";
            if (_relatives.TryGetValue(key, out var known))
                return known;
            var library = copy is null ? _clean : _clean.WithFiles(ReadCopy(copy));
            var file = library.GetFile(model) ?? throw new InvalidDataException($"Gra nie ma już modelu {model}, z którego jest ta część.");
            return _relatives[key] = new(ModelExchange.ReadGame(library, file, out _, _ => false), _source, copy is not null);
        }
    }

    private CutEdge? FindEdge(ModelKit kit, KitSlot? slot) => slot is null or { IsWhole: true } ? null : CreateEdge(kit, FindSlot(kit, slot.Id));

    private ReadyPart Load(ModelKit kit, KitPart part, KitOrigin origin)
    {
        // Kopie części mają wspólny przepis, więc mają też wspólne tekstury.
        var key = $"{origin.Model}|{origin.Copy}|{part.Slot}|{Convert.ToHexString(origin.Triangles)}";
        lock (_lock)
            if (_borrowed.TryGetValue(key, out var known) && known.Cut == kit.Cut)
                return known.Part;
        var relative = OpenRelative(origin.Model, origin.Copy);
        if (relative.Mesh.Shape != origin.Shape)
            throw new InvalidDataException($"Model {origin.Model} jest w grze inny niż wtedy, gdy wzięto z niego część „{part.Name}”. Weź ją jeszcze raz.");
        var ready = relative.Build(origin.Has, part.Name, FindEdge(kit, kit.Slots.FirstOrDefault(slot => slot.Id == part.Slot)), out _);
        lock (_lock)
            _borrowed[key] = (kit.Cut, ready);
        return ready;
    }

    public ModelImport Compose(ModelKit kit, KitLook look)
    {
        CheckShape(kit);
        var scene = _scene.Value;
        var (nodes, meshes) = (scene.Nodes.Where(node => node.Mesh < 0).ToList(), new List<GltfMesh>());
        var (materials, images) = (scene.Materials.ToList(), scene.Images.ToList());
        var kept = FindKept(kit, look);
        var hidden = FindHidden(kit, look);
        foreach (var node in scene.Nodes.Where(node => node.Mesh >= 0))
        {
            // Siatki sceny są w kolejności części modelu, bo tak układa je eksport.
            var name = scene.Meshes[node.Mesh].Name;
            GltfPrimitive[] parts = [.. _source.Parts.Index().Where(part => part.Item.Name == name)
                .Select(part => Pick(ModelExporter.CreatePart(part.Item), Enumerable.Range(0, part.Item.Content.Indices.Length / 3).Where(triangle => _mesh.GetGlobal(part.Index, triangle) is var global && kept[kit.Cut[global]] && !hidden.Contains(global))))
                .Where(part => part.Indices.Length > 0)];
            if (parts.Length == 0)
                continue;
            nodes.Add(node with { Mesh = meshes.Count });
            meshes.Add(new(name, parts));
        }
        var names = new UniqueNames();
        foreach (var part in _source.Parts)
            names.Add(part.Name);
        var added = new Dictionary<(object Images, GltfMaterial Material), int>();
        foreach (var (_, id) in FindOwn(kit, look))
        {
            var (part, name) = (Uncover(Place(kit, id), hidden).Part, kit.FindPart(id)!.Name);
            int[] numbers = [.. part.Materials.Select(AddMaterial)];
            foreach (var (index, mesh) in part.Meshes.Index())
            {
                nodes.Add(new(names.Add(PartReader.NameMesh(name, index)), 0, GltfTransform.Identity, meshes.Count, scene.Skins.Count > 0 ? 0 : -1));
                meshes.Add(new(nodes[^1].Name, [PartReader.ToPrimitive(mesh, numbers[mesh.Material])]));
            }

            int AddMaterial(GltfMaterial material)
            {
                if (material is { Image: < 0, Game: null } && materials.FindIndex(known => known.Name == material.Name) is >= 0 and var known)
                    return known;
                if (added.TryGetValue((part.Images, material), out var same))
                    return same;
                added.Add((part.Images, material), materials.Count);
                materials.Add(material with { Image = material.Image < 0 ? -1 : images.Count });
                if (material.Image >= 0)
                    images.Add(part.Images[material.Image]);
                return materials.Count - 1;
            }
        }
        if (meshes.Count == 0)
            throw new InvalidDataException("Model nie ma żadnej części, a gra pustego nie wczyta.");
        // Siatka, z której nic nie zostało, znika z modelu. Animacje zostają z gry.
        var answers = _source.Parts.ToDictionary(part => $"part:{part.Name}/{_source.Materials[part.Material].Name}", _ => 0);
        var importer = new ModelImporter(_source, scene with { Nodes = nodes, Meshes = meshes, Materials = materials, Images = images, Animations = [] }, _animator, _decode, answers, isExact: true);
        return ModelExchange.CreateImport(_game, _clean, Model, _original, importer, _copied);
    }

    private void CheckShape(ModelKit kit)
    {
        if (kit.Shape != Shape || kit.Cut.Length != _mesh.Count)
            throw new InvalidDataException("Model w grze jest inny niż ten, dla którego powstał zestaw. Zmienił go mod albo inna wersja gry. Wyłącz ten mod albo utwórz nowy zestaw.");
    }

    private static int FindSlot(ModelKit kit, string? id) => kit.Slots.Index().FirstOrDefault(slot => slot.Item.Id == id, (Index: -1, Item: null!)).Index is >= 0 and var number ? number
        : throw new InvalidDataException("Tego miejsca nie ma już w zestawie.");

    private CutEdge CreateEdge(ModelKit kit, int slot) => new(_source, _mesh, kit.Cut, slot, _size);

    private static bool[] FindKept(ModelKit kit, KitLook look) => [.. kit.Slots.Select(slot => !look.Choices.TryGetValue(slot.Id, out var choice) || choice.Length > 0 && kit.FindPart(choice) is null)];

    /// <summary>Własne części wyglądu. Tych, których nie ma już w zestawie, nie bierze.</summary>
    private static IEnumerable<(string? Slot, string Part)> FindOwn(ModelKit kit, KitLook look) =>
        kit.Slots.Where(slot => look.Choices.ContainsKey(slot.Id) && kit.FindPart(look.Choices[slot.Id]) is not null).Select(slot => ((string?)slot.Id, look.Choices[slot.Id]))
            .Concat(look.Additions.Where(id => kit.FindPart(id) is not null).Select(id => ((string?)null, id)));

    /// <summary>Trójkąty z gry, które zasłaniają dodatki. Osobna siatka, na przykład broń w ręce, zostaje cała.</summary>
    private HashSet<int> FindHidden(ModelKit kit, KitLook look) =>
        [.. FindOwn(kit, look).Where(own => kit.FindPart(own.Part) is { IsAddition: true, HidesBody: true }).SelectMany(own => Place(kit, own.Part).Hidden).Where(triangle => !kit.Slots[kit.Cut[triangle]].IsWhole)];

    /// <param name="tried">Część, której nie ma jeszcze w zestawie, albo null.</param>
    private KitView Build(ModelKit kit, KitLook look, float spread, ReadyPart? tried)
    {
        CheckShape(kit);
        var kept = FindKept(kit, look);
        if (tried is not null)
            foreach (var slot in look.Choices.Keys)
                kept[FindSlot(kit, slot)] = false;
        var moves = kit.Slots.Select((_, number) => spread == 0 ? Vector3.Zero : FindMove(kit, number) * spread).ToArray();
        var pieces = new List<(ModelPart, KitPiece)>();
        var hidden = FindHidden(kit, look);
        for (var slot = 0; slot < kit.Slots.Count; slot++)
            if (kept[slot])
                pieces.AddRange(CreateOriginal(kit, slot, moves[slot], hidden));
        if (tried is not null)
            pieces.AddRange(CreateOwn(look.Choices.Keys.FirstOrDefault(), "", new(tried, Vector3.Zero), Vector3.Zero));
        else
            foreach (var (slot, id) in FindOwn(kit, look))
            {
                var part = Uncover(Place(kit, id), hidden);
                pieces.AddRange(CreateOwn(slot, id, part, slot is not null ? moves[FindSlot(kit, slot)] : spread == 0 ? Vector3.Zero
                    : FindMove(part.Part.Meshes.SelectMany(mesh => mesh.Vertices).Select(vertex => vertex.Position)) * spread * 2));
            }
        return Finish(pieces);
    }

    private static PlacedPart Uncover(PlacedPart placed, HashSet<int> hidden) => placed with { Part = GamePiece.Without(placed.Part, hidden) };

    private Vector3 FindMove(ModelKit kit, int slot) => FindMove(Enumerable.Range(0, _mesh.Count).Where(triangle => kit.Cut[triangle] == slot).Select(_mesh.GetCenter));

    /// <summary>Dokąd odsuwa się część: od środka modelu na zewnątrz.</summary>
    private Vector3 FindMove(IEnumerable<Vector3> places)
    {
        var (sum, count) = places.Aggregate((Sum: Vector3.Zero, Count: 0), (total, place) => (total.Sum + place, total.Count + 1));
        var away = count == 0 ? Vector3.Zero : sum / count - (_source.Content.Min + _source.Content.Max) / 2;
        return away * SpreadDistance * _size / Math.Max(away.Length(), 0.15f * _size);
    }

    private KitView Finish(IEnumerable<(ModelPart Part, KitPiece Piece)> pieces)
    {
        (ModelPart Part, KitPiece Piece)[] all = [.. pieces];
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var vertex in all.SelectMany(piece => piece.Part.Mesh.Vertices))
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        if (all.Length == 0)
            (min, max) = (_source.Content.Min, _source.Content.Max);
        return new(new(Model.Name, [.. all.Select(piece => piece.Part)], min, max, []) { Skeleton = _source.Skeleton }, [.. all.Select(piece => piece.Piece)]);
    }

    private int[] FindTriangles(ModelKit kit, int slot, int part) =>
        [.. Enumerable.Range(0, _source.Parts[part].Content.Indices.Length / 3).Where(triangle => kit.Cut[_mesh.GetGlobal(part, triangle)] == slot)];

    private IEnumerable<(ModelPart, KitPiece)> CreateOriginal(ModelKit kit, int slot, Vector3 move, HashSet<int> hidden)
    {
        foreach (var (index, part) in _source.Parts.Index())
        {
            int[] triangles = [.. FindTriangles(kit, slot, index).Where(triangle => !hidden.Contains(_mesh.GetGlobal(index, triangle)))];
            if (triangles.Length == 0)
                continue;
            int[] corners = [.. triangles.SelectMany(triangle => Enumerable.Range(triangle * 3, 3)).Select(corner => (int)part.Content.Indices[corner])];
            var used = Compact(corners, out var indices);
            var mesh = new MeshPart([.. used.Select(vertex => part.Content.Vertices[vertex]).Select(vertex => vertex with { Position = vertex.Position + move })],
                [.. indices.Select(vertex => (ushort)vertex)], part.Content.Skin.Length == 0 ? [] : [.. used.Select(vertex => part.Content.Skin[vertex])]);
            yield return (new(mesh, _source.Materials[part.Material].Look) { MeshName = part.Name }, new(kit.Slots[slot].Id, null, [.. triangles.Select(triangle => _mesh.GetGlobal(index, triangle))]));
        }
    }

    private IEnumerable<(ModelPart, KitPiece)> CreateOwn(string? slot, string id, PlacedPart placed, Vector3 move)
    {
        var part = placed.Part;
        foreach (var (index, mesh) in part.Meshes.Index())
        {
            var built = PartBuilder.Build(mesh, [], [.. Enumerable.Repeat(-1, mesh.Indices.Length)], _source.Skeleton is not null, out _);
            yield return (new(built.ToMeshPart(move), part.Looks[index]) { MeshName = PartReader.NameMesh(id, index) }, new(slot, id, []) { Center = placed.Center });
        }
    }

    public KitPlace Snug(ModelKit kit, string part)
    {
        CheckShape(kit);
        return _tools.Value.Placer.Snug(LoadMirrored(kit, part), kit.FindPart(part)!.Place);
    }

    public KitPlace MoveToBone(ModelKit kit, string part)
    {
        CheckShape(kit);
        var ((placer, rig, _), known) = (_tools.Value, kit.FindPart(part)!);
        return known.Motion.Bone is { } bone ? placer.MoveTo(LoadMirrored(kit, part), known.Place, rig.FindPlace(bone)) : known.Place;
    }

    private ReadyPart LoadMirrored(ModelKit kit, string id) => kit.FindPart(id) is { IsMirrored: true } ? _tools.Value.Rig.Mirror(Load(kit, id)) : Load(kit, id);

    /// <summary>Część po poprawce położenia z zestawu.</summary>
    private PlacedPart Place(ModelKit kit, string id)
    {
        var (part, known) = (Load(kit, id), kit.FindPart(id)!);
        if (part.Meshes.Count == 0)
            return new(part, Vector3.Zero); // Pędzel zabrał temu miejscu wszystkie trójkąty.
        lock (_lock)
            if (_placed.TryGetValue(id, out var last) && last.Part == part && last.Known == known && last.Cut == kit.Cut)
                return last.Placed;
        var (placer, rig, cover) = _tools.Value;
        var placed = placer.Place(LoadMirrored(kit, id), known.Place, known.Slot is { } slot && !known.Place.IsOriginal ? CreateEdge(kit, FindSlot(kit, slot)).Places : []);
        if (known.IsAddition)
        {
            if (known.HidesBody)
                placed = placed with { Hidden = cover.FindHidden(placed.Part) };
            placed = placed with { Part = rig.Bind(placed.Part, known.Motion) };
        }
        if (known.Dyes.Count > 0)
        {
            var dyed = Dye(known, part);
            placed = placed with { Part = placed.Part with { Materials = dyed.Materials, Images = dyed.Images, Looks = dyed.Looks } };
        }
        lock (_lock)
            _placed[id] = (part, known, kit.Cut, placed);
        return placed;
    }

    /// <summary>Zmiana kolorów trwa dłużej niż ustawianie, więc wynik zostaje na następny raz. Egzemplarze w tych samych kolorach mają wspólne tekstury.</summary>
    private ReadyPart Dye(KitPart known, ReadyPart part)
    {
        var key = $"{known.File}|{string.Join('|', known.Dyes)}";
        lock (_lock)
            if (_dyed.Values.FirstOrDefault(item => item.Key == key && item.Source == part) is { Part: { } same })
            {
                _dyed[known.Id] = (part, key, same);
                return same;
            }
        var (open, maps) = OpenTextures(part);
        var dyed = PartDyer.Dye(part, open, maps, known.Dyes);
        lock (_lock)
            _dyed[known.Id] = (part, key, dyed);
        return dyed;
    }

    /// <summary>Część z obrazami z gry i mapy jej tekstur. Przy mieszaniu koloru są potrzebne raz za razem, więc ostatnie zostają.</summary>
    private (ReadyPart Part, Dictionary<int, TextureMap> Maps) OpenTextures(ReadyPart part)
    {
        lock (_lock)
            if (_textures.Source == part)
                return (_textures.Part, _textures.Maps);
        var open = GamePiece.Embed(part, _source);
        var maps = PartDyer.CreateMaps(open);
        lock (_lock)
            _textures = (part, open, maps);
        return (open, maps);
    }

    public IReadOnlyList<PartColor> FindColors(ModelKit kit, string part, TextureSpot? spot = null)
    {
        var (open, maps) = OpenTextures(Load(kit, part));
        return PartDyer.FindColors(open, maps, spot);
    }

    public IReadOnlyList<PartFragment> FindFragments(ModelKit kit, string part)
    {
        var (open, maps) = OpenTextures(Load(kit, part));
        return PartDyer.FindFragments(open, maps, [.. kit.FindPart(part)!.Dyes.Select(dye => dye.Spot).OfType<TextureSpot>()]);
    }

    public TextureSpot FindSpot(ModelKit kit, string part, KitView view, int number, int triangle)
    {
        var (ready, mesh, piece) = (Load(kit, part), view.Model.Parts[number].Mesh, view.Pieces[number]);
        // Własna część ma siatki w kolejności z pliku, a po oryginalnej widać tylko, z którego jest materiału.
        var index = piece.Part is not null ? view.Pieces.Take(number).Count(other => other.Part == piece.Part) : ready.Looks.Index().FirstOrDefault(look => look.Item == view.Model.Parts[number].Material).Index;
        var center = Enumerable.Range(triangle * 3, 3).Aggregate(Vector2.Zero, (sum, corner) => sum + mesh.Vertices[mesh.Indices[corner]].Texture) / 3;
        return PartDyer.CreateSpot(ready.Meshes[Math.Min(index, ready.Meshes.Count - 1)].Material, center);
    }

    public PartFragment? FindFragment(ModelKit kit, string part, IReadOnlyList<PartFragment> fragments, TextureSpot spot)
    {
        if (!OpenTextures(Load(kit, part)).Maps.TryGetValue(spot.Material, out var map) || map.Find(new Vector2(spot.X, spot.Y)) is not (>= 0 and var wanted))
            return null;
        return fragments.FirstOrDefault(fragment => fragment.Spot.Material == spot.Material && map.Find(new Vector2(fragment.Spot.X, fragment.Spot.Y)) == wanted);
    }

    public string GuessGroup(ModelKit kit, string part) => _tools.Value.Rig.GuessGroup(Place(kit, part).Part);

    public string? FindBone(ModelKit kit, string part) =>
        NameBones(Place(kit, part).Part.Meshes.SelectMany(mesh => mesh.Vertices).SelectMany(vertex => vertex.Skin)).FirstOrDefault();

    public string? FindBone(KitView view, int part, int triangle)
    {
        var mesh = view.Model.Parts[part].Mesh;
        return mesh.Skin.Length == 0 ? null : NameBones(mesh.Indices.Skip(triangle * 3).Take(3).SelectMany(vertex => ModelExporter.ReadInfluences(mesh.Skin[vertex]))).FirstOrDefault();
    }

    /// <summary>Ciało z gry, do którego przylegają części. Siatka z własną kością, na przykład broń w ręce, do niego nie należy.</summary>
    private (PartPlacer, PartRig, BodyCover) CreateTools()
    {
        var meshes = _source.Parts.GroupBy(part => part.Mesh)
            .Select(mesh => (Parts: mesh.ToArray(), Bones: mesh.SelectMany(part => part.Content.Skin).SelectMany(ModelExporter.ReadInfluences).Select(influence => influence.Joint).ToHashSet())).ToArray();
        var body = meshes.Where(mesh => mesh.Bones.Count != 1 || meshes.Any(other => other.Parts != mesh.Parts && other.Bones.Overlaps(mesh.Bones))).ToArray();
        var corners = (body.Length > 0 ? body : meshes).SelectMany(mesh => mesh.Parts).SelectMany(part => part.Content.Indices.Select(index => (part.Content, Index: (int)index))).ToArray();
        var surface = new BodySurface([.. corners.Select(corner => corner.Content.Vertices[corner.Index]).Select(vertex => (vertex.Position, vertex.Normal))]);
        return (new(surface), new(surface, [.. corners.Select(corner => corner.Content.Skin.Length == 0 ? [] : ModelExporter.ReadInfluences(corner.Content.Skin[corner.Index]).ToArray())], _source.Skeleton), new(_source.Parts, _mesh, surface.Size));
    }

    private ReadyPart Load(ModelKit kit, string id)
    {
        var part = kit.FindPart(id) ?? throw new InvalidDataException("Tej części nie ma już w zestawie.");
        if (part.IsPainted)
            return LoadPainted(kit, part);
        if (part.Origin is { } origin)
            return Load(kit, part, origin);
        var path = Path.Combine(_folder, part.File);
        lock (_lock)
        {
            var time = File.GetLastWriteTimeUtc(path);
            if (_ready.TryGetValue(part.File, out var known) && known.Time == time)
                return known.Part;
            if (!File.Exists(path))
                throw new InvalidDataException($"W folderze zestawu nie ma pliku części „{part.Name}” ({part.File}).");
            var ready = new PartReader(_source, _decode).Load(File.ReadAllBytes(path));
            _ready[part.File] = (time, ready); // Kopie części czytają ten sam plik, więc mają też wspólne tekstury.
            return ready;
        }
    }

    /// <summary>Część z gry według obecnego cięcia. Kolory dokłada dopiero <see cref="Place"/>.</summary>
    private ReadyPart LoadPainted(ModelKit kit, KitPart part)
    {
        lock (_lock)
            if (_painted.TryGetValue(part.Slot!, out var known) && known.Cut == kit.Cut)
                return known.Part;
        var slot = FindSlot(kit, part.Slot);
        var ready = GamePiece.Pick(_source, _mesh, _vertices.Value, triangle => kit.Cut[triangle] == slot, part.Name);
        lock (_lock)
            _painted[part.Slot!] = (kit.Cut, ready);
        return ready;
    }

    // Edytor może jeszcze trzymać otwarty plik.
    private static GltfScene ReadScene(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[file.Length];
        file.ReadExactly(content);
        return GltfReader.Read(content);
    }

    /// <summary>Wybrane trójkąty i tylko te wierzchołki, których używają.</summary>
    private static GltfPrimitive Pick(GltfPrimitive part, IEnumerable<int> triangles)
    {
        var used = Compact([.. triangles.SelectMany(triangle => Enumerable.Range(triangle * 3, 3)).Select(corner => part.Indices[corner])], out var indices);
        return new(Take(part.Positions), Take(part.Normals), Take(part.Texture), Take(part.Texture2), Take(part.Skin), indices, part.Material);

        T[] Take<T>(T[] values) => values.Length == 0 ? [] : [.. used.Select(vertex => values[vertex])];
    }

    /// <summary>Używane wierzchołki w dotychczasowej kolejności i trójkąty z nowymi numerami.</summary>
    private static int[] Compact(int[] corners, out int[] indices)
    {
        int[] used = [.. corners.Distinct().Order()];
        var numbers = used.Index().ToDictionary(vertex => vertex.Item, vertex => vertex.Index);
        indices = [.. corners.Select(corner => numbers[corner])];
        return used;
    }
}
