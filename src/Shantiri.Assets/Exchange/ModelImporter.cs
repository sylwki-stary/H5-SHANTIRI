using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>
/// Porównuje model z edytora z modelem z gry i przygotowuje pliki tego, co się zmieniło. Co da się poprawić, poprawia sam i zapisuje w uwagach,
/// a o resztę pyta.
/// </summary>
internal sealed class ModelImporter
{
    private const int MaxBones = 256; // Numer kości w wierzchołku to jeden bajt.

    private readonly ExchangeSource _source;
    private readonly GltfScene _scene;
    private readonly IAnimator? _animator;
    private readonly IReadOnlyDictionary<string, int> _answers;
    private readonly bool _isExact;
    private readonly byte[] _geometry;
    private readonly float _size;
    private readonly ModelEdits _edits;
    private readonly MaterialImporter _materials;
    private readonly List<ModelChange> _changes = [];
    private readonly List<ImportNote> _notes = [];
    private readonly List<ImportQuestion> _questions = [];

    // Szkielet i siatka, z których nowe wierzchołki biorą kości, gdy same ich nie mają.
    private SkeletonContent? _skeleton;
    private bool _hasOwnSkeleton;
    private (PointIndex Index, GltfInfluence[][] Skin)? _donor;

    /// <param name="decode">Czyta obrazy inne niż PNG albo null, gdy nie ma czym.</param>
    /// <param name="answers">Odpowiedzi na pytania z poprzedniego odczytu.</param>
    /// <param name="animator">Potrzebny tylko modelowi, który ma szkielet.</param>
    /// <param name="isExact">Scena nie przeszła przez edytor, więc brak trójkąta jest zmianą, nawet gdy go nie widać.</param>
    /// <param name="folder">Folder na nowe pliki albo null, gdy mają trafić do folderu tego obiektu.</param>
    public ModelImporter(ExchangeSource source, GltfScene scene, IAnimator? animator, Func<byte[], TextureImage>? decode, IReadOnlyDictionary<string, int> answers, bool isExact = false, string? folder = null)
    {
        (_source, _scene, _animator, _answers, _isExact) = (source, scene, animator, answers, isExact);
        _geometry = source.Library.Read(source.GeometryFile, bytes => bytes);
        _size = Math.Max(1e-3f, Vector3.Distance(source.Content.Min, source.Content.Max));
        _edits = new(source.Library, source.File, folder);
        _materials = new(source, scene, _edits, decode);
        _notes.AddRange(scene.Unread.Select(text => new ImportNote(text, false)));

        ChooseSkeleton();
        var converter = CreateConverter();
        if (converter.Parts.Count == 0)
            throw new InvalidDataException("W pliku .glb nie ma żadnej siatki.");
        DescribeSkeleton(converter);
        ImportParts(converter);
        _materials.Finish();
        ImportClips(converter);
        Files = _edits.Write();
        Changes = [.. _changes.Concat(_materials.Changes).DistinctBy(change => (change.Kind, change.Name, change.State, change.Details)).OrderBy(change => change.Kind)];
        Notes = [.. _notes.Concat(_materials.Notes)];
    }

    /// <summary>Zmienione i nowe pliki według ścieżki w grze.</summary>
    public IReadOnlyDictionary<string, byte[]> Files { get; }
    public IReadOnlyList<ModelChange> Changes { get; }
    public IReadOnlyList<ImportNote> Notes { get; }
    public IReadOnlyList<ImportQuestion> Questions => _questions;

    /// <returns>Numer odpowiedzi albo null, gdy jeszcze jej nie ma.</returns>
    private int? Ask(string id, string text, string[] options, int? suggested = null, string? mesh = null)
    {
        int? answer = _answers.TryGetValue(id, out var given) && given >= 0 && given < options.Length ? given : suggested;
        if (_questions.All(question => question.Id != id))
            _questions.Add(new(id, text, options, answer, mesh));
        return answer;
    }

