using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Własna część gotowa do złożenia z modelem: w układzie gry i na jej szkielecie.</summary>
/// <param name="Looks">Wygląd w podglądzie, po jednym na siatkę.</param>
internal sealed record ReadyPart(IReadOnlyList<ImportedPart> Meshes, IReadOnlyList<ModelMaterial> Looks, IReadOnlyList<GltfMaterial> Materials, IReadOnlyList<GltfImage> Images)
{
    /// <summary>Siatki są kawałkiem modelu tej jednostki, a numery w <see cref="ImportedPart.Numbers"/> to numery jego trójkątów.</summary>
    public bool IsFromModel { get; init; }

    /// <summary>Środek obrotu części ze zmienionym kształtem, czyli ten sprzed zmiany. Null oznacza środek siatek. Dzięki temu wydłużana część nie ucieka z miejsca.</summary>
    public Vector3? Pivot { get; init; }
}

/// <summary>Czyta nową część z pliku .glb z edytora i przygotowuje ją do zestawu.</summary>
/// <param name="decode">Czyta obrazy inne niż PNG albo null, gdy nie ma czym.</param>
/// <param name="pictures">Obrazy wspólne z innymi częściami albo null.</param>
internal sealed class PartReader(ExchangeSource source, Func<byte[], TextureImage>? decode, PictureCache? pictures = null)
{
    /// <summary>Tak zaczynają się nazwy obiektów, które są w pliku tylko wzorem.</summary>
    public const string Pattern = "wzor_";

    private readonly List<ImportNote> _notes = [];
    private readonly PictureCache _pictures = pictures ?? new();

    public IReadOnlyList<ImportNote> Notes => _notes;
    public IReadOnlyList<string> Textures { get; private set; } = [];

    /// <summary>Nowe siatki z pliku, już na szkielecie z gry.</summary>
    public static List<ImportedPart> ReadMeshes(ExchangeSource source, GltfScene scene, out SceneConverter converter)
    {
        converter = new(scene, source.Skeleton, new Dictionary<string, string>());
        if (source.Skeleton is not null && scene.Skins.Count > 0 && converter.Fit is null)
            throw new InvalidDataException("Szkielet w tym pliku nie ma żadnej kości tej jednostki. Zacznij od pliku, który zapisuje przycisk „Zapisz plik dla Blendera”.");
        var meshes = converter.Parts.Where(part => !IsPattern(part.Node) && part.Indices.Length > 0).ToList();
        return meshes.Count > 0 ? meshes : throw new InvalidDataException(
            $"W pliku nie ma nowej części. Program pomija wzór, czyli obiekty z nazwą, która zaczyna się od „{Pattern}”. Nadaj swojej części inną nazwę.");
    }

    public static bool IsPattern(string node) => node.StartsWith(Pattern, StringComparison.OrdinalIgnoreCase);

    /// <param name="name">Nazwa części. Od niej zaczynają się nazwy jej materiałów.</param>
    /// <param name="edge">Krawędź cięcia albo null, gdy to dodatek.</param>
    public ReadyPart Read(GltfScene scene, string name, CutEdge? edge, bool isPulled, out int open)
    {
        var meshes = ReadMeshes(source, scene, out var converter);
        Describe(converter);
        meshes = [.. meshes.Select(mesh => FillSkin(mesh, isAddition: edge is null))];
        var materials = new MaterialImporter(source, scene, new(source.Library, source.File), decode);
        // Obiekty z tym samym materiałem rysują się w grze razem.
        meshes = [.. meshes.GroupBy(mesh => mesh.Material).Select(group => Join([.. group]))];
        open = 0;
        if (edge is not null)
        {
            meshes = [.. edge.Fit(meshes, isPulled, out open, out var reweighted)];
            if (reweighted > 0)
                _notes.Add(new($"W {reweighted} punktach krawędzi były inne wagi kości niż w grze. Program wziął te z gry, bo inaczej część odchodziłaby w ruchu.", false));
        }
        // Za gęsta siatka staje się kilkoma częściami z tym samym materiałem.
        meshes = [.. meshes.SelectMany(AssetReader.Divide)];
        foreach (var mesh in meshes)
        {
            _ = PartBuilder.Build(mesh, [], [.. Enumerable.Repeat(-1, mesh.Indices.Length)], source.Skeleton is not null, out var isTextureCut);
            if (isTextureCut)
                _notes.Add(new("Tekstura powtarza się na części więcej niż 16 razy od środka, a więcej gra nie zapisze. Podziel tę część albo zmniejsz powtarzanie.", true));
        }
        var result = ReadMaterials(scene, meshes, name, materials);
        _notes.AddRange(materials.Notes);
        return result;
    }

