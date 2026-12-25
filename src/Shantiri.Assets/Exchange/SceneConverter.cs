using System.Numerics;
using System.Text.RegularExpressions;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Część siatki z edytora, już w układzie gry i połączona z kośćmi z gry.</summary>
/// <param name="Node">Nazwa obiektu.</param>
/// <param name="Mesh">Nazwa danych siatki. W Blenderze może być inna niż nazwa obiektu.</param>
/// <param name="Material">Numer materiału w pliku .glb albo -1.</param>
/// <param name="HasNormals">Plik podaje normalne. Bez nich trzeba je policzyć.</param>
internal sealed record ImportedPart(string Node, string Mesh, int Material, ImportedVertex[] Vertices, int[] Indices, bool HasNormals, bool HasTexture2)
{
    /// <summary>Stałe numery trójkątów, po których zestaw pamięta usunięte kawałki. Puste, gdy nikt ich nie nadał.</summary>
    public int[] Numbers { get; init; } = [];
}

/// <param name="Skin">Kości z gry. Pusta lista, gdy wierzchołek nie jest z żadną połączony.</param>
internal readonly record struct ImportedVertex(Vector3 Position, Vector3 Normal, Vector2 Texture, Vector2 Texture2, GltfInfluence[] Skin);

/// <summary>Przelicza scenę z edytora na układ gry i na jej szkielet.</summary>
internal sealed partial class SceneConverter
{
    private readonly GltfScene _scene;
    private readonly SkeletonContent? _skeleton;
    private readonly IReadOnlyDictionary<string, string> _renamed;
    private readonly Dictionary<string, int> _bones = [];
    private readonly Matrix4x4[] _places;

    // Dla każdego węzła numer kości z gry: jego własnej albo najbliższej nadrzędnej. -1, gdy żadnej nie ma.
    private readonly int[] _boneOfNode;
    private readonly SortedDictionary<string, string> _foreign = new(StringComparer.Ordinal);

    /// <param name="skeleton">Szkielet, z którym model będzie w grze, albo null.</param>
    /// <param name="renamed">Kości, którym użytkownik wskazał odpowiednik w grze.</param>
    public SceneConverter(GltfScene scene, SkeletonContent? skeleton, IReadOnlyDictionary<string, string> renamed)
    {
        (_scene, _skeleton, _renamed) = (scene, skeleton, renamed);
        foreach (var (index, bone) in (skeleton?.Bones ?? []).Index())
            _bones.TryAdd(bone.Name, index);
        _places = [.. Enumerable.Range(0, scene.Nodes.Count).Select(scene.GetPlace)];
        _boneOfNode = new int[scene.Nodes.Count];
        Array.Fill(_boneOfNode, -2);
        for (var node = 0; node < _boneOfNode.Length; node++)
            FindBone(node);

        var worldToGame = ExchangeAxes.ToGame;
        if (skeleton is not null && scene.Skins.Count > 0)
        {
            var inverseBind = new Matrix4x4?[skeleton.Bones.Count];
            var joints = new int[skeleton.Bones.Count];
            foreach (var skin in scene.Skins)
                foreach (var (index, joint) in skin.Joints.Index())
                    if (FindOwnBone(joint) is >= 0 and var bone && inverseBind[bone] is null)
                        (inverseBind[bone], joints[bone]) = (skin.InverseBind[index], joint);
            if (inverseBind.Any(matrix => matrix is not null))
            {
                Fit = new(skeleton, inverseBind);
                InverseBind = inverseBind;
                worldToGame = FindWorldToGame(Fit, inverseBind, joints);
            }
        }
        WorldToGame = worldToGame;
        Parts = [.. scene.Nodes.Index().Where(node => node.Item.Mesh >= 0).SelectMany(node => ConvertMesh(node.Item, node.Index))];
    }

    public IReadOnlyList<ImportedPart> Parts { get; }

    /// <summary>Dopasowanie szkieletu albo null, gdy w pliku nie ma żadnej kości z gry.</summary>
    public BindFit? Fit { get; }

    /// <summary>Zamienia miejsce na scenie z pliku na miejsce w grze.</summary>
    public Matrix4x4 WorldToGame { get; }
    private Matrix4x4?[] InverseBind { get; } = [];

    /// <summary>Kości, których gra nie zna, a siatka ich używa, razem z kością z gry, która je zastąpiła. Pusta nazwa oznacza, że żadnej nie ma.</summary>
    public IReadOnlyDictionary<string, string> ForeignBones => _foreign;

    /// <summary>Ile wierzchołków miało więcej kości, niż przyjmuje gra.</summary>
    public int ReducedVertices { get; private set; }