    private void ChooseSkeleton()
    {
        _skeleton = _source.Skeleton;
        string[] used = [.. FindUsedJoints().Select(joint => SceneConverter.RemoveNumber(_scene.Nodes[joint].Name)).Distinct()];
        if (used.Length == 0)
            return;
        if (_skeleton is not null)
        {
            var known = _skeleton.Bones.Select(bone => bone.Name).ToHashSet();
            if (used.Count(known.Contains) * 2 >= used.Length)
                return;
            if (Ask("skeleton", $"Szkielet w pliku jest inny niż w grze ({used.Count(known.Contains)} z {used.Length} kości ma znaną nazwę). Którego użyć?",
                ["Szkieletu z pliku, razem z jego animacjami", "Szkieletu z gry"]) != 0)
                return;
        }
        _skeleton = CreateSkeleton();
        _hasOwnSkeleton = true;
        if (_skeleton.Bones.Count > MaxBones)
            _notes.Add(new($"Szkielet ma {_skeleton.Bones.Count} kości, a gra przyjmuje {MaxBones}. Usuń w edytorze {_skeleton.Bones.Count - MaxBones}.", true));
        WriteSkeleton(_skeleton);
        _changes.Add(new(ModelChangeKind.Skeleton, "Szkielet", _source.Skeleton is null ? ModelChangeState.New : ModelChangeState.Changed, $"{_skeleton.Bones.Count} kości z pliku"));
    }

    /// <summary>Węzły, z którymi naprawdę porusza się jakaś siatka.</summary>
    private IEnumerable<int> FindUsedJoints() => (from node in _scene.Nodes
                                                  where node.Mesh >= 0 && node.Skin >= 0
                                                  let skin = _scene.Skins[node.Skin]
                                                  from part in _scene.Meshes[node.Mesh].Primitives
                                                  from influences in part.Skin
                                                  from influence in influences
                                                  select skin.Joints[influence.Joint]).Distinct();

    /// <summary>Szkielet z pliku .glb w układzie gry. Kość nadrzędna musi być wcześniej niż podrzędne.</summary>
    private SkeletonContent CreateSkeleton()
    {
        var joints = _scene.Skins.SelectMany(skin => skin.Joints.Zip(skin.InverseBind)).DistinctBy(joint => joint.First).ToDictionary(joint => joint.First, joint => joint.Second);
        var (numbers, bones, names) = (new Dictionary<int, int>(), new List<Bone>(), new UniqueNames());
        foreach (var joint in joints.Keys.OrderBy(Depth).ThenBy(joint => joint))
        {
            var parent = _scene.Nodes[joint].Parent;
            while (parent >= 0 && !numbers.ContainsKey(parent))
                parent = _scene.Nodes[parent].Parent;
            var place = _scene.GetPlace(joint) * ExchangeAxes.ToGame;
            var local = parent < 0 ? place : _scene.GetPlace(joint) * ExchangeAxes.Invert(_scene.GetPlace(parent));
            var rest = ExchangeAxes.Split(local, out _);
            numbers.Add(joint, bones.Count);
            bones.Add(new(names.Add(_scene.Nodes[joint].Name), parent < 0 ? -1 : numbers[parent],
                new(rest.Position, rest.Rotation, rest.Scale == Vector3.One ? Matrix4x4.Identity : Matrix4x4.CreateScale(rest.Scale)), ExchangeAxes.ToGltf * joints[joint]));
        }
        return new(_source.File.ShortName, bones);

        int Depth(int node) => _scene.Nodes[node].Parent < 0 ? 0 : Depth(_scene.Nodes[node].Parent) + 1;
    }