    /// <summary>Część zapisana przez <see cref="Write"/>.</summary>
    public ReadyPart Load(byte[] content)
    {
        var scene = GltfReader.Read(content);
        var (meshes, count) = (ReadMeshes(source, scene, out _), 0);
        for (var i = 0; i < meshes.Count; i++)
        {
            meshes[i] = meshes[i] with { Numbers = [.. Enumerable.Range(count, meshes[i].Indices.Length / 3)] };
            count += meshes[i].Numbers.Length;
        }
        return ReadMaterials(scene, meshes, "", new(source, scene, new(source.Library, source.File), decode));
    }

    /// <summary>Plik do folderu zestawu: szkielet z gry i sama część. Obrazy są w nim jako PNG.</summary>
    /// <param name="rig">Scena z eksportu, z której zostaje szkielet.</param>
    public static byte[] Write(ReadyPart part, GltfScene rig, string name)
    {
        var bones = rig.Nodes.Where(node => node.Mesh < 0).ToArray();
        var skin = rig.Skins.Count > 0 ? 0 : -1;
        return GltfWriter.Write(new([.. bones, .. part.Meshes.Select((_, i) => new GltfNode(NameMesh(name, i), 0, GltfTransform.Identity, i, skin))],
            [.. part.Meshes.Select((mesh, i) => new GltfMesh(NameMesh(name, i), [ToPrimitive(mesh, mesh.Material)]))], part.Materials, part.Images, rig.Skins, [], []));
    }

    public static string NameMesh(string name, int index) => index == 0 ? ModelEdits.Clean(name) : $"{ModelEdits.Clean(name)}_{index + 1}";

    public static GltfPrimitive ToPrimitive(ImportedPart part, int material) => new([.. part.Vertices.Select(vertex => Vector3.Transform(vertex.Position, ExchangeAxes.ToGltf))],
        part.HasNormals ? [.. part.Vertices.Select(vertex => Vector3.TransformNormal(vertex.Normal, ExchangeAxes.ToGltf))] : [],
        [.. part.Vertices.Select(vertex => vertex.Texture)], part.HasTexture2 ? [.. part.Vertices.Select(vertex => vertex.Texture2)] : [],
        part.Vertices.All(vertex => vertex.Skin.Length == 0) ? [] : [.. part.Vertices.Select(vertex => vertex.Skin)], part.Indices, material);