    /// <summary>
    /// Szkielet stoi zwykle w jakimś obiekcie, który mógł zostać przesunięty. Blender liczy macierze kości na scenie, razem z tym obiektem,
    /// a niektóre programy względem niego. Widać to po tym, gdzie stoją kości.
    /// </summary>
    // Miejsce samych kości nic tu nie mówi: w wielu modelach z gry poza spoczynkowa jest inna niż ta, w której siatkę połączono z kośćmi.
    private Matrix4x4 FindWorldToGame(BindFit fit, Matrix4x4?[] inverseBind, int[] joints)
    {
        var holder = -1;
        for (var node = _scene.Nodes[joints[fit.Known[0]]].Parent; node >= 0; node = _scene.Nodes[node].Parent)
            holder = FindOwnBone(node) >= 0 || _scene.Skins.Any(skin => skin.Joints.Contains(node)) ? -1 : holder < 0 ? node : holder;
        if (holder < 0 || !Matrix4x4.Invert(_places[holder], out var inside) || CountInBind(inside) <= CountInBind(Matrix4x4.Identity))
            return fit.ToGame;
        return inside * fit.ToGame;

        int CountInBind(Matrix4x4 move)
        {
            const float tolerance = 1e-2f;
            return fit.Known.Count(bone => inverseBind[bone]!.Value * _places[joints[bone]] * move is var difference
                && ExchangeAxes.GetDifference(difference, Matrix4x4.Identity) < tolerance && difference.Translation.Length() < tolerance * Math.Max(1, _places[joints[bone]].Translation.Length()));
        }
    }

    /// <summary>Numer kości z gry, którą jest ten węzeł, albo -1.</summary>
    public int FindOwnBone(int node)
    {
        var name = _scene.Nodes[node].Name;
        return _bones.TryGetValue(_renamed.GetValueOrDefault(name, name), out var bone) || _bones.TryGetValue(RemoveNumber(name), out bone) ? bone : -1;
    }

    /// <summary>Nazwa bez numeru, który Blender dodaje, gdy taka już jest, na przykład Head z Head.001.</summary>
    public static string RemoveNumber(string name) => NumberAtEnd().Replace(name, "");

    [GeneratedRegex(@"\.\d{3,}$")]
    private static partial Regex NumberAtEnd();

    private int FindBone(int node)
    {
        if (_boneOfNode[node] != -2)
            return _boneOfNode[node];
        var bone = FindOwnBone(node);
        return _boneOfNode[node] = bone >= 0 ? bone : _scene.Nodes[node].Parent is >= 0 and var parent ? FindBone(parent) : -1;
    }

    private IEnumerable<ImportedPart> ConvertMesh(GltfNode node, int index)
    {
        var mesh = _scene.Meshes[node.Mesh];
        // glTF nie bierze miejsca węzła, gdy siatkę poruszają kości.
        var skin = node.Skin >= 0 && Fit is not null && mesh.Primitives.Any(part => part.Skin.Length > 0) ? _scene.Skins[node.Skin] : null;
        foreach (var part in mesh.Primitives)
            yield return new(node.Name, mesh.Name, part.Material, skin is null || part.Skin.Length == 0 ? Place(part, index) : Bind(part, skin), Turn(part, skin is null ? _places[index] * WorldToGame : Fit!.ToGame),
                part.Normals.Length > 0, part.Texture2.Length > 0);
    }

    // Odbicie lustrzane odwraca kolejność wierzchołków, a od niej zależy, z której strony widać trójkąt.
    private static int[] Turn(GltfPrimitive part, Matrix4x4 matrix) => matrix.GetDeterminant() >= 0 ? part.Indices
        : [.. part.Indices.Chunk(3).SelectMany(triangle => new[] { triangle[0], triangle[2], triangle[1] })];

    /// <summary>Sztywna siatka. Gdy jest przyczepiona do kości, porusza się tylko z nią.</summary>
    private ImportedVertex[] Place(GltfPrimitive part, int node)
    {
        var bone = Fit is null ? -1 : _boneOfNode[node];
        var place = _places[node] * WorldToGame;
        GltfInfluence[] skin = bone < 0 ? [] : [new(bone, 1)];
        var turn = GetNormalMatrix(place);
        return [.. part.Positions.Select((position, i) => new ImportedVertex(Vector3.Transform(position, place), GetNormal(part, i, turn), GetTexture(part, i), GetTexture2(part, i), skin))];
    }