    private void WriteSkeleton(SkeletonContent skeleton)
    {
        if (_source.SkeletonFile is { } file)
        {
            _edits.SetFile(file, GrannyWriter.WriteSkeleton(_source.Library.Read(file, bytes => bytes), skeleton));
            return;
        }
        var id = _edits.AddBinary("Skeletons", "skeleton", GrannyWriter.WriteSkeleton(null, skeleton));
        _edits.Find(_source.Model).Set("Skeleton", $"""
            <Skeleton href="#n:inline(Skeleton)" id="item_{ModelEdits.CreateId($"{_source.File.Path}|skeleton").ToLowerInvariant()}">
            <Skeleton>
            <RootJoint>{Mods.XdbText.Encode(skeleton.Bones[0].Name)}</RootJoint>
            <MSRFormat>true</MSRFormat>
            <Animations/>
            <uid>{id}</uid>
            </Skeleton>
            </Skeleton>
            """.ReplaceLineEndings("\r\n"));
    }

    /// <summary>Pyta o kości, których nazwa wygląda na literówkę, i liczy siatkę jeszcze raz z odpowiedziami.</summary>
    private SceneConverter CreateConverter()
    {
        var converter = new SceneConverter(_scene, _skeleton, new Dictionary<string, string>());
        if (_skeleton is null || converter.ForeignBones.Count == 0)
            return converter;
        var present = _scene.Nodes.Select(node => SceneConverter.RemoveNumber(node.Name)).ToHashSet();
        string[] lost = [.. _skeleton.Bones.Select(bone => bone.Name).Where(name => !present.Contains(name))];
        var renamed = new Dictionary<string, string>();
        foreach (var (name, parent) in converter.ForeignBones)
            if (lost.Where(candidate => GetDistance(candidate, name) <= Math.Max(1, candidate.Length / 4)).MinBy(candidate => GetDistance(candidate, name)) is { } similar
                && Ask($"bone:{name}", $"Kości „{name}” gra nie zna, a w pliku brakuje kości „{similar}”.",
                    [$"To jest „{similar}”", parent.Length > 0 ? $"Wierzchołki przejmie „{parent}”" : "Wierzchołki przejmie najbliższa kość"]) == 0)
                renamed.TryAdd(name, similar);
        return renamed.Count == 0 ? converter : new(_scene, _skeleton, renamed);
    }

