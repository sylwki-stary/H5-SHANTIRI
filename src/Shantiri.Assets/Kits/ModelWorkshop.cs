using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using Shantiri.Assets.Content;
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

    /// <summary>Dalej niż tyle wielkości modelu pędzel przeskakuje na inną powierzchnię.</summary>
    private const float StrokeReach = 0.15f;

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
    private readonly Dictionary<string, (ReadyPart Source, string Key, ReadyPart Part)> _covered = [], _dyed = [], _layered = [], _decorated = [];
    private readonly ConditionalWeakTable<ReadyPart, EmbeddedPart> _embedded = []; // Suwak materiału zmienia go wiele razy, a obrazy są wciąż te same.
    private readonly ConcurrentDictionary<string, TextureImage> _pictures = new(StringComparer.OrdinalIgnoreCase); // Nazwa pliku ma w sobie skrót treści.
    private readonly ConditionalWeakTable<byte[], ReadyPart> _tried = []; // Według treści z LibraryPiece.
    private readonly PictureCache _textureFiles = new();
    private readonly Dictionary<string, RelativeModel> _relatives = [];
    private readonly Dictionary<string, (byte[] Cut, ReadyPart Part)> _borrowed = [];
    private readonly Dictionary<string, (byte[] Cut, ReadyPart Part)> _painted = [];
    private readonly Lazy<ImportedVertex[][]> _vertices;
    private readonly Lazy<BodyShape> _shape;
    private readonly Lazy<UnitFiles> _units;
    private readonly Lazy<UnitMoves> _moves;
    private readonly Lazy<ModelContent> _unchanged;
    private (ReadyPart? Source, ReadyPart Part, Dictionary<int, TextureMap> Maps) _textures = (null, null!, []);
    private (ReadyPart? Part, byte[]? Removed, PieceFinder? Finder) _pieces;
    private (PaintStroke Stroke, ReadyPart Part)? _stroke;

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
        _shape = new(() => new(_source.Skeleton, _size));
        _units = new(() => new(game, _clean, Model));
        _moves = new(() => new(game, _clean, Model, _source.Skeleton, animator, _units.Value, ReadFile));
        _unchanged = new(() => (_clean.GetFile(model) ?? Model) is var file && _clean.ReadModel(file, _clean.ReadObject(file)) is { } content ? content
            : throw new InvalidDataException($"Nie da się pokazać oryginału modelu {model}."));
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
    public ModelContent Original => _unchanged.Value;
    public string Shape => _mesh.Shape;
    public IReadOnlyList<string> Bones => [.. _source.Skeleton?.Bones.Select(bone => bone.Name) ?? []];
    public float Height => Math.Max(1e-3f, _source.Content.Max.Z - _source.Content.Min.Z);

    public KitView Show(ModelKit kit, KitLook look, float spread = 0, KitMark? mark = null)
    {
        var view = Build(kit, look, spread, []);
        if (mark is null)
            return view;
        var pieces = view.Model.Parts.Zip(view.Pieces).SelectMany(piece => piece.Second.Part == mark.Part && (mark.Part is not null || piece.Second.Slot == mark.Slot) ? Mark(piece.First, piece.Second, mark) : [piece]).ToArray();
        return new(view.Model with { Parts = [.. pieces.Select(piece => piece.First)] }, [.. pieces.Select(piece => piece.Second)]);
    }

    /// <summary>Dzieli część podglądu na wyróżnioną i resztę.</summary>
    private IEnumerable<(ModelPart First, KitPiece Second)> Mark(ModelPart part, KitPiece piece, KitMark mark)
    {
        foreach (var isMarked in new[] { false, true })
        {
            int[] triangles = [.. Enumerable.Range(0, piece.Numbers.Length).Where(triangle => mark.Triangles.Contains(piece.Numbers[triangle]) == isMarked)];
            if (triangles.Length == 0)
                continue;
            var used = Compact([.. triangles.SelectMany(triangle => Enumerable.Range(triangle * 3, 3)).Select(corner => (int)part.Mesh.Indices[corner])], out var indices);
            var mesh = new MeshPart([.. used.Select(vertex => part.Mesh.Vertices[vertex])], [.. indices.Select(vertex => (ushort)vertex)], part.Mesh.Skin.Length == 0 ? [] : [.. used.Select(vertex => part.Mesh.Skin[vertex])]);
            yield return (part with { Mesh = mesh, Material = isMarked ? Tint(part.Material, mark.Color) : part.Material }, piece with
            {
                Triangles = piece.Triangles.Length == 0 ? [] : [.. triangles.Select(triangle => piece.Triangles[triangle])],
                Numbers = [.. triangles.Select(triangle => piece.Numbers[triangle])],
            });
        }
    }

    public KitView ShowCut(ModelKit kit, IReadOnlyList<Vector3> colors, float spread = 0)
    {
        var view = Build(kit, new(), spread, []);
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
        var view = Finish(part is not null ? CreateOwn(slot, part, Place(kit, part), Vector3.Zero, KitProportions.Original) : CreateOriginal(kit, FindSlot(kit, slot), Vector3.Zero, [], KitProportions.Original));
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
        return GuessSlot(kit, PartReader.ReadMeshes(_source, ReadScene(path), out _));
    }

    private string? GuessSlot(ModelKit kit, IReadOnlyList<ImportedPart> meshes)
    {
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
        var reader = new PartReader(_source, _decode, _textureFiles);
        var part = reader.Read(scene, name, edge, isPulled, out var open);
        var bones = NameBones(part.Meshes.SelectMany(mesh => mesh.Vertices).SelectMany(vertex => vertex.Skin));
        return new(Build(kit, new(), 0, [(slot, part)]), slot, part.Meshes.Sum(mesh => mesh.Indices.Length / 3), bones, reader.Textures, edge?.Count ?? 0, open, reader.Notes)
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
        // Malowanie leży na nich, więc razem z nim także kolory zostają w teksturze na stałe.
        var ready = Embed(new BoneMatch(bones, skeleton).Move(other.Place(from.WithPart(known with { Dyes = known.HasLayers ? known.Dyes : [], Finish = KitFinish.Original }), part).Part));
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

    // Biblioteka

    /// <summary>Część pliku, która rusza się z taką częścią kości całej jednostki, to cały model.</summary>
    private const float WholeShare = 0.6f;

    public bool IsFitting(IReadOnlyList<LibraryBone> bones) => _source.Skeleton is { } own && AssetReader.ToSkeleton(bones) is { } from && ModelDesigner.IsFitting(from, own);

    public IReadOnlyList<LibraryPiece> TakeFile(ModelKit kit, string path, string name, string kind, int? limit = null, CancellationToken cancellation = default)
    {
        CheckShape(kit);
        var scene = ReadScene(path);
        cancellation.ThrowIfCancellationRequested();
        if (limit is { } most)
            scene = SceneSimplifier.Simplify(scene, most, cancellation);
        if (IsFitting(AssetReader.FindBones(scene)))
        {
            var meshes = PartReader.ReadMeshes(_source, scene, out _);
            cancellation.ThrowIfCancellationRequested();
            if (IsWhole(meshes))
                return SplitFile(kit, scene, meshes, name, cancellation);
            var place = GuessSlot(kit, meshes);
            var own = new PartReader(_source, _decode, _textureFiles);
            var ready = own.Read(scene, name, FindEdge(kit, place), isPulled: true, out var open);
            return [CreatePiece(kit, ready, name, place, open, own.Notes)];
        }
        var reader = new PartReader(_source, _decode, _textureFiles);
        var part = reader.Read(AssetReader.Pose(scene), name, null, isPulled: false, out _);
        var fitter = new LooseFitter(_source, _mesh, _tools.Value.Placer, _tools.Value.Rig, _moves.Value.Standing, Height);
        part = fitter.Fit(part, name, kind, kit, out var slot);
        return [CreatePiece(kit, part, name, slot, 0, [.. reader.Notes.Where(note => note.IsProblem)])];
    }

    public PartCopy Save(ModelKit kit, string part)
    {
        CheckShape(kit);
        var known = kit.FindPart(part) ?? throw new InvalidDataException("Tej części nie ma już w zestawie.");
        // Krycie i świecenie zostają ustawieniem razem z połyskiem, bo inaczej liczyłyby się drugi raz.
        var ready = Embed(Place(kit.WithPart(known with { Finish = KitFinish.Original }), part).Part);
        if (ready.Meshes.Count == 0)
            throw new InvalidDataException("Ta część nie ma teraz żadnych trójkątów.");
        var slot = kit.Slots.FirstOrDefault(slot => slot.Id == known.Slot);
        var original = FindFinish(kit, part);
        var plain = PartFinisher.Describe(ModelReader.PlainMaterial);
        // Połysk i odbicia z materiału gry nie mieszczą się w pliku .glb. Krycie i świecenie z gry już w nim są.
        var finish = known.Finish.Over(new(original.Gloss != plain.Gloss ? original.Gloss : null, original.Gloss != plain.Gloss ? original.Sharpness : null, original.Mirror != plain.Mirror ? original.Mirror : null));
        // Po nazwie siatki program poznaje potem miejsce, z którego jest część.
        return new(PartReader.Write(ready, _scene.Value, slot?.Name ?? known.Name), LibraryKind.FromPart(slot, known.Group, known.Name), finish, ready.Meshes.Sum(mesh => mesh.Indices.Length / 3));
    }

    private LibraryPiece CreatePiece(ModelKit kit, ReadyPart part, string name, string? slot, int open, IReadOnlyList<ImportNote> notes)
    {
        // Części modelu łączą się według materiału, więc razem mogą mieć więcej wierzchołków, niż gra przyjmuje w jednej.
        var pieces = part.Meshes.Index().SelectMany(mesh => AssetReader.Divide(mesh.Item).Select(piece => (Mesh: piece, Look: part.Looks[mesh.Index]))).ToArray();
        part = part with { Meshes = [.. pieces.Select(piece => piece.Mesh)], Looks = [.. pieces.Select(piece => piece.Look)] };
        var content = PartReader.Write(part, _scene.Value, name);
        _tried.Add(content, part);
        return new(name, slot, slot is null ? _tools.Value.Rig.GuessGroup(part) : null, part.Meshes.Sum(mesh => mesh.Indices.Length / 3), FindEdge(kit, slot)?.Count ?? 0, open, notes, content);
    }

    /// <summary>Część z pliku. Czytanie jej z powrotem trwałoby dłużej niż złożenie modelu.</summary>
    private ReadyPart OpenPiece(LibraryPiece piece) => _tried.GetValue(piece.Content, content => new PartReader(_source, _decode, _textureFiles).Load(content));

    public KitView Try(ModelKit kit, KitLook look, IReadOnlyList<LibraryPiece> pieces) => Build(kit, look, 0,
        [.. pieces.Where(piece => piece.Slot is null).Concat(pieces.Where(piece => piece.Slot is not null).GroupBy(piece => piece.Slot).Select(group => group.Last())).Select(piece => (piece.Slot, OpenPiece(piece)))]);

    public KitView ShowPiece(LibraryPiece piece) => Finish(CreateOwn(piece.Slot, "", new(OpenPiece(piece), Vector3.Zero), Vector3.Zero, KitProportions.Original));

    public PartRenewal Renew(ModelKit kit, KitPart next)
    {
        CheckShape(kit);
        var (known, changed) = (kit.FindPart(next.Id)!, kit.WithPart(next with { Removed = [], Place = KitPlace.Original }));
        var (before, after) = (Load(kit, next.Id), Load(changed, next.Id));
        var center = PartPlacer.FindCenter(LoadMirrored(kit, next.Id));
        var renewed = new PartRenewer(before, after, _size).Move(next with { Removed = known.Removed }, out var lost);
        if (renewed.Dyes.Count > 0)
            renewed = renewed with { Dyes = PartDyer.Follow(renewed.Dyes, spot => FindColors(changed.WithPart(renewed), next.Id, spot)) };
        changed = changed.WithPart(renewed);
        return new(renewed with { Place = Recenter(changed, next.Id, known.Place, center) }, lost);
    }

    private CutEdge? FindEdge(ModelKit kit, string? slot) => FindEdge(kit, kit.Slots.FirstOrDefault(known => known.Id == slot));

    /// <summary>Czy te siatki ruszają się z większością kości, z którymi rusza się oryginał.</summary>
    private bool IsWhole(IReadOnlyList<ImportedPart> meshes)
    {
        var own = _source.Parts.SelectMany(part => part.Content.Skin).SelectMany(ModelExporter.ReadInfluences).Select(influence => influence.Joint).ToHashSet();
        var used = meshes.SelectMany(mesh => mesh.Vertices).SelectMany(vertex => vertex.Skin).Select(influence => influence.Joint).ToHashSet();
        return own.Count > 0 && own.Count(used.Contains) >= WholeShare * own.Count;
    }

    /// <summary>Dzieli model z pliku na miejsca zestawu, tak samo jak model innej jednostki.</summary>
    private LibraryPiece[] SplitFile(ModelKit kit, GltfScene scene, IReadOnlyList<ImportedPart> meshes, string name, CancellationToken cancellation)
    {
        var reader = new PartReader(_source, _decode, _textureFiles);
        var images = new SceneImages(scene, _decode);
        int[] numbers = [.. meshes.Select(mesh => mesh.Material).Distinct()];
        SourceMaterial[] materials = [.. numbers.Select((number, i) => new SourceMaterial(number < 0 ? $"bialy_{i + 1}" : scene.Materials[number].Name, i, AssetReader.CreateLook(scene, images, number), null))];
        SourcePart[] parts = [.. meshes.Index().SelectMany(mesh => AssetReader.Divide(reader.FillSkin(mesh.Item, isAddition: true)).Select((piece, i) => (Mesh: mesh, Piece: piece, Number: i))).AsParallel().AsOrdered()
            .Select(part => new SourcePart(part.Mesh.Index, part.Number, 0, part.Mesh.Item.Node, Array.IndexOf(numbers, part.Mesh.Item.Material), PartBuilder.Build(part.Piece, [], [.. Enumerable.Repeat(-1, part.Piece.Indices.Length)], isSkinned: true, out _).ToMeshPart(Vector3.Zero)))];
        cancellation.ThrowIfCancellationRequested();
        var model = new RelativeModel(new(_source, parts, materials), _source, isCopy: false);
        cancellation.ThrowIfCancellationRequested();
        return [.. model.Split(kit, _source, _mesh).AsParallel().AsOrdered().WithCancellation(cancellation).Select(piece =>
        {
            var part = $"{piece.Name}, {name}";
            var ready = model.Build(triangle => piece.Triangles[triangle], name, FindEdge(kit, piece.Slot), out var open);
            return CreatePiece(kit, ready, part, piece.Slot?.Id, open, images.Notes) with { Key = piece.Slot?.Id ?? piece.Name };
        })];
    }

    /// <summary>Tekstura z gry, z której korzysta część, trafia do jej pliku, bo ten model jej nie ma.</summary>
    private static ReadyPart Embed(ReadyPart part)
    {
        var (materials, images) = (part.Materials.ToArray(), part.Images.ToList());
        foreach (var (index, mesh) in part.Meshes.Index())
            if (materials[mesh.Material].Image < 0 && part.Looks[index].Texture is { } texture)
            {
                images.Add(new(materials[mesh.Material].Name, PackedPictures.Write(texture.Levels[0])));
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
        var ready = relative.Build(origin.Has, part.Name, FindEdge(kit, part.Slot), out _);
        lock (_lock)
            _borrowed[key] = (kit.Cut, ready);
        return ready;
    }

    public ModelImport Compose(ModelKit kit, KitLook look, Func<int, TextureImage>? drawIcon = null)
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
                .Where(part => part.Indices.Length > 0).Select(part => Reshape(part, look.Proportions))];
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
            var (part, name) = (Reshape(Uncover(Place(kit, id), hidden), look.Proportions).Part, kit.FindPart(id)!.Name);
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
        var import = _units.Value.AddTo(ModelExchange.CreateImport(_game, _clean, Model, _original, importer, _copied), kit.IsOnMap, kit.MapLimit, drawIcon);
        return _moves.Value.AddTo(import, kit, look, FindEffects(kit, look));
    }

    public ModelContent? ShowOnMap(ModelKit kit, KitLook look)
    {
        var import = Compose(kit, look with { Icon = null, Moves = [] });
        var file = import.Files.ContainsKey(MapModel.FindPath(Model.Path)) ? import.Library.GetFile(MapModel.FindPath(Model.Path)) : null;
        return file is null ? null : ((ResourceLibrary)import.Library).ReadModel(file, ((ResourceLibrary)import.Library).ReadObject(file));
    }

    // Efekty i ruch

    public IReadOnlyList<ModelAnimation> Animations => _moves.Value.Animations;
    public bool CanMove => _moves.Value.CanChange;

    public AnimationContent ShowMove(ModelKit kit, KitLook look, ModelAnimation animation)
    {
        CheckShape(kit);
        return _moves.Value.Show(animation, look.FindMove(animation.Key), FindEffects(kit, look));
    }

    public KitSound? FindSound(ModelAnimation animation, KitLoan? loan) => _moves.Value.FindSound(animation, loan);
    public void CheckRecording(byte[] file) => SoundReader.Read(file);
    public IReadOnlyList<KitLoan> FindLoans(string model) => _moves.Value.FindLoans(model);
    public IReadOnlyList<string> FindSharers(ModelKit kit, KitLook look) => _moves.Value.FindSharers(kit, look, FindOwn(kit, look).Any(own => kit.FindPart(own.Part)!.Effects.Count > 0));
    public KitEffectFacts CheckEffect(string file) => _moves.Value.Check(file);

    public KitEffect CreateEffect(ModelKit kit, string part, ResourceFile effect) =>
        _moves.Value.Placer.Fit(Place(kit, part).Part, new(ModelKit.CreateId(), effect.ShortName, effect.Path, 1), _moves.Value.FindShape(effect.Path).Height);

    /// <summary>Efekty wszystkich części wyglądu. Proporcje ciała przesuwają je razem z częścią.</summary>
    private List<PlacedEffect> FindEffects(ModelKit kit, KitLook look)
    {
        var found = new List<PlacedEffect>();
        foreach (var (_, id) in FindOwn(kit, look))
            if (kit.FindPart(id) is { Effects.Count: > 0 } known)
            {
                var part = Reshape(Place(kit, id), look.Proportions).Part;
                found.AddRange(known.Effects.Select(effect => new PlacedEffect(effect, FindPlaces(part, effect, look.Proportions))));
            }
        return found;
    }

    /// <param name="part">Część już po zmianie proporcji.</param>
    private IReadOnlyList<EffectPlace> FindPlaces(ReadyPart part, KitEffect effect, KitProportions proportions)
    {
        if (effect.Bone is null)
            return _moves.Value.Placer.Find(part, effect);
        var bone = Bones.Index().FirstOrDefault(known => known.Item == effect.Bone, (Index: -1, Item: "")).Index;
        if (bone < 0)
            return []; // Część mogła przyjść z jednostki, która ma tę kość.
        var place = _tools.Value.Rig.FindPlace(effect.Bone);
        return [_moves.Value.Placer.Pin(bone, proportions.IsOriginal ? place : _shape.Value.Move(proportions, place, Vector3.Zero, [new(bone, 1)]).Position, effect)];
    }

    public KitEffectSpot? FindEffectSpot(ModelKit kit, KitLook look, string part, KitEffect effect)
    {
        CheckShape(kit);
        var places = FindPlaces(Reshape(Place(kit, part), look.Proportions).Part, effect, look.Proportions);
        return places.Count == 0 ? null : _moves.Value.Placer.Locate(places[places.Count / 2]);
    }

    public KitUnits FindUnits() => _units.Value.Found;

    public KitPortrait? FindPortrait(KitView view, ModelPose? pose)
    {
        var slots = CutPlanner.FindBoneSlots(_source.Skeleton);
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var part in view.Model.Parts.Where(part => part.Mesh.Skin.Length > 0))
            foreach (var (number, skin) in part.Mesh.Skin.Index())
                if (ModelExporter.ReadInfluences(skin).MaxBy(influence => influence.Weight) is { Weight: > 0 } main && slots[main.Joint] == CutPlanner.Head)
                {
                    var place = part.Mesh.Vertices[number].Position;
                    if (pose is not null && main.Joint < pose.Bones.Length)
                        place = Vector3.Transform(place, pose.Bones[main.Joint]);
                    (min, max) = (Vector3.Min(min, place), Vector3.Max(max, place));
                }
        if (min.X > max.X)
            return null;
        // Proporcje jak na ikonach z gry: czubek głowy przy górnym brzegu, a pod nią ramiona. To, co z głowy zwisa, na przykład troki kaptura, nie
        // zmniejsza jej na obrazku.
        const float space = 1.4f, tallest = 1.3f, top = 0.46f;
        var width = Math.Max(max.X - min.X, max.Y - min.Y);
        var size = Math.Max(Math.Max(width, Math.Min(max.Z - min.Z, width * tallest)) * space, 1e-3f);
        return new(((min + max) / 2) with { Z = max.Z - size * top }, size);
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

    /// <param name="tried">Części, których nie ma jeszcze w zestawie, najwyżej jedna na miejsce. Bez miejsca to dodatek.</param>
    private KitView Build(ModelKit kit, KitLook look, float spread, IReadOnlyList<(string? Slot, ReadyPart Part)> tried)
    {
        CheckShape(kit);
        foreach (var slot in tried.Select(part => part.Slot).OfType<string>())
            look = look.Choose(slot, KitLook.None);
        var kept = FindKept(kit, look);
        var moves = kit.Slots.Select((_, number) => spread == 0 ? Vector3.Zero : FindMove(kit, number) * spread).ToArray();
        var pieces = new List<(ModelPart, KitPiece)>();
        var hidden = FindHidden(kit, look);
        for (var slot = 0; slot < kit.Slots.Count; slot++)
            if (kept[slot])
                pieces.AddRange(CreateOriginal(kit, slot, moves[slot], hidden, look.Proportions));
        foreach (var (slot, part) in tried)
            pieces.AddRange(CreateOwn(slot, "", new(part, Vector3.Zero), Vector3.Zero, look.Proportions));
        foreach (var (slot, id) in FindOwn(kit, look))
        {
            var part = Uncover(Place(kit, id), hidden);
            pieces.AddRange(CreateOwn(slot, id, part, slot is not null ? moves[FindSlot(kit, slot)] : spread == 0 ? Vector3.Zero
                : FindMove(part.Part.Meshes.SelectMany(mesh => mesh.Vertices).Select(vertex => vertex.Position)) * spread * 2, look.Proportions));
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

    private IEnumerable<(ModelPart, KitPiece)> CreateOriginal(ModelKit kit, int slot, Vector3 move, HashSet<int> hidden, KitProportions proportions)
    {
        var materials = new List<int>(); // W tej samej kolejności, w jakiej ma je kopia tej części z gry.
        foreach (var (index, part) in _source.Parts.Index())
        {
            var triangles = FindTriangles(kit, slot, index);
            if (triangles.Length > 0 && !materials.Contains(part.Material))
                materials.Add(part.Material);
            triangles = [.. triangles.Where(triangle => !hidden.Contains(_mesh.GetGlobal(index, triangle)))];
            if (triangles.Length == 0)
                continue;
            int[] corners = [.. triangles.SelectMany(triangle => Enumerable.Range(triangle * 3, 3)).Select(corner => (int)part.Content.Indices[corner])];
            var used = Compact(corners, out var indices);
            var vertices = part.Content.Skin.Length == 0 || proportions.IsOriginal ? [.. used.Select(vertex => part.Content.Vertices[vertex])]
                : used.AsParallel().AsOrdered().Select(vertex => Reshape(part.Content.Vertices[vertex], ModelExporter.ReadInfluences(part.Content.Skin[vertex]).ToArray(), proportions)).ToArray();
            var mesh = new MeshPart([.. vertices.Select(vertex => vertex with { Position = vertex.Position + move })],
                [.. indices.Select(vertex => (ushort)vertex)], part.Content.Skin.Length == 0 ? [] : [.. used.Select(vertex => part.Content.Skin[vertex])]);
            yield return (new(mesh, _source.Materials[part.Material].Look) { MeshName = part.Name }, new(kit.Slots[slot].Id, null, [.. triangles.Select(triangle => _mesh.GetGlobal(index, triangle))]) { Material = materials.IndexOf(part.Material) });
        }
    }

    private MeshVertex Reshape(MeshVertex vertex, GltfInfluence[] skin, KitProportions proportions)
    {
        var (position, normal) = _shape.Value.Move(proportions, vertex.Position, vertex.Normal, skin);
        return vertex with { Position = position, Normal = normal };
    }

    /// <summary>Część w innych proporcjach. Środek przesuwa się razem z nią.</summary>
    private PlacedPart Reshape(PlacedPart placed, KitProportions proportions)
    {
        if (proportions.IsOriginal || placed.Part.Meshes.Count == 0)
            return placed;
        if (placed.Grip is { } grip)
        {
            var move = _shape.Value.Move(proportions, grip.Place, Vector3.Zero, [new(grip.Bone, 1)]).Position - grip.Place;
            return placed with
            {
                Part = placed.Part with { Meshes = [.. placed.Part.Meshes.Select(mesh => mesh with { Vertices = [.. mesh.Vertices.Select(vertex => vertex with { Position = vertex.Position + move })] })] },
                Center = placed.Center + move,
            };
        }
        var before = PartPlacer.FindMiddle(placed.Part);
        var part = placed.Part with
        {
            Meshes = [.. placed.Part.Meshes.Select(mesh => mesh with { Vertices = mesh.Vertices.AsParallel().AsOrdered().Select(vertex =>
            {
                var (position, normal) = _shape.Value.Move(proportions, vertex.Position, vertex.Normal, vertex.Skin);
                return vertex with { Position = position, Normal = normal };
            }).ToArray() })],
        };
        return placed with { Part = part, Center = placed.Center + PartPlacer.FindMiddle(part) - before };
    }

    private GltfPrimitive Reshape(GltfPrimitive part, KitProportions proportions)
    {
        if (proportions.IsOriginal || part.Skin.Length == 0)
            return part;
        var moved = Enumerable.Range(0, part.Positions.Length).AsParallel().AsOrdered().Select(vertex => _shape.Value.Move(proportions, Vector3.Transform(part.Positions[vertex], ExchangeAxes.ToGame),
            part.Normals.Length == 0 ? Vector3.Zero : Vector3.TransformNormal(part.Normals[vertex], ExchangeAxes.ToGame), part.Skin[vertex])).ToArray();
        return part with
        {
            Positions = [.. moved.Select(vertex => Vector3.Transform(vertex.Position, ExchangeAxes.ToGltf))],
            Normals = part.Normals.Length == 0 ? [] : [.. moved.Select(vertex => Vector3.TransformNormal(vertex.Normal, ExchangeAxes.ToGltf))],
        };
    }

    public KitRegions Regions => _shape.Value.Regions;

    private IEnumerable<(ModelPart, KitPiece)> CreateOwn(string? slot, string id, PlacedPart own, Vector3 move, KitProportions proportions)
    {
        var placed = Reshape(own, proportions);
        var part = placed.Part;
        var stretch = FindStretch(own, proportions);
        foreach (var (index, mesh) in part.Meshes.Index())
        {
            var built = PartBuilder.Build(mesh, [], [.. Enumerable.Repeat(-1, mesh.Indices.Length)], _source.Skeleton is not null, out _);
            yield return (new(built.ToMeshPart(move), part.Looks[index]) { MeshName = PartReader.NameMesh(id, index) }, new(slot, id, []) { Material = mesh.Material, Center = placed.Center, Stretch = stretch, Numbers = mesh.Numbers.Length == 0 ? [] : [.. built.Sources.Select(triangle => mesh.Numbers[triangle])] });
        }
    }

    /// <summary>Proporcje przesuwają każdy wierzchołek według jego kości, więc dla całej części liczą się średnie wagi.</summary>
    private Matrix4x4 FindStretch(PlacedPart placed, KitProportions proportions)
    {
        if (proportions.IsOriginal || placed.Grip is not null)
            return Matrix4x4.Identity;
        var weights = placed.Part.Meshes.SelectMany(mesh => mesh.Vertices).SelectMany(vertex => vertex.Skin).GroupBy(influence => influence.Joint, influence => influence.Weight)
            .Select(bone => new GltfInfluence(bone.Key, bone.Sum())).ToArray();
        var total = weights.Sum(bone => bone.Weight);
        if (total <= 0)
            return Matrix4x4.Identity;
        GltfInfluence[] skin = [.. weights.Select(bone => bone with { Weight = bone.Weight / total })];
        var (step, center) = (_size * 0.01f, Move(Vector3.Zero));
        var (x, y, z) = (Find(Vector3.UnitX), Find(Vector3.UnitY), Find(Vector3.UnitZ));
        return new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);

        Vector3 Find(Vector3 axis) => (Move(axis * step) - center) / step;

        Vector3 Move(Vector3 away) => _shape.Value.Move(proportions, placed.Center + away, Vector3.Zero, skin).Position;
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
        if (known.Motion.Bone is not { } bone)
            return known.Place;
        var ready = LoadMirrored(kit, part);
        if (known.IsAddition)
            return placer.MoveTo(ready, known.Place, rig.FindPlace(bone));
        // Miecz przeniesiony środkiem do drugiej ręki tkwiłby w dłoni ostrzem, więc liczy się miejsce, za które trzymała go dotychczasowa kość.
        if (NameBones(ready.Meshes.SelectMany(mesh => mesh.Vertices).SelectMany(vertex => vertex.Skin)).FirstOrDefault() is not { } own)
            return known.Place;
        var hold = Vector3.Transform(rig.FindPlace(own), known.Place.WithMove(Vector3.Zero).CreateMatrix(PartPlacer.FindCenter(ready)));
        return known.Place.WithMove(rig.FindPlace(bone) - hold);
    }

    /// <summary>Część bez usuniętych kawałków, po właściwej stronie ciała.</summary>
    private ReadyPart LoadMirrored(ModelKit kit, string id)
    {
        var known = kit.FindPart(id)!;
        var part = Reshape(kit, known, Trim(known, Load(kit, id)));
        return known.IsMirrored ? _tools.Value.Rig.Mirror(part) : part;
    }

    /// <summary>Część w zmienionym kształcie. Przy krawędzi cięcia zostaje taka sama, żeby nie zrobiła się szpara.</summary>
    private ReadyPart Reshape(ModelKit kit, KitPart known, ReadyPart part) =>
        known.Shape.IsOriginal ? part : PartShaper.Shape(part, known.Shape, FindEdgePlaces(kit, known), PartPlacer.EdgeReach * _size);

    /// <summary>Punkty krawędzi cięcia. Puste, gdy część żadnej nie ma.</summary>
    private IReadOnlyList<Vector3> FindEdgePlaces(ModelKit kit, KitPart known) => known.Slot is { } slot ? CreateEdge(kit, FindSlot(kit, slot)).Places : [];

    public KitShape FindShape(ModelKit kit, string part, KitAxis? axis)
    {
        CheckShape(kit);
        var known = kit.FindPart(part)!;
        return PartShaper.Fit(Trim(known, Load(kit, part)), known.Shape, axis, FindEdgePlaces(kit, known), _source.Skeleton);
    }

    private static ReadyPart Trim(KitPart known, ReadyPart part) => known.Removed.Length == 0 ? part : GamePiece.Keep(part, triangle => !KitOrigin.Has(known.Removed, triangle));

    /// <summary>Część po wszystkich zmianach z zestawu.</summary>
    private PlacedPart Place(ModelKit kit, string id)
    {
        var (part, known) = (Load(kit, id), kit.FindPart(id)!);
        var placed = PlaceMeshes(kit, id, part, known with { Dyes = [], Textures = [], Paint = [], Decals = [], Finish = KitFinish.Original });
        // Fragmenty tekstury zależą od całej części, więc zostają takie same także po usunięciu kawałka.
        var decorated = Decorate(known, part);
        return decorated == part ? placed : placed with
        {
            Part = placed.Part with
            {
                Materials = decorated.Materials,
                Images = decorated.Images,
                Looks = [.. placed.Part.Meshes.Select(mesh => decorated.Looks[part.Meshes.Index().First(source => source.Item.Material == mesh.Material).Index])],
            },
        };
    }

    /// <summary>Same siatki części. Wygląd dokłada się do nich osobno, żeby suwak materiału nie liczył ich od nowa.</summary>
    /// <param name="known">Część bez zmian wyglądu.</param>
    private PlacedPart PlaceMeshes(ModelKit kit, string id, ReadyPart part, KitPart known)
    {
        lock (_lock)
            if (_placed.TryGetValue(id, out var last) && last.Part == part && last.Known == known && last.Cut == kit.Cut)
                return last.Placed;
        var ready = Trim(known, part);
        if (ready.Meshes.Count == 0)
            return new(ready, Vector3.Zero); // Pędzel zabrał temu miejscu wszystkie trójkąty albo użytkownik wszystkie usunął.
        ready = Reshape(kit, known, ready);
        var (placer, rig, cover) = _tools.Value;
        var placed = placer.Place(known.IsMirrored ? rig.Mirror(ready) : ready, known.Place, known.Place.IsOriginal ? [] : FindEdgePlaces(kit, known));
        if (known is { IsAddition: true, HidesBody: true })
            placed = placed with { Hidden = cover.FindHidden(placed.Part) };
        if (kit.CanChooseMotion(known))
            placed = placed with { Part = rig.Bind(placed.Part, known.Motion) };
        if (known is { IsAddition: false, Motion: { Kind: KitMotionKind.Bone, Bone: { } bone } } && kit.CanChooseMotion(known) && _source.Skeleton is not null)
            placed = placed with { Grip = (Bones.Index().First(one => one.Item == bone).Index, rig.FindPlace(bone)) };
        lock (_lock)
            _placed[id] = (part, known, kit.Cut, placed);
        return placed;
    }

    /// <summary>
    /// Własne tekstury, kolory i materiał. Trwa to dłużej niż ustawianie, więc wynik zostaje na następny raz. Egzemplarze o tym samym wyglądzie mają
    /// wspólne tekstury.
    /// </summary>
    private ReadyPart Decorate(KitPart known, ReadyPart part)
    {
        if (known.Dyes.Count == 0 && known.Textures.Count == 0 && !known.HasLayers && known.Finish.IsOriginal)
            return part;
        var key = $"{known.File}|{string.Join('|', known.Textures)}|{string.Join('|', known.Dyes)}|{DescribeLayers(known)}|{known.Finish}";
        lock (_lock)
            if (_decorated.Values.FirstOrDefault(item => item.Key == key && item.Source == part) is { Part: { } same })
            {
                _decorated[known.Id] = (part, key, same);
                return same;
            }
        var ready = AddLayers(known, part, Dye(known, Cover(known, part)));
        if (!known.Finish.IsOriginal)
        {
            var (embedded, images) = _embedded.GetValue(ready, source => EmbeddedPart.Create(GamePiece.Embed(source, _source)));
            ready = PartFinisher.Finish(embedded, images, known.Finish);
        }
        lock (_lock)
            _decorated[known.Id] = (part, key, ready);
        return ready;
    }

    private ReadyPart Dye(KitPart known, ReadyPart part)
    {
        if (known.Dyes.Count == 0)
            return part;
        var key = string.Join('|', known.Dyes);
        lock (_lock)
            if (_dyed.TryGetValue(known.Id, out var last) && last.Source == part && last.Key == key)
                return last.Part;
        var (open, maps) = OpenTextures(part);
        var ready = PartDyer.Dye(part, open, maps, known.Dyes);
        lock (_lock)
            _dyed[known.Id] = (part, key, ready);
        return ready;
    }

    /// <summary>Część z własnymi teksturami, zanim zmienią się kolory.</summary>
    private ReadyPart Cover(KitPart known, ReadyPart part)
    {
        if (known.Textures.Count == 0)
            return part;
        var key = string.Join('|', known.Textures);
        lock (_lock)
            if (_covered.Values.FirstOrDefault(item => item.Key == key && item.Source == part) is { Part: { } same })
                return same;
        var ready = PartFinisher.Cover(part, GamePiece.Embed(part, _source), known.Textures, ReadFile);
        lock (_lock)
            _covered[known.Id] = (part, key, ready);
        return ready;
    }

    private byte[] ReadFile(string name)
    {
        var path = Path.Combine(_folder, name);
        return File.Exists(path) ? File.ReadAllBytes(path) : throw new InvalidDataException($"W folderze zestawu nie ma pliku {name}.");
    }

    private static string DescribeLayers(KitPart known) => $"{string.Join('|', known.Paint)}|{string.Join('|', known.Decals)}|{known.Decals.Count > 0 && known.IsMirrored}";

    /// <summary>Kładzie na teksturach to, co namalowano i naklejono.</summary>
    /// <param name="source">Część z pliku, bez usuniętych kawałków i zmian kształtu. Na niej leżą naklejki.</param>
    private ReadyPart AddLayers(KitPart known, ReadyPart source, ReadyPart part)
    {
        if (!known.HasLayers)
            return part;
        var key = DescribeLayers(known);
        lock (_lock)
            if (_layered.Values.FirstOrDefault(item => item.Key == key && item.Source == part) is { Part: { } same })
                return same;
        var open = GamePiece.Embed(part, _source);
        var changed = new ConcurrentBag<(int, TextureImage)>();
        Parallel.ForEach(source.Meshes.Select(mesh => mesh.Material).Distinct(), material =>
        {
            var paint = known.Paint.FirstOrDefault(texture => texture.Material == source.Materials[material].Name);
            if (paint is null && known.Decals.Count == 0)
                return;
            var image = open.Materials[material].Image is >= 0 and var number ? PngFile.Read(open.Images[number].File) : CreatePlain(open.Materials[material].Color);
            var layer = paint is null ? null : PngFile.Read(ReadFile(paint.File));
            var size = layer is null ? PartPainter.FindSize(image.Width, image.Height) : (layer.Width, layer.Height);
            var decals = StampDecals(known, source, material, size);
            if (layer is not null)
                image = PartPainter.Merge(image, layer);
            if (decals is not null)
                image = PartPainter.Merge(image, decals);
            if (layer is not null || decals is not null)
                changed.Add((material, image));
        });
        var ready = changed.IsEmpty ? part : PartFinisher.Replace(part, open, changed);
        lock (_lock)
            _layered[known.Id] = (part, key, ready);
        return ready;
    }

    /// <summary>Materiał bez tekstury to sam kolor.</summary>
    private static TextureImage CreatePlain(Vector4 color)
    {
        const int side = 256;
        byte[] pixel = [Scale(color.Z), Scale(color.Y), Scale(color.X), 255];
        return new(side, side, [.. Enumerable.Repeat(pixel, side * side).SelectMany(value => value)]);

        static byte Scale(float value) => (byte)Math.Clamp(value * 255, 0, 255);
    }

    /// <summary>Obraz z naklejkami dla jednego materiału albo null, gdy żadna go nie dotyka.</summary>
    private TextureImage? StampDecals(KitPart known, ReadyPart source, int material, (int Width, int Height) size)
    {
        if (known.Decals.Count == 0)
            return null;
        var (surface, layer) = (PaintSurface.Create(source.Meshes.Where(mesh => mesh.Material == material)), PartPainter.CreateLayer(size.Width, size.Height));
        foreach (var decal in known.Decals)
            if (FindAnchor(source, decal) is var (center, normal))
            {
                // Góra obrazka to góra modelu, a na poziomej ścianie jego tył.
                var up = Vector3.UnitZ - normal * normal.Z;
                if (up.LengthSquared() < 0.02f)
                    up = Vector3.UnitY - normal * normal.Y;
                up = Vector3.TransformNormal(Vector3.Normalize(up), Matrix4x4.CreateFromAxisAngle(normal, -decal.Turn * MathF.PI / 180));
                // Część po drugiej stronie ciała jest odbiciem pliku, więc bez tego napis byłby na niej wspak.
                PartPainter.Stamp(surface, layer, OpenPicture(decal.File), center, normal, up, decal.Size, decal.Opacity, decal.IsFlipped != known.IsMirrored);
            }
        return PartPainter.IsEmpty(layer) ? null : layer;
    }

    private TextureImage OpenPicture(string file) => _pictures.GetOrAdd(file, name => PngFile.Read(ReadFile(name)));

    /// <summary>Miejsce naklejki i kierunek, w który jest zwrócona. Null, gdy w części nie ma już tego trójkąta.</summary>
    private static (Vector3 Center, Vector3 Normal)? FindAnchor(ReadyPart part, KitDecal decal)
    {
        if (FindTriangle(part, decal.Triangle) is not var (a, b, c))
            return null;
        var normal = Vector3.Normalize(PaintSurface.Create([new ImportedPart("", "", 0, [a, b, c], [0, 1, 2], true, false)]).FindFace(0));
        return float.IsFinite(normal.X) ? (a.Position + (b.Position - a.Position) * decal.B + (c.Position - a.Position) * decal.C, normal) : null;
    }

    // Trójkąt przecięty na linii ma dwie połowy o tym samym numerze, które leżą na jednej płaszczyźnie, więc wystarcza pierwsza.
    private static (ImportedVertex A, ImportedVertex B, ImportedVertex C)? FindTriangle(ReadyPart part, int number)
    {
        foreach (var mesh in part.Meshes)
            if (Array.IndexOf(mesh.Numbers, number) is >= 0 and var triangle)
                return (mesh.Vertices[mesh.Indices[triangle * 3]], mesh.Vertices[mesh.Indices[triangle * 3 + 1]], mesh.Vertices[mesh.Indices[triangle * 3 + 2]]);
        return null;
    }

    public KitDecal Stick(ModelKit kit, string part, KitDecal decal, KitView view, ModelHit hit)
    {
        var (source, mesh, number) = (Load(kit, part), view.Model.Parts[hit.Part].Mesh, view.Pieces[hit.Part].Numbers[hit.Triangle]);
        if (FindTriangle(source, number) is not var (a, b, c))
            return decal;
        var texture = Enumerable.Range(0, 3).Aggregate(Vector2.Zero, (sum, corner) => sum + mesh.Vertices[mesh.Indices[hit.Triangle * 3 + corner]].Texture * hit.Share[corner]);
        // Położenie z podglądu ma w sobie przesunięcie, kształt i proporcje, a miejsce na teksturze jest zawsze to samo.
        var (side, other, point) = (b.Texture - a.Texture, c.Texture - a.Texture, texture - a.Texture);
        var area = side.X * other.Y - side.Y * other.X;
        var (shareB, shareC) = Math.Abs(area) < 1e-12f ? (1 / 3f, 1 / 3f) : ((point.X * other.Y - point.Y * other.X) / area, (side.X * point.Y - side.Y * point.X) / area);
        const float usual = 0.35f, most = 0.08f;
        if (decal.Size > 0)
            return decal with { Triangle = number, B = shareB, C = shareC };
        var places = source.Meshes.SelectMany(known => known.Vertices).Select(vertex => vertex.Position).ToArray();
        var size = Vector3.Distance(places.Aggregate(Vector3.Min), places.Aggregate(Vector3.Max));
        return decal with { Triangle = number, B = shareB, C = shareC, Size = Math.Min(size * usual, _size * most) };
    }

    public KitView Brush(ModelKit kit, string part, KitView view, ModelHit hit, KitBrush brush, bool isNew)
    {
        if (isNew || _stroke is null)
        {
            var (source, known) = (Load(kit, part), kit.FindPart(part)!);
            var plain = Decorate(known with { Paint = [], Decals = [] }, source);
            int[] pieces = [.. view.Pieces.Index().Where(piece => piece.Item.Part == part || piece.Item.Part is null && known.IsPainted && piece.Item.Slot == known.Slot).Select(piece => piece.Index)];
            _stroke = (new(view, pieces, brush, brush.Radius * _size, StrokeReach * _size, material =>
            {
                var image = plain.Looks[plain.Meshes.Index().First(mesh => mesh.Item.Material == material).Index].Texture?.Levels[0] ?? CreatePlain(plain.Materials[material].Color);
                var before = known.Paint.FirstOrDefault(texture => texture.Material == source.Materials[material].Name) is { } paint ? PngFile.Read(ReadFile(paint.File)) : null;
                if (before is null)
                {
                    var (width, height) = PartPainter.FindSize(image.Width, image.Height);
                    before = PartPainter.CreateLayer(width, height);
                }
                return (PartPainter.Resize(image, Math.Max(image.Width, before.Width), Math.Max(image.Height, before.Height)), before, StampDecals(known, source, material, (before.Width, before.Height)));
            }), source);
        }
        _stroke.Value.Stroke.Move(hit);
        return _stroke.Value.Stroke.View;
    }

    public IReadOnlyList<(string Material, byte[] Content)> EndBrush()
    {
        if (_stroke is not var (stroke, part))
            return [];
        _stroke = null;
        return [.. stroke.Finish().Select(item => (part.Materials[item.Material].Name, PartPainter.IsEmpty(item.Layer) ? [] : PngFile.Write(item.Layer, isQuick: true)))];
    }

    public byte[] ReadPicture(byte[] file) =>
        PngFile.Write(PartPainter.Limit(PngFile.IsPng(file) ? PngFile.Read(file) : _decode?.Invoke(file) ?? throw new InvalidDataException("Zapisz obraz w edytorze jako PNG.")), isQuick: true);

    private ReadyPart LoadCovered(ModelKit kit, string id) => Cover(kit.FindPart(id) ?? throw new InvalidDataException("Tej części nie ma już w zestawie."), Load(kit, id));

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

    // Kawałki części

    public IReadOnlySet<int> FindPiece(ModelKit kit, string part, KitView view, int number, int triangle, PieceReach reach, float brush = 0) =>
        OpenPieces(kit, part).Find(view.Pieces[number].Numbers[triangle], reach, brush * BrushSize * _size);

    public PartPiece CheckPiece(ModelKit kit, string part, IReadOnlySet<int> triangles)
    {
        var pieces = OpenPieces(kit, part);
        return new(triangles, pieces.Count, pieces.IsJoined(triangles));
    }

    private PieceFinder OpenPieces(ModelKit kit, string id)
    {
        var (part, known) = (Load(kit, id), kit.FindPart(id)!);
        lock (_lock)
            if (_pieces.Part == part && _pieces.Removed == known.Removed)
                return _pieces.Finder!;
        var finder = new PieceFinder(Trim(known, part), _size);
        lock (_lock)
            _pieces = (part, known.Removed, finder);
        return finder;
    }

    public ModelKit RemovePiece(ModelKit kit, string part, IReadOnlySet<int> triangles)
    {
        var known = kit.FindPart(part)!;
        var center = PartPlacer.FindCenter(LoadMirrored(kit, part));
        var left = LoadMirrored(kit, part).Meshes.SelectMany(mesh => mesh.Numbers).Where(number => !triangles.Contains(number)).Count();
        var changed = kit.WithPart(known with { Removed = KitOrigin.Pack([.. FindRemoved(kit, known), .. triangles]), Triangles = left });
        return changed.WithPart(changed.FindPart(part)! with { Place = Recenter(changed, part, known.Place, center) });
    }

    public ModelKit RestorePieces(ModelKit kit, string part)
    {
        var known = kit.FindPart(part)!;
        if (known.Removed.Length == 0)
            return kit;
        var center = PartPlacer.FindCenter(LoadMirrored(kit, part));
        var changed = kit.WithPart(known with { Removed = [], Triangles = Load(kit, part).Meshes.Sum(mesh => mesh.Numbers.Length) });
        return changed.WithPart(changed.FindPart(part)! with { Place = Recenter(changed, part, known.Place, center) });
    }

    private IEnumerable<int> FindRemoved(ModelKit kit, KitPart part) => part.Removed.Length == 0 ? [] : Load(kit, part.Id).Meshes.SelectMany(mesh => mesh.Numbers).Where(number => KitOrigin.Has(part.Removed, number)).Distinct();

    public ModelKit DetachPiece(ModelKit kit, string part, IReadOnlySet<int> triangles, string name, out KitPart addition)
    {
        var (known, source) = (kit.FindPart(part)!, Load(kit, part));
        var center = PartPlacer.FindCenter(LoadMirrored(kit, part));
        addition = known with
        {
            Id = ModelKit.CreateId(),
            Name = kit.FindFreeName(name),
            Slot = null,
            Triangles = source.Meshes.Sum(mesh => mesh.Numbers.Count(triangles.Contains)),
            Removed = [],
            // Efekt z wybranego miejsca idzie za nim, a ten z całej części zostaje na niej.
            Effects = [.. known.Effects.Where(IsTaken)],
        };
        if (known.File.Length > 0)
            addition = addition with { Removed = KitOrigin.Pack([.. source.Meshes.SelectMany(mesh => mesh.Numbers).Where(number => !triangles.Contains(number))]) };
        else
        {
            // Część z gry zostaje przepisem, więc na dysku nadal nie ma jej siatki. Połowa trójkąta przeciętego na linii bierze cały trójkąt.
            var (model, shape, copy) = known.Origin is { } origin ? (origin.Model, origin.Shape, origin.Copy) : (kit.Model, kit.Shape, kit.Copy);
            // Materiały nowej części mają inne numery, bo są tylko te, których ona używa.
            int[] materials = [.. source.Meshes.Where(mesh => mesh.Numbers.Any(triangles.Contains)).Select(mesh => mesh.Material)];
            addition = addition with
            {
                IsPainted = false,
                Origin = new(model, shape, KitOrigin.Pack([.. triangles])) { Copy = copy },
                Decals = [.. known.Decals.Where(decal => triangles.Contains(decal.Triangle))],
                Dyes = [.. known.Dyes.Where(dye => dye.Spot is null || materials.Contains(dye.Spot.Material))
                    .Select(dye => dye.Spot is null ? dye : dye with { Spot = dye.Spot with { Material = Array.IndexOf(materials, dye.Spot.Material) } })],
            };
        }
        var id = addition.Id;
        var changed = kit with { Parts = [.. kit.Parts, addition] };
        addition = addition with { Place = Recenter(changed, id, known.Place, center) };
        changed = changed.WithPart(addition);
        addition = addition with { Group = GuessGroup(changed, id) };
        return RemovePiece(changed.WithPart(addition).WithPart(known with { Effects = [.. known.Effects.Where(effect => !IsTaken(effect))] }), part, triangles);

        bool IsTaken(KitEffect effect) => effect.Triangle is { } triangle && triangles.Contains(triangle);
    }

    /// <summary>Położenie, przy którym to, co zostało z części, leży tam gdzie przedtem, chociaż jej środek jest już gdzie indziej.</summary>
    private KitPlace Recenter(ModelKit kit, string part, KitPlace place, Vector3 before)
    {
        if (place.IsOriginal || LoadMirrored(kit, part) is not { Meshes.Count: > 0 } left)
            return place;
        var after = PartPlacer.FindCenter(left);
        return place.WithMove(Vector3.Transform(after, place.CreateMatrix(before)) - after);
    }

    // Materiał i tekstury

    /// <summary>Siatki części od największej powierzchni, po jednej na materiał.</summary>
    private static IEnumerable<(int Mesh, int Material)> SortMaterials(ReadyPart part) => part.Meshes.Index().GroupBy(mesh => mesh.Item.Material)
        .OrderByDescending(group => group.Sum(mesh => mesh.Item.Indices.Chunk(3).Sum(corners => Vector3.Cross(mesh.Item.Vertices[corners[1]].Position - mesh.Item.Vertices[corners[0]].Position,
            mesh.Item.Vertices[corners[2]].Position - mesh.Item.Vertices[corners[0]].Position).Length()))).Select(group => (group.First().Index, group.Key));

    public KitFinish FindFinish(ModelKit kit, string part)
    {
        var ready = Load(kit, part);
        return SortMaterials(ready).Select(material => PartFinisher.Describe(ready.Looks[material.Mesh])).FirstOrDefault(PartFinisher.Describe(ModelReader.PlainMaterial));
    }

    public IReadOnlyList<PartTexture> FindTextures(ModelKit kit, string part)
    {
        var (source, covered, known) = (Load(kit, part), LoadCovered(kit, part), kit.FindPart(part)!);
        return [.. SortMaterials(source).Where(material => covered.Looks[material.Mesh].Texture is not null).Select(material =>
        {
            var (name, image) = (source.Materials[material.Material].Name, covered.Looks[material.Mesh].Texture!.Levels[0]);
            return new PartTexture(name, image.Width, image.Height, known.Textures.Any(texture => texture.Material == name));
        })];
    }

    public byte[] WriteTexture(ModelKit kit, string part, string material)
    {
        // Bez materiału, bo krycie jest suwakiem i nie ma go być w obrazie drugi raz.
        var (source, known) = (Load(kit, part), kit.FindPart(part)!);
        var ready = Decorate(known with { Finish = KitFinish.Original }, source);
        var number = source.Materials.Index().First(item => item.Item.Name == material).Index;
        var open = GamePiece.Embed(ready, _source);
        return open.Materials[number].Image is >= 0 and var image ? open.Images[image].File : throw new InvalidDataException("Ta część nie ma tekstury.");
    }

    public byte[] ReadTexture(byte[] file)
    {
        var image = PngFile.IsPng(file) ? PngFile.Read(file) : _decode?.Invoke(file) ?? throw new InvalidDataException("Zapisz obraz w edytorze jako PNG.");
        var fitted = DdsWriter.FitSize(image);
        return fitted == image && PngFile.IsPng(file) ? file : PngFile.Write(fitted);
    }

    public IReadOnlyList<PartColor> FindColors(ModelKit kit, string part, TextureSpot? spot = null)
    {
        var (open, maps) = OpenTextures(LoadCovered(kit, part));
        return PartDyer.FindColors(open, maps, spot);
    }

    public IReadOnlyList<PartFragment> FindFragments(ModelKit kit, string part)
    {
        var (open, maps) = OpenTextures(LoadCovered(kit, part));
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
        if (!OpenTextures(LoadCovered(kit, part)).Maps.TryGetValue(spot.Material, out var map) || map.Find(new Vector2(spot.X, spot.Y)) is not (>= 0 and var wanted))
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
            var ready = new PartReader(_source, _decode, _textureFiles).Load(File.ReadAllBytes(path));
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
    internal static GltfScene ReadScene(string path)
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

/// <summary>Część z obrazami z gry, już rozpakowanymi.</summary>
internal sealed record EmbeddedPart(ReadyPart Part, TextureImage?[] Images)
{
    public static EmbeddedPart Create(ReadyPart part) => new(part, PartFinisher.ReadImages(part));
}