    private ImportedVertex[] Bind(GltfPrimitive part, GltfSkin skin)
    {
        var bones = new int[skin.Joints.Length];
        var moves = new Matrix4x4[skin.Joints.Length];
        for (var i = 0; i < bones.Length; i++)
        {
            bones[i] = _boneOfNode[skin.Joints[i]];
            if (bones[i] < 0 || InverseBind[bones[i]] is not { } inverse)
            {
                (bones[i], moves[i]) = (-1, Fit!.ToGame);
                continue;
            }
            // Druga siatka może być połączona z tą samą kością w innym miejscu niż pierwsza.
            var isSame = FindOwnBone(skin.Joints[i]) < 0 || ExchangeAxes.GetDifference(skin.InverseBind[i], inverse) < 1e-3f
                && Vector3.Distance(skin.InverseBind[i].Translation, inverse.Translation) < 1e-3f;
            moves[i] = isSame ? Fit!.GetMove(bones[i]) : skin.InverseBind[i] * ExchangeAxes.Invert(inverse) * Fit!.GetMove(bones[i]);
        }
        var hasOneMove = moves.Distinct().Count() < 2;

        var result = new ImportedVertex[part.Positions.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var weights = new Dictionary<int, float>();
            foreach (var (joint, weight) in part.Skin[i])
            {
                if (bones[joint] >= 0)
                    weights[bones[joint]] = weights.GetValueOrDefault(bones[joint]) + weight;
                if (FindOwnBone(skin.Joints[joint]) < 0)
                    _foreign[_scene.Nodes[skin.Joints[joint]].Name] = bones[joint] < 0 ? "" : _skeleton!.Bones[bones[joint]].Name;
            }
            var move = FindMove(part.Skin[i]);
            // Blender przelicza normalne tą samą macierzą co położenia (io_scene_gltf2, skin_into_bind_pose), więc wracają tą samą drogą.
            result[i] = new(Vector3.Transform(part.Positions[i], move), GetNormal(part, i, Fit!.IsRemapped ? move : GetNormalMatrix(move)), GetTexture(part, i), GetTexture2(part, i), Reduce(weights));
        }
        return result;

        Matrix4x4 FindMove(GltfInfluence[] influences)
        {
            var used = influences.Where(influence => influence.Weight > 0).ToArray();
            if (used.Length == 0)
                return Fit!.ToGame;
            if (used.Length == 1 || hasOneMove)
                return moves[used[0].Joint];
            var sum = used.Sum(influence => influence.Weight);
            var (moved, remapped) = (new Matrix4x4(), new Matrix4x4());
            foreach (var (joint, weight) in used)
            {
                moved += moves[joint] * (weight / sum);
                if (Fit!.IsRemapped)
                    remapped += (Matrix4x4.Invert(moves[joint], out var back) ? back : default) * (weight / sum);
            }
            return Fit!.IsRemapped && Matrix4x4.Invert(remapped, out var result) ? result : moved;
        }
    }

    /// <summary>Cztery najsilniejsze kości, bo więcej gra nie przyjmuje. Ich wagi sumują się do jedności.</summary>
    // H5-Render: docs/pseudocode/geometry.md, wpis Skin24
    private GltfInfluence[] Reduce(Dictionary<int, float> weights)
    {
        const int maxBones = 4;
        const float smallest = 0.5f / 255; // Mniejszej wagi bajt w pliku gry już nie zapisze.
        GltfInfluence[] used = [.. weights.Where(entry => entry.Value >= smallest).OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key).Select(entry => new GltfInfluence(entry.Key, entry.Value))];
        if (used.Length > maxBones)
            (used, ReducedVertices) = (used[..maxBones], ReducedVertices + 1);
        var sum = used.Sum(influence => influence.Weight);
        return [.. used.Select(influence => influence with { Weight = influence.Weight / sum })];
    }

    // Normalne przelicza się tak, żeby przy nierównej skali zostały prostopadłe. Iloczyny osi dają to samo co transpozycja odwrotności,
    // a działają też przy skali bliskiej zera.
    private static Matrix4x4 GetNormalMatrix(Matrix4x4 matrix)
    {
        var (x, y, z) = (new Vector3(matrix.M11, matrix.M12, matrix.M13), new Vector3(matrix.M21, matrix.M22, matrix.M23), new Vector3(matrix.M31, matrix.M32, matrix.M33));
        var (a, b, c) = (Vector3.Cross(y, z), Vector3.Cross(z, x), Vector3.Cross(x, y));
        if (Vector3.Dot(a, x) < 0) // Odbicie lustrzane.
            (a, b, c) = (-a, -b, -c);
        return new(a.X, a.Y, a.Z, 0, b.X, b.Y, b.Z, 0, c.X, c.Y, c.Z, 0, 0, 0, 0, 1);
    }

    private static Vector3 GetNormal(GltfPrimitive part, int index, Matrix4x4 turn) => part.Normals.Length == 0 ? Vector3.Zero : Normalize(Vector3.TransformNormal(part.Normals[index], turn));

    private static Vector3 Normalize(Vector3 vector) => vector.LengthSquared() > 1e-12f ? Vector3.Normalize(vector) : Vector3.UnitZ;

    private Vector2 GetTexture(GltfPrimitive part, int index)
    {
        var material = part.Material >= 0 ? _scene.Materials[part.Material] : null;
        var values = material is { TextureSet: 1 } && part.Texture2.Length > 0 ? part.Texture2 : part.Texture;
        return values.Length == 0 ? Vector2.Zero : material is null ? values[index] : Vector2.Transform(values[index], material.TextureMove);
    }

    private static Vector2 GetTexture2(GltfPrimitive part, int index) => part.Texture2.Length == 0 ? Vector2.Zero : part.Texture2[index];
}