    private void Describe(SceneConverter converter)
    {
        foreach (var group in converter.ForeignBones.GroupBy(bone => bone.Value))
            _notes.Add(new($"Kości, których jednostka nie ma, zastąpiła {(group.Key.Length > 0 ? $"„{group.Key}”" : "najbliższa kość")}: {string.Join(", ", group.Take(5).Select(bone => bone.Key))}.", false));
        if (converter.ReducedVertices > 0)
            _notes.Add(new($"Gra przyjmuje cztery kości na wierzchołek. Tyle najsilniejszych zostało w {converter.ReducedVertices} wierzchołkach.", false));
        if (converter.Fit is { } fit && Math.Abs(fit.Scale - 1) > 0.01f)
            _notes.Add(new($"Model w pliku jest {(fit.Scale > 1 ? $"{fit.Scale:0.##} razy większy" : $"{1 / fit.Scale:0.##} razy mniejszy")} niż w grze, więc program go przeliczył.", false));
    }

    /// <summary>
    /// Wierzchołki bez kości. Część, która zastępuje ciało, zgina się tak jak ono, więc bierze wagi z najbliższych miejsc. Dodatek, na przykład
    /// kapelusz, zostaje sztywny i trzyma się jednej kości.
    /// </summary>
    public ImportedPart FillSkin(ImportedPart part, bool isAddition)
    {
        if (source.Skeleton is null || part.Vertices.All(vertex => vertex.Skin.Length > 0))
            return part;
        SourcePart[] body = [.. source.Parts.Where(known => known.Content.Skin.Length > 0)];
        if (body.Length == 0)
            return part;
        var index = new PointIndex([.. body.SelectMany(known => known.Content.Vertices).Select(vertex => vertex.Position)]);
        GltfInfluence[][] skins = [.. body.SelectMany(known => known.Content.Skin).Select(skin => ModelExporter.ReadInfluences(skin).ToArray())];
        if (!isAddition)
        {
            _notes.Add(new($"Część „{part.Node}” nie ma wag wszystkich wierzchołków, więc wzięła je z najbliższych miejsc oryginału.", false));
            return part with { Vertices = [.. part.Vertices.Select(vertex => vertex.Skin.Length > 0 ? vertex : vertex with { Skin = skins[index.FindNearest(vertex.Position)] })] };
        }
        var center = part.Vertices.Aggregate(Vector3.Zero, (sum, vertex) => sum + vertex.Position) / part.Vertices.Length;
        var bone = skins[index.FindNearest(center)].MaxBy(influence => influence.Weight).Joint;
        _notes.Add(new($"Dodatek „{part.Node}” nie jest połączony z kośćmi, więc porusza się w całości z „{source.Skeleton.Bones[bone].Name}”.", false));
        return part with { Vertices = [.. part.Vertices.Select(vertex => vertex.Skin.Length > 0 ? vertex : vertex with { Skin = [new(bone, 1)] })] };
    }

    private static ImportedPart Join(ImportedPart[] parts)
    {
        if (parts.Length == 1)
            return parts[0];
        var (vertices, indices) = (new List<ImportedVertex>(), new List<int>());
        foreach (var part in parts)
        {
            var normals = part.HasNormals ? part : FlattenNormals(part);
            indices.AddRange(normals.Indices.Select(index => index + vertices.Count));
            vertices.AddRange(normals.Vertices);
        }
        return new(parts[0].Node, parts[0].Mesh, parts[0].Material, [.. vertices], [.. indices], true, parts.Any(part => part.HasTexture2));
    }

    private static ImportedPart FlattenNormals(ImportedPart part)
    {
        var vertices = new List<ImportedVertex>();
        foreach (var triangle in part.Indices.Chunk(3))
        {
            ImportedVertex[] corners = [.. triangle.Select(index => part.Vertices[index])];
            var normal = Vector3.Cross(corners[1].Position - corners[0].Position, corners[2].Position - corners[0].Position);
            normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitZ;
            vertices.AddRange(corners.Select(corner => corner with { Normal = normal }));
        }
        return part with { Vertices = [.. vertices], Indices = [.. Enumerable.Range(0, vertices.Count)], HasNormals = true };
    }

    /// <summary>
    /// Materiał o nazwie z gry, którego obrazu nikt nie zmienił, zostaje samą nazwą, więc część używa pliku z gry i w folderze zestawu nie ma jego kopii.
    /// </summary>
    private ReadyPart ReadMaterials(GltfScene scene, IReadOnlyList<ImportedPart> meshes, string prefix, MaterialImporter importer)
    {
        var (materials, images, looks, textures) = (new List<GltfMaterial>(), new List<GltfImage>(), new List<ModelMaterial>(), new List<string>());
        var numbers = new Dictionary<int, int>();
        foreach (var number in meshes.Select(mesh => mesh.Material).Distinct())
        {
            numbers.Add(number, materials.Count);
            if (number < 0)
            {
                _notes.Add(new("Część nie ma materiału, więc w grze będzie biała.", false));
                materials.Add(new($"{prefix}_bialy", Vector4.One, -1));
                looks.Add(CreateLook(materials[^1], PictureCache.Compress(new(16, 16, [.. Enumerable.Repeat<byte>(255, 16 * 16 * 4)]))));
                continue;
            }
            var material = scene.Materials[number];
            if (source.Materials.FirstOrDefault(known => known.Number >= 0 && MaterialImporter.IsNameOf(material.Name, known.Name)) is { } old && (material.Image < 0 || importer.IsUnchanged(old, number)))
            {
                materials.Add(new(old.Name, Vector4.One, -1));
                looks.Add(old.Look);
                textures.Add($"{old.Name} (z gry)");
                continue;
            }
            if (_pictures.Read(scene, number, importer) is not var (image, levels))
            {
                materials.Add(material with { Image = -1 });
                looks.Add(ModelReader.PlainMaterial);
                continue; // Powód jest już w uwagach importera.
            }
            // Kolor materiału jest już w obrazie.
            var name = prefix.Length == 0 || material.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? material.Name : $"{prefix}_{material.Name}";
            materials.Add(material with { Name = name, Color = Vector4.One, Image = images.Count, TextureSet = 0, TextureMove = Matrix3x2.Identity });
            images.Add(new(name, PackedPictures.Write(image)));
            looks.Add(CreateLook(material, levels));
            textures.Add($"{name} {image.Width}×{image.Height}");
        }
        Textures = textures;
        return new([.. meshes.Select(mesh => mesh with { Material = numbers[mesh.Material] })], [.. meshes.Select(mesh => looks[numbers[mesh.Material]])], materials, images);
    }

    /// <summary>Taki materiał, jaki zapisze <see cref="MaterialImporter"/>, z teksturą po kompresji.</summary>
    private ModelMaterial CreateLook(GltfMaterial material, IReadOnlyList<TextureImage> levels) => new()
    {
        Texture = new(levels, material.WrapX, material.WrapY),
        Alpha = material.Alpha switch { "MASK" => MaterialAlpha.Test, "BLEND" => MaterialAlpha.Transparent, _ => MaterialAlpha.Opaque },
        IsTwoSided = material.IsTwoSided,
        IsSelfLit = material.IsUnlit,
        IsDynamic = source.Materials.Any(known => known.Look.IsDynamic),
    };
}