    private void DescribeSkeleton(SceneConverter converter)
    {
        if (_skeleton is null)
            return;
        foreach (var group in converter.ForeignBones.GroupBy(bone => bone.Value))
            _notes.Add(new($"Kości, których gra nie zna, zastąpiła {(group.Key.Length > 0 ? $"„{group.Key}”" : "najbliższa kość z gry")}: {Join(group.Select(bone => bone.Key))}.", false));
        if (converter.ReducedVertices > 0)
            _notes.Add(new($"Gra przyjmuje cztery kości na wierzchołek. Tyle najsilniejszych zostało w {converter.ReducedVertices} wierzchołkach.", false));
        if (converter.Fit is not { } fit || _hasOwnSkeleton)
            return;
        if (Math.Abs(fit.Scale - 1) > 0.01f)
            _notes.Add(new($"Model w pliku jest {(fit.Scale > 1 ? $"{fit.Scale:0.##} razy większy" : $"{1 / fit.Scale:0.##} razy mniejszy")}. W grze ma rozmiar szkieletu, więc program go przeliczył.", false));
        if (fit.Moved.Count > 0)
            _notes.Add(new($"W edytorze zmieniło się miejsce kości, a w grze zostaje dawne. Siatka jest do niego dopasowana: {Join(fit.Moved)}.", false));
        if (_source.Skeleton is not null && fit.Known.Count < _skeleton.Bones.Count && _skeleton.Bones.Count - fit.Known.Count is var missing)
            _notes.Add(new($"W pliku brakuje kości ({missing}). W grze zostają i poruszają się tak jak dotąd.", false));
    }

    private void ImportParts(SceneConverter converter)
    {
        var pairs = MatchParts(converter.Parts, out var added);
        var raw = GeometryWriter.ReadVertices(_geometry);
        var changed = new Dictionary<(int, int), GamePart>();
        foreach (var part in _source.Parts)
        {
            var mesh = part.Name;
            var name = DescribePart(part);
            var before = part.Content.Indices.Length / 3;
            if (!pairs.TryGetValue(part, out var found))
            {
                // Z obcym szkieletem część z gry nie ma się z czym poruszać.
                var answer = _hasOwnSkeleton ? 0 : Ask($"part:{part.Name}/{_source.Materials[part.Material].Name}", $"W pliku nie ma części „{name}”. Co z nią zrobić?", ["Usuń z modelu", "Zostaw tę z gry"], mesh: mesh);
                _changes.Add(new(ModelChangeKind.Part, name, ModelChangeState.Missing, answer == 0 ? "usunięta" : "zostaje z gry", mesh));
                if (answer == 0)
                    changed.Add((part.Mesh, part.Index), GamePart.Empty);
                continue;
            }

            var isSkinned = part.Content.Skin.Length > 0 || _hasOwnSkeleton;
            if (isSkinned)
                found = FillSkin(found, part, name);
            var original = raw[part.Mesh][part.Index];
            var kept = new int[found.Indices.Length];
            Array.Fill(kept, -1);
            var after = found.Indices.Length / 3;
            var same = 0;
            if (!_hasOwnSkeleton && new PartComparer(_source.Skeleton is null ? part.Content with { Skin = [] } : part.Content, original, _size).Compare(found, _isExact, out same, out kept))
            {
                _changes.Add(new(ModelChangeKind.Part, name, ModelChangeState.Same, "", mesh));
                continue;
            }
            _changes.Add(new(ModelChangeKind.Part, name, ModelChangeState.Changed, after != before ? $"{CountTriangles(after)} zamiast {before}" : same < after ? $"inny kształt w {after - same} z {CountTriangles(before)}" : "ubyło trójkątów", mesh));
            if (Build(found, original, kept, isSkinned, name, mesh) is { } built)
                changed.Add((part.Mesh, part.Index), built);
        }

        var numbers = GetPartCount();
        var meshes = new List<(string Name, bool IsSkinned, GamePart Part)>();
        foreach (var part in added)
        {
            var isSkinned = _skeleton is not null && (_hasOwnSkeleton || _source.Parts.Any(known => known.Content.Skin.Length > 0));
            var name = part.Material >= 0 && _source.Parts.Any(known => known.Name == part.Node) ? $"{part.Node}, {_scene.Materials[part.Material].Name}" : part.Node;
            // Animacja może ukrywać część po nazwie siatki, więc nowa część znanego obiektu dostaje jego nazwę.
            var mesh = _source.Parts.Select(known => known.Name).FirstOrDefault(known => IsNameOf(part, known)) ?? part.Node;
            _changes.Add(new(ModelChangeKind.Part, name, ModelChangeState.New, CountTriangles(part.Indices.Length / 3), mesh));
            var filled = isSkinned ? Attach(part, name) : part;
            if (Build(filled, [], [.. Enumerable.Repeat(-1, part.Indices.Length)], isSkinned, name, mesh) is not { } built)
                continue;
            _materials.ImportNew(numbers + meshes.Count, part.Material, mesh);
            meshes.Add((mesh, isSkinned, built));
        }
        _materials.Import([.. pairs.Select(pair => (pair.Key, pair.Value.Material))]);
        if (changed.Count == 0 && meshes.Count == 0)
            return;
        var geometry = GeometryWriter.Write(_geometry, changed, [.. meshes.Select(mesh => mesh.Part)]);
        _edits.SetFile(_source.GeometryFile, geometry);
        DescribeGeometry(GeometryReader.Read(geometry), meshes);
    }

    private int GetPartCount()
    {
        var quantities = _source.GeometryObject.Items("MaterialQuantities");
        return quantities.Count == 0 ? _source.Content.Meshes.Count : quantities.Take(_source.Content.Meshes.Count).Sum(item => (int)FieldValues.ToNumber(item));
    }

    private GamePart? Build(ImportedPart part, GameVertex[] original, int[] kept, bool isSkinned, string name, string mesh)
    {
        var built = PartBuilder.Build(part, original, kept, isSkinned, out var isTextureCut);
        if (isTextureCut)
            _notes.Add(new($"Tekstura części „{name}” powtarza się więcej niż 16 razy od środka, a więcej gra nie zapisze. Podziel tę część albo zmniejsz powtarzanie.", true, mesh));
        if (built.Vertices.Count <= GeometryWriter.MaxVertices)
            return built;
        _notes.Add(new($"Część „{name}” ma {built.Vertices.Count:N0} wierzchołków, a gra przyjmuje {GeometryWriter.MaxVertices:N0}. Usuń co najmniej {built.Vertices.Count - GeometryWriter.MaxVertices:N0} albo podziel ją na dwa materiały.", true, mesh));
        return null;
    }

    /// <summary>Zapisuje w obiekcie Geometry rozmiar siatki i listy, które opisują jej części.</summary>
    // Size to pełny wymiar pudełka, a Center jego środek. Zgadza się to na obu modelach, które mamy z plikiem XDB.
    private void DescribeGeometry(GeometryContent content, IReadOnlyList<(string Name, bool IsSkinned, GamePart Part)> added)
    {
        var geometry = new Lazy<ObjectText>(() => _edits.Find(_source.Geometry));
        const float same = 1e-4f;
        if (Vector3.Distance(content.Min, _source.Content.Min) > same * _size || Vector3.Distance(content.Max, _source.Content.Max) > same * _size)
        {
            geometry.Value.SetVector("Size", content.Max - content.Min);
            geometry.Value.SetVector("Center", (content.Max + content.Min) / 2);
        }
        if (_hasOwnSkeleton && geometry.Value.Find("MeshAnimated") is { Children.Count: > 0 })
            geometry.Value.SetItems("MeshAnimated", Enumerable.Repeat("<Item>true</Item>", content.Meshes.Count));
        if (added.Count == 0)
            return;
        var count = _source.Content.Meshes.Count;
        geometry.Value.SetValue("NumMeshes", $"{content.Meshes.Count}");
        Extend("MaterialQuantities", "1", _ => "1");
        Extend("MeshNames", "", mesh => Mods.XdbText.Encode(System.Security.SecurityElement.Escape(mesh.Name)!));
        if (!_hasOwnSkeleton)
            Extend("MeshAnimated", "true", mesh => mesh.IsSkinned ? "true" : "false");
        Extend("MeshWindAffected", "false", _ => "false");

        // Pusta lista oznacza wartość domyślną dla wszystkich siatek, więc zostaje pusta. Nazwy są potrzebne zawsze, a model bez siatek dopiero powstaje.
        void Extend(string name, string missing, Func<(string Name, bool IsSkinned, GamePart Part), string> read)
        {
            var items = geometry.Value.CopyItems(name).ToList();
            if (items.Count == 0 && name != "MeshNames" && count > 0)
                return;
            while (items.Count < count)
                items.Add($"<Item>{missing}</Item>");
            items.AddRange(added.Select(mesh => $"<Item>{read(mesh)}</Item>"));
            geometry.Value.SetItems(name, items);
        }
    }

    /// <summary>Łączy części z gry i z pliku po nazwie siatki i materiału.</summary>
    private Dictionary<SourcePart, ImportedPart> MatchParts(IReadOnlyList<ImportedPart> parts, out List<ImportedPart> added)
    {
        var (result, rest) = (new Dictionary<SourcePart, ImportedPart>(), parts.ToList());
        // Najpierw dokładne nazwy, bo Blender dodaje numer dopiero drugiemu obiektowi o tej samej nazwie.
        foreach (var isExact in new[] { true, false })
            foreach (var part in _source.Parts.Where(part => !result.ContainsKey(part)))
                if (rest.Find(item => IsNameOf(item, part.Name, isExact) && item.Material >= 0 && IsSame(_scene.Materials[item.Material].Name, _source.Materials[part.Material].Name, isExact)) is { } found)
                    Take(part, found);
        // W siatce została jedna część bez pary po obu stronach: zmienił się jej materiał.
        foreach (var group in _source.Parts.Where(part => !result.ContainsKey(part)).GroupBy(part => part.Name).ToArray())
            if (group.Count() == 1 && rest.Where(item => IsNameOf(item, group.Key)).ToArray() is [var only])
                Take(group.First(), only);
        added = rest;
        return result;

        void Take(SourcePart part, ImportedPart found)
        {
            result.Add(part, found);
            rest.Remove(found);
        }
    }

    private static bool IsNameOf(ImportedPart part, string name, bool isExact = false) => IsSame(part.Node, name, isExact) || IsSame(part.Mesh, name, isExact);

    private static bool IsSame(string imported, string name, bool isExact) => isExact ? imported == name : MaterialImporter.IsNameOf(imported, name);

    private string DescribePart(SourcePart part) => _source.Parts.Count(other => other.Mesh == part.Mesh) == 1 ? part.Name : $"{part.Name}, {_source.Materials[part.Material].Name}";

    /// <summary>Wierzchołki bez kości dostają je od najbliższego miejsca siatki z gry.</summary>
    private ImportedPart FillSkin(ImportedPart part, SourcePart original, string name)
    {
        var missing = part.Vertices.Count(vertex => vertex.Skin.Length == 0);
        if (missing == 0)
            return part;
        if (_hasOwnSkeleton)
            return Attach(part, name);
        var index = new PointIndex([.. original.Content.Vertices.Select(vertex => vertex.Position)]);
        // Bez szkieletu z gry eksport też nie miał kości, więc nic się nie zgubiło.
        if (_skeleton is not null)
            _notes.Add(new(missing == part.Vertices.Length ? $"Część „{name}” straciła w edytorze połączenie z kośćmi, więc wzięła je z siatki z gry."
                : $"W części „{name}” {missing} wierzchołków nie miało kości, więc wzięły je z siatki z gry.", false, original.Name));
        return part with
        {
            Vertices = [.. part.Vertices.Select(vertex => vertex.Skin.Length > 0 ? vertex
                : vertex with { Skin = [.. ModelExporter.ReadInfluences(original.Content.Skin[index.FindNearest(vertex.Position)])] })],
        };
    }

    /// <summary>Nowa część bez kości przyczepia się w całości do jednej, najbliższej.</summary>
    private ImportedPart Attach(ImportedPart part, string name)
    {
        if (part.Vertices.All(vertex => vertex.Skin.Length > 0))
            return part;
        var center = part.Vertices.Aggregate(Vector3.Zero, (sum, vertex) => sum + vertex.Position) / part.Vertices.Length;
        var bone = _hasOwnSkeleton ? FindNearestBone(center) : FindBoneOnMesh(center);
        _notes.Add(new($"Część „{name}” nie była połączona z kośćmi, więc porusza się z „{_skeleton!.Bones[bone].Name}”.", false, part.Node));
        return part with { Vertices = [.. part.Vertices.Select(vertex => vertex.Skin.Length > 0 ? vertex : vertex with { Skin = [new(bone, 1)] })] };
    }

    private int FindBoneOnMesh(Vector3 place)
    {
        _donor ??= CreateDonor();
        return _donor.Value.Index.FindNearest(place) is >= 0 and var vertex ? _donor.Value.Skin[vertex][0].Joint : FindNearestBone(place);

        (PointIndex, GltfInfluence[][]) CreateDonor()
        {
            SourcePart[] parts = [.. _source.Parts.Where(part => part.Content.Skin.Length > 0)];
            return (new([.. parts.SelectMany(part => part.Content.Vertices).Select(vertex => vertex.Position)]),
                [.. parts.SelectMany(part => part.Content.Skin).Select(skin => ModelExporter.ReadInfluences(skin).ToArray())]);
        }
    }

    private int FindNearestBone(Vector3 place) => _skeleton!.Bones.Index().MinBy(bone => Vector3.Distance(ExchangeAxes.Invert(bone.Item.InverseBind).Translation, place)).Index;

    private void ImportClips(SceneConverter converter)
    {
        if (_skeleton is null)
        {
            if (_scene.Animations.Count > 0)
                _notes.Add(new("Model w grze nie ma szkieletu, więc animacje z pliku zostały pominięte.", false));
            return;
        }
        var used = new HashSet<GltfAnimation>();
        var importer = converter.Fit is null || _animator is null ? null : new ClipImporter(_scene, converter, _skeleton, _animator, _size);
        var fallback = _scene.Animations.FirstOrDefault(animation => animation.Name.StartsWith("idle", StringComparison.OrdinalIgnoreCase)) ?? _scene.Animations.FirstOrDefault();
        foreach (var clip in _source.Clips)
        {
            var animation = _scene.Animations.FirstOrDefault(animation => animation.Name == clip.Name) ?? _scene.Animations.FirstOrDefault(animation => MaterialImporter.IsNameOf(animation.Name, clip.Name));
            if (animation is not null)
                used.Add(animation);
            if (_hasOwnSkeleton)
            {
                // Ruch dawnego szkieletu nie pasuje do nowych kości. Znaczniki trafień i przezroczystość zostają.
                var own = (animation ?? fallback) is { } any ? importer?.Import(any, clip.Content with { Duration = any.Duration, Tracks = [] }, out _) : null;
                Write(clip, own ?? clip.Content with { Tracks = [] });
                _changes.Add(new(ModelChangeKind.Animation, clip.Name, animation is null ? ModelChangeState.Missing : ModelChangeState.Changed,
                    animation is not null ? "cały ruch z pliku" : fallback is null ? "model stoi" : $"gra {fallback.Name}"));
                continue;
            }
            if (animation is null || importer is null)
            {
                _changes.Add(new(ModelChangeKind.Animation, clip.Name, ModelChangeState.Missing, "zostaje z gry"));
                continue;
            }
            if (importer.Import(animation, clip.Content, out var bones) is not { } content)
            {
                _changes.Add(new(ModelChangeKind.Animation, clip.Name, ModelChangeState.Same, ""));
                continue;
            }
            Write(clip, content);
            _changes.Add(new(ModelChangeKind.Animation, clip.Name, ModelChangeState.Changed, content.Duration != clip.Content.Duration
                ? $"{content.Duration:0.##} s zamiast {clip.Content.Duration:0.##} s" : $"ruch kości: {Join(bones)}"));
        }
        if (importer is not null)
            AddClips(_scene.Animations.Where(animation => animation.Tracks.Count > 0 && !used.Contains(animation)), importer);

        void Write(SourceClip clip, ClipContent content) =>
            _edits.SetFile(clip.Data, GrannyWriter.WriteClip(_source.Library.Read(clip.Data, bytes => bytes), content, _skeleton!.Bones[0].Name));
    }

    /// <summary>Animacje o nazwach, których obiekt nie ma, trafiają do jego zestawów animacji.</summary>
    private void AddClips(IEnumerable<GltfAnimation> animations, ClipImporter importer)
    {
        var sets = FindSets();
        var added = new List<(string Name, string Item)>();
        foreach (var animation in animations)
            if (sets.Count == 0)
                _notes.Add(new($"Animacja „{animation.Name}” została pominięta, bo obiekt nie ma zestawu animacji, do którego mogłaby trafić.", false));
            else if (AddClip(animation, importer) is { } clip)
                added.Add(clip);
        if (added.Count == 0)
            return;
        // Lista zestawu zapisuje się w całości, więc wszystkie nowe animacje muszą trafić do niej naraz.
        foreach (var set in sets)
        {
            var text = _edits.Find(set);
            var items = text.CopyItems("animations").ToList();
            // Zestaw może znać tę nazwę, choć pliku z ruchem gra nie ma.
            var names = text.Find("animations")?.Children.Select(child => child.Children.FirstOrDefault(kind => kind.Name == "Kind")?.Text.Trim()).ToList() ?? [];
            foreach (var (name, item) in added)
                if (names.IndexOf(name) is >= 0 and var known)
                    items[known] = item;
                else
                    items.Add(item);
            text.SetItems("animations", items);
        }
    }

    /// <summary>Zapisuje plik z ruchem i jego opis.</summary>
    /// <returns>Nazwa animacji i element, który ma trafić do zestawu.</returns>
    private (string Name, string Item)? AddClip(GltfAnimation animation, ClipImporter importer)
    {
        if (importer.Import(animation, null, out _) is not { } content)
            return null;
        var name = ModelEdits.Clean(animation.Name);
        var id = _edits.AddBinary("Animations", name, GrannyWriter.WriteClip(null, content, _skeleton!.Bones[0].Name));
        // Pola i ich kolejność jak w animacjach z gry.
        var path = _edits.AddFile($"{name}.xdb", Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="UTF-8"?>
            <BasicSkelAnim>
            	<SrcName href=""/>
            	<uid>{id}</uid>
            	<ExpSrcClip href=""/>
            	<ExpRootTransform>{Mods.XdbText.Encode(_skeleton.Bones[0].Name)}</ExpRootTransform>
            	<ExpFrameFirst>0</ExpFrameFirst>
            	<ExpFrameLast>0</ExpFrameLast>
            	<ExpSettingsFile href=""/>
            	<MovementSpeed>0</MovementSpeed>
            	<SpeedFactor>1</SpeedFactor>
            	<Sound/>
            	<Effect/>
            	<SpeedLineFallTime>250</SpeedLineFallTime>
            	<SpeedLineMaterial/>
            </BasicSkelAnim>

            """.ReplaceLineEndings("\r\n")));
        _changes.Add(new(ModelChangeKind.Animation, animation.Name, ModelChangeState.New, $"{content.Duration:0.##} s"));
        _notes.Add(new($"Gra odtwarza animacje po nazwach, które zna. „{animation.Name}” zobaczysz w niej tylko wtedy, gdy to jedna z nich, na przykład idle00 albo stir00.", false));
        return (name, $"<Item><Kind>{name}</Kind>{ObjectText.CreateLink("Anim", path, "BasicSkelAnim")}</Item>");
    }

    /// <summary>Zestawy animacji obiektu: osobne pliki i zapisane w środku postaci.</summary>
    private List<ResourceField> FindSets()
    {
        var result = new List<ResourceField>();
        foreach (var file in _source.Library.Files.Where(file => file.Extension == ".xdb"))
            if (SceneReader.TryRead(() => _source.Library.ReadObject(file)) is not { } source)
                continue;
            else if (source.Type == "AnimSet")
                result.Add(new("", file.Path, []) { Link = new(file.Path, file, null, false) });
            else
                result.AddRange(source.Fields.Where(field => field.Object is { Type: "AnimSet" }));
        return result;
    }

    private static string CountTriangles(int count) => $"{count} {(count == 1 ? "trójkąt" : count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14 ? "trójkąty" : "trójkątów")}";

    private static string Join(IEnumerable<string> names)
    {
        const int shown = 5;
        string[] all = [.. names];
        return string.Join(", ", all.Take(shown)) + (all.Length > shown ? $" i jeszcze {all.Length - shown}" : "");
    }

    /// <summary>Ile liter trzeba zmienić, żeby z jednej nazwy zrobić drugą. Wielkość liter się nie liczy.</summary>
    private static int GetDistance(string a, string b)
    {
        (a, b) = (a.ToUpperInvariant(), b.ToUpperInvariant());
        int[] row = [.. Enumerable.Range(0, b.Length + 1)];
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0]++;
            for (var k = 1; k <= b.Length; k++)
                (corner, row[k]) = (row[k], Math.Min(Math.Min(row[k], row[k - 1]) + 1, corner + (a[i - 1] == b[k - 1] ? 0 : 1)));
        }
        return row[^1];
    }
}
