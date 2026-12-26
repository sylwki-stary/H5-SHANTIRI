using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Czyta plik .glb do biblioteki, bez żadnej jednostki. To pomoc edytora, a nie zachowanie gry.</summary>
internal static class AssetReader
{
    /// <summary>Numer wierzchołka w grze ma 16 bitów, więc podgląd dzieli gęstszą siatkę. Tyle trójkątów mieści się zawsze.</summary>
    private const int MostTriangles = ushort.MaxValue / 3;

    /// <summary>Miejsce ciała, które ma taką część trójkątów, liczy się przy rozpoznawaniu rodzaju.</summary>
    private const float SmallShare = 0.04f;

    public static LibraryAsset Read(GltfScene scene, string name, Func<byte[], TextureImage>? decode)
    {
        var posed = Pose(scene);
        var meshes = new SceneConverter(posed, null, new Dictionary<string, string>()).Parts.Where(part => part.Indices.Length > 0).ToArray();
        if (meshes.Length == 0)
            throw new InvalidDataException("W pliku nie ma żadnej siatki.");
        var images = new SceneImages(posed, decode);
        var looks = meshes.Select(mesh => mesh.Material).Distinct().ToDictionary(number => number, number => CreateLook(posed, images, number));
        ModelPart[] parts = [.. meshes.SelectMany(mesh => Divide(mesh).Select(piece =>
            new ModelPart(PartBuilder.Build(piece, [], [.. Enumerable.Repeat(-1, piece.Indices.Length)], isSkinned: false, out _).ToMeshPart(Vector3.Zero), looks[mesh.Material]) { MeshName = mesh.Node }))];
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var vertex in meshes.SelectMany(mesh => mesh.Vertices))
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        if (!float.IsFinite((max - min).Length()))
            throw new InvalidDataException("Siatka w pliku ma miejsca, które nie są liczbami.");
        var size = max - min;
        string[] textures = [.. looks.Where(look => look.Key >= 0 && posed.Materials[look.Key].Image >= 0).Select(look => look.Value.Texture?.Levels[0]).OfType<TextureImage>().Select(image => $"{image.Width}×{image.Height}")];
        return new(new(meshes.Sum(mesh => mesh.Indices.Length / 3), textures, FindBones(scene), size.X, size.Y, size.Z, FindKind(scene, name)),
            new(name, parts, min, max, []) { Skeleton = ToSkeleton(FindBones(scene, isPosed: true)) }, string.Join(' ', images.Notes.Where(note => note.IsProblem).Select(note => note.Text)));
    }

    /// <summary>Dzieli siatkę na kawałki, które zmieszczą się w formacie gry.</summary>
    public static IEnumerable<ImportedPart> Divide(ImportedPart part)
    {
        if (part.Vertices.Length <= ushort.MaxValue && part.Indices.Length <= 3 * MostTriangles)
            return [part];
        return part.Indices.Chunk(3 * MostTriangles).Select(corners =>
        {
            int[] used = [.. corners.Distinct()];
            var places = used.Index().ToDictionary(vertex => vertex.Item, vertex => vertex.Index);
            return part with { Vertices = [.. used.Select(vertex => part.Vertices[vertex])], Indices = [.. corners.Select(vertex => places[vertex])], Numbers = [] };
        });
    }

    /// <summary>Materiał z teksturą prosto z pliku, bez kompresji.</summary>
    public static ModelMaterial CreateLook(GltfScene scene, SceneImages images, int number)
    {
        if (number < 0)
            return new();
        var material = scene.Materials[number];
        return new()
        {
            Texture = images.ReadTexture(number) is { } image ? new(DdsWriter.CreateLevels(image), material.WrapX, material.WrapY) : null,
            Alpha = material.Alpha switch { "MASK" => MaterialAlpha.Test, "BLEND" => MaterialAlpha.Transparent, _ => MaterialAlpha.Opaque },
            IsTwoSided = material.IsTwoSided,
            IsSelfLit = material.IsUnlit,
        };
    }

    /// <summary>Ta sama scena bez kości: siatki stoją tak, jak pokazuje je każda przeglądarka plików glTF. Pomija wzór, czyli resztę ciała z pliku dla Blendera.</summary>
    public static GltfScene Pose(GltfScene scene)
    {
        Matrix4x4[] places = [.. Enumerable.Range(0, scene.Nodes.Count).Select(scene.GetPlace)];
        var (nodes, meshes) = (new List<GltfNode>(), new List<GltfMesh>());
        foreach (var (index, node) in scene.Nodes.Index())
        {
            if (node.Mesh < 0 || node.Name.StartsWith(PartReader.Pattern, StringComparison.OrdinalIgnoreCase))
                continue;
            var skin = node.Skin < 0 ? null : scene.Skins[node.Skin];
            Matrix4x4[] moves = skin is null ? [] : [.. skin.Joints.Select((joint, i) => skin.InverseBind[i] * places[joint])];
            nodes.Add(new(node.Name, -1, GltfTransform.Identity, meshes.Count));
            meshes.Add(new(scene.Meshes[node.Mesh].Name, [.. scene.Meshes[node.Mesh].Primitives.Select(part => Pose(part, moves, places[index]))]));
        }
        return scene with { Nodes = nodes, Meshes = meshes, Skins = [], Animations = [] };
    }

    private static GltfPrimitive Pose(GltfPrimitive part, Matrix4x4[] moves, Matrix4x4 place)
    {
        var isSkinned = moves.Length > 0 && part.Skin.Length > 0;
        var (positions, normals) = (new Vector3[part.Positions.Length], new Vector3[part.Normals.Length]);
        for (var i = 0; i < positions.Length; i++)
        {
            var move = isSkinned ? Blend(part.Skin[i]) : place;
            positions[i] = Vector3.Transform(part.Positions[i], move);
            if (normals.Length > 0)
                normals[i] = Turn(part.Normals[i], move);
        }
        // Odbicie lustrzane odwraca kolejność wierzchołków, a od niej zależy, z której strony widać trójkąt.
        var isMirrored = (isSkinned ? moves[0] : place).GetDeterminant() < 0;
        return part with
        {
            Positions = positions,
            Normals = normals,
            Skin = [],
            Indices = !isMirrored ? part.Indices : [.. part.Indices.Chunk(3).SelectMany(corners => new[] { corners[0], corners[2], corners[1] })],
        };

        Matrix4x4 Blend(GltfInfluence[] skin)
        {
            var (sum, total) = (new Matrix4x4(), skin.Sum(influence => influence.Weight));
            if (total <= 0)
                return place;
            foreach (var (joint, weight) in skin)
                sum += moves[joint] * (weight / total);
            return sum;
        }

        static Vector3 Turn(Vector3 normal, Matrix4x4 move)
        {
            // Iloczyny osi dają to samo co transpozycja odwrotności, więc normalna zostaje prostopadła także przy nierównej skali.
            var (x, y, z) = (new Vector3(move.M11, move.M12, move.M13), new Vector3(move.M21, move.M22, move.M23), new Vector3(move.M31, move.M32, move.M33));
            var turned = normal.X * Vector3.Cross(y, z) + normal.Y * Vector3.Cross(z, x) + normal.Z * Vector3.Cross(x, y);
            if (Vector3.Dot(Vector3.Cross(y, z), x) < 0)
                turned = -turned;
            return turned.LengthSquared() > 1e-20f ? Vector3.Normalize(turned) : normal;
        }
    }

    /// <summary>Kości ze wszystkich szkieletów pliku. Nadrzędna jest zawsze wcześniej.</summary>
    /// <param name="isPosed">Miejsca kości są z pozy, w której plik się pokazuje, a nie z tej, w której połączono z nimi siatkę.</param>
    public static IReadOnlyList<LibraryBone> FindBones(GltfScene scene, bool isPosed = false)
    {
        var places = new Dictionary<int, Vector3>();
        foreach (var skin in scene.Skins)
            foreach (var (index, joint) in skin.Joints.Index())
                if (isPosed)
                    places.TryAdd(joint, (scene.GetPlace(joint) * ExchangeAxes.ToGame).Translation);
                else if (Matrix4x4.Invert(skin.InverseBind[index], out var bind))
                    places.TryAdd(joint, (bind * ExchangeAxes.ToGame).Translation);
        var (bones, numbers) = (new List<LibraryBone>(), new Dictionary<int, int>());
        foreach (var joint in places.Keys.OrderBy(GetDepth).ThenBy(joint => joint))
        {
            var name = SceneConverter.RemoveNumber(scene.Nodes[joint].Name);
            if (bones.Any(bone => bone.Name == name))
                continue;
            numbers.Add(joint, bones.Count);
            var parent = scene.Nodes[joint].Parent;
            while (parent >= 0 && !numbers.ContainsKey(parent))
                parent = scene.Nodes[parent].Parent;
            bones.Add(new(name, parent < 0 ? -1 : numbers[parent], places[joint].X, places[joint].Y, places[joint].Z));
        }
        return bones;

        int GetDepth(int node)
        {
            var depth = 0;
            for (var parent = scene.Nodes[node].Parent; parent >= 0; parent = scene.Nodes[parent].Parent)
                depth++;
            return depth;
        }
    }

    /// <summary>Szkielet do porównania z innymi albo null, gdy plik go nie ma. Zna tylko nazwy, układ i miejsca kości.</summary>
    public static SkeletonContent? ToSkeleton(IReadOnlyList<LibraryBone> bones) => bones.Count == 0 ? null
        : new("", [.. bones.Select(bone => new Bone(bone.Name, bone.Parent, new(Vector3.Zero, Quaternion.Identity, Matrix4x4.Identity), Matrix4x4.CreateTranslation(-bone.X, -bone.Y, -bone.Z)))]);

    /// <summary>Rodzaj według miejsc ciała, którymi rusza szkielet z pliku, a bez niego według nazw pliku i siatek.</summary>
    private static string FindKind(GltfScene scene, string name)
    {
        var counts = CountPlaces(scene);
        var total = counts.Values.Sum();
        string[] places = [.. counts.Where(place => place.Value >= SmallShare * total).OrderByDescending(place => place.Value).Select(place => place.Key)];
        // Długi kaptur rusza się z głową, tułowiem i rękami, a płaszcz z tułowiem, rękami i nogami.
        if (new[] { CutPlanner.Head, CutPlanner.Torso, CutPlanner.Legs }.All(places.Contains) || places.Length > 4)
            return LibraryKind.Model;
        var named = scene.Nodes.Where(node => node.Mesh >= 0 && !node.Name.StartsWith(PartReader.Pattern, StringComparison.OrdinalIgnoreCase)).SelectMany(node => new[] { node.Name, scene.Meshes[node.Mesh].Name })
            .Prepend(name).Select(LibraryKind.Guess).OfType<string>().FirstOrDefault();
        return named ?? places.FirstOrDefault() switch
        {
            CutPlanner.Head => LibraryKind.Head,
            CutPlanner.Torso => LibraryKind.Torso,
            CutPlanner.LeftArm or CutPlanner.RightArm => LibraryKind.Arms,
            CutPlanner.Legs => LibraryKind.Legs,
            CutPlanner.Wings or CutPlanner.Tail => LibraryKind.Back,
            CutPlanner.Weapon => LibraryKind.Weapon,
            CutPlanner.Shield => LibraryKind.Shield,
            _ => LibraryKind.Other,
        };
    }

    /// <summary>Ile trójkątów rusza się z każdym miejscem ciała. Puste, gdy plik nie ma szkieletu.</summary>
    private static Dictionary<string, int> CountPlaces(GltfScene scene)
    {
        var bones = FindBones(scene);
        var slots = CutPlanner.FindBoneSlots(ToSkeleton(bones));
        var known = bones.Index().ToDictionary(bone => bone.Item.Name, bone => BoneNames.IsWeapon(bone.Item.Name)
            ? bone.Item.Name.Contains("shield", StringComparison.OrdinalIgnoreCase) ? CutPlanner.Shield : CutPlanner.Weapon : slots[bone.Index]);
        var counts = new Dictionary<string, int>();
        foreach (var node in scene.Nodes.Where(node => node.Mesh >= 0 && node.Skin >= 0 && !node.Name.StartsWith(PartReader.Pattern, StringComparison.OrdinalIgnoreCase)))
            foreach (var part in scene.Meshes[node.Mesh].Primitives.Where(part => part.Skin.Length > 0))
                for (var corner = 0; corner < part.Indices.Length; corner += 3)
                    if (part.Skin[part.Indices[corner]] is { Length: > 0 } skin && known.TryGetValue(SceneConverter.RemoveNumber(scene.Nodes[scene.Skins[node.Skin].Joints[skin.MaxBy(influence => influence.Weight).Joint]].Name), out var place))
                        counts[place] = counts.GetValueOrDefault(place) + 1;
        return counts;
    }
}
