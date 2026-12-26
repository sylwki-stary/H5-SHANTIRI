using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;

namespace Shantiri.Assets.Exchange;

/// <summary>Czyta scenę z pliku .glb. Rozumie to, co zapisują edytory, a czego nie, mówi wprost.</summary>
internal sealed class GltfReader
{
    private const int MaxValues = 500_000_000;

    // Kolejność według numerów typów z glTF, od 5120.
    private static readonly int[] Sizes = [1, 1, 2, 2, 0, 4, 4];

    private readonly JsonObject _json;
    private readonly byte[] _data;
    private readonly List<string> _unread = [];

    private GltfReader(GlbFile file) => (_json, _data) = (file.Json, file.Data);

    /// <exception cref="InvalidDataException">Pliku nie da się odczytać. Powód jest w treści.</exception>
    public static GltfScene Read(byte[] file)
    {
        try
        {
            return new GltfReader(GlbFile.Read(file)).Read();
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException or InvalidOperationException or FormatException
            or NullReferenceException or KeyNotFoundException)
        {
            throw new InvalidDataException("Plik .glb jest uszkodzony.", e);
        }
    }

    private GltfScene Read()
    {
        foreach (var name in Items(_json["extensionsRequired"]).Select(item => (string)item!))
            if (name.Contains("draco", StringComparison.OrdinalIgnoreCase) || name.Contains("meshopt", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Siatka w pliku .glb jest skompresowana. Wyłącz w eksporcie opcję „Compression”.");
            else if (name is not ("KHR_mesh_quantization" or "KHR_texture_transform") && !name.StartsWith("KHR_materials_", StringComparison.Ordinal))
                throw new InvalidDataException($"Plik .glb używa rozszerzenia {name}, którego program nie zna.");

        var parents = new Dictionary<int, int>();
        foreach (var (index, node) in Items(_json["nodes"]).Index())
            foreach (var child in Items(node!["children"]))
                if (!parents.TryAdd((int)child!, index))
                    throw new InvalidDataException("Obiekt w pliku .glb ma dwóch rodziców.");
        GltfNode[] nodes = [.. Items(_json["nodes"]).Index().Select(node => ReadNode(node.Item!, node.Index, parents.GetValueOrDefault(node.Index, -1)))];
        for (var node = 0; node < nodes.Length; node++)
            for (var (at, steps) = (node, 0); at >= 0; at = nodes[at].Parent)
                if (++steps > nodes.Length)
                    throw new InvalidDataException("Obiekty w pliku .glb są zagnieżdżone w kółko.");

        GltfMesh[] meshes = [.. Items(_json["meshes"]).Index().Select(mesh =>
            new GltfMesh((string?)mesh.Item!["name"] ?? $"Siatka {mesh.Index + 1}", [.. Items(mesh.Item["primitives"]).SelectMany(ReadPrimitive)]))];
        if (Items(_json["meshes"]).Any(mesh => Items(mesh!["primitives"]).Any(part => part!["targets"] is not null)))
            _unread.Add("Kształty (shape keys) zostały pominięte, bo gra ich nie zna.");
        GltfSkin[] skins = [.. Items(_json["skins"]).Select(ReadSkin)];
        if (nodes.Any(node => node is { Mesh: >= 0, Skin: >= 0 } && meshes[node.Mesh].Primitives.Any(part => part.Skin.Any(skin => skin.Any(influence => influence.Joint >= skins[node.Skin].Joints.Length)))))
            throw new InvalidDataException("Siatka w pliku .glb wskazuje kość, której nie ma w szkielecie.");
        return new(nodes, meshes, [.. Items(_json["materials"]).Index().Select(material => ReadMaterial(material.Item!, material.Index))],
            [.. Items(_json["images"]).Index().Select(image => ReadImage(image.Item!, image.Index))],
            skins, [.. Items(_json["animations"]).Index().Select(animation => ReadAnimation(animation.Item!, animation.Index))], _unread);
    }

    private static GltfNode ReadNode(JsonNode node, int index, int parent)
    {
        var place = new GltfTransform(
            node["translation"] is { } move ? ToVector(move).AsVector3() : Vector3.Zero,
            node["rotation"] is { } turn ? Quaternion.Normalize(GltfChannel.ToRotation(ToVector(turn))) : Quaternion.Identity,
            node["scale"] is { } size ? ToVector(size).AsVector3() : Vector3.One);
        if (node["matrix"] is JsonArray { Count: 16 } values)
        {
            var matrix = new Matrix4x4();
            for (var i = 0; i < 16; i++)
                matrix[i / 4, i % 4] = (float)values[i]!;
            if (!Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var position))
                throw new InvalidDataException("Obiekt w pliku .glb jest pochylony. Zastosuj w edytorze jego przekształcenia (w Blenderze Ctrl+A).");
            place = new(position, rotation, scale);
        }
        return new((string?)node["name"] ?? $"Obiekt {index + 1}", parent, place, (int?)node["mesh"] ?? -1, (int?)node["skin"] ?? -1);
    }

    private IEnumerable<GltfPrimitive> ReadPrimitive(JsonNode? part)
    {
        const int triangles = 4, strip = 5, fan = 6;
        var mode = (int?)part!["mode"] ?? triangles;
        if (part["extensions"]?["KHR_draco_mesh_compression"] is not null)
            throw new InvalidDataException("Siatka w pliku .glb jest skompresowana. Wyłącz w eksporcie opcję „Compression”.");
        var attributes = part["attributes"]!;
        if (mode is not (triangles or strip or fan) || attributes["POSITION"] is null)
            yield break; // Same punkty i linie. W grze ich nie ma.

        var count = (int)_json["accessors"]![(int)attributes["POSITION"]!]!["count"]!;
        var positions = Read("POSITION");
        int[] indices = part["indices"] is { } list ? [.. ReadAccessor((int)list).Values.Select(value => (int)value[0])] : [.. Enumerable.Range(0, count)];
        if (mode != triangles)
            indices = [.. Enumerable.Range(0, Math.Max(0, indices.Length - 2)).SelectMany(i => mode == fan ? new[] { indices[0], indices[i + 1], indices[i + 2] }
                : i % 2 == 0 ? [indices[i], indices[i + 1], indices[i + 2]] : [indices[i + 1], indices[i], indices[i + 2]])];
        if (indices.Any(index => index < 0 || index >= count))
            throw new InvalidDataException("Trójkąt w pliku .glb wskazuje wierzchołek, którego nie ma.");
        if (indices.Length < 3)
            yield break;
        if (positions.Any(position => !float.IsFinite(position.LengthSquared())))
            throw new InvalidDataException("Siatka w pliku .glb ma położenia, które nie są liczbami.");

        var skin = new List<GltfInfluence>[attributes["JOINTS_0"] is null ? 0 : count];
        for (var set = 0; attributes[$"JOINTS_{set}"] is not null; set++)
        {
            var (joints, weights) = (Read($"JOINTS_{set}"), Read($"WEIGHTS_{set}"));
            for (var i = 0; i < count; i++)
                for (var k = 0; k < 4; k++)
                    if (weights[i][k] > 0)
                        (skin[i] ??= []).Add(new((int)joints[i][k], weights[i][k]));
        }
        yield return new([.. positions.Select(value => value.AsVector3())], [.. Read("NORMAL").Select(value => value.AsVector3())],
            [.. Read("TEXCOORD_0").Select(value => value.AsVector2())], [.. Read("TEXCOORD_1").Select(value => value.AsVector2())],
            [.. skin.Select(influences => influences?.ToArray() ?? [])], indices, (int?)part["material"] ?? -1);

        Vector4[] Read(string name)
        {
            if (attributes[name] is not { } accessor)
                return [];
            Vector4[] values = [.. ReadAccessor((int)accessor).Values.Select(value => new Vector4(value[0], value.ElementAtOrDefault(1), value.ElementAtOrDefault(2), value.ElementAtOrDefault(3)))];
            return values.Length != count ? throw new InvalidDataException("Tablice wierzchołków w pliku .glb mają różne długości.") : values;
        }
    }

    private GltfMaterial ReadMaterial(JsonNode material, int index)
    {
        // Starszy opis materiału trzyma kolor pod inną nazwą.
        var surface = material["pbrMetallicRoughness"];
        var old = material["extensions"]?["KHR_materials_pbrSpecularGlossiness"];
        var color = surface?["baseColorFactor"] ?? old?["diffuseFactor"];
        var map = surface?["baseColorTexture"] ?? old?["diffuseTexture"];
        var name = (string?)material["name"] ?? $"Materiał {index + 1}";
        var texture = map is null ? null : _json["textures"]![(int)map["index"]!];
        if (texture is not null && texture["source"] is null)
            throw new InvalidDataException($"Obraz materiału {name} ma format, którego program nie czyta. W eksporcie zostaw obrazy na „Automatic” albo „JPEG”.");
        var sampler = texture?["sampler"] is { } number ? _json["samplers"]![(int)number] : null;
        const int repeat = 10497, clamp = 33071;
        return new(name, color is null ? Vector4.One : ToVector(color), (int?)texture?["source"] ?? -1)
        {
            Alpha = (string?)material["alphaMode"] ?? "OPAQUE",
            AlphaCutoff = (float?)material["alphaCutoff"] ?? 0.5f,
            IsTwoSided = (bool?)material["doubleSided"] ?? false,
            IsUnlit = material["extensions"]?["KHR_materials_unlit"] is not null,
            WrapX = ((int?)sampler?["wrapS"] ?? repeat) != clamp,
            WrapY = ((int?)sampler?["wrapT"] ?? repeat) != clamp,
            TextureSet = (int?)map?["extensions"]?["KHR_texture_transform"]?["texCoord"] ?? (int?)map?["texCoord"] ?? 0,
            TextureMove = ReadMove(map?["extensions"]?["KHR_texture_transform"]),
        };
    }

    // Wzór z rozszerzenia KHR_texture_transform: skala, obrót i przesunięcie, w tej kolejności.
    private static Matrix3x2 ReadMove(JsonNode? move)
    {
        if (move is null)
            return Matrix3x2.Identity;
        var (scale, offset) = (move["scale"] is { } size ? ToVector(size) : Vector4.One, move["offset"] is { } shift ? ToVector(shift) : Vector4.Zero);
        return Matrix3x2.CreateScale(scale.X, scale.Y) * Matrix3x2.CreateRotation(-((float?)move["rotation"] ?? 0)) * Matrix3x2.CreateTranslation(offset.X, offset.Y);
    }

    private GltfImage ReadImage(JsonNode image, int index)
    {
        var name = (string?)image["name"] ?? $"Obraz {index + 1}";
        if (image["bufferView"] is { } view)
            return new(name, ReadView((int)view).ToArray());
        if ((string?)image["uri"] is { } uri && uri.StartsWith("data:", StringComparison.Ordinal) && uri.IndexOf("base64,", StringComparison.Ordinal) is > 0 and var start)
            return new(name, Convert.FromBase64String(uri[(start + 7)..]));
        throw new InvalidDataException($"Obraz {name} jest poza plikiem .glb. Zapisz model tak, żeby obrazy były w środku.");
    }

    private GltfSkin ReadSkin(JsonNode? skin)
    {
        int[] joints = [.. Items(skin!["joints"]).Select(joint => (int)joint!)];
        var matrices = new Matrix4x4[joints.Length];
        Array.Fill(matrices, Matrix4x4.Identity);
        if (skin["inverseBindMatrices"] is { } accessor)
            foreach (var (index, values) in ReadAccessor((int)accessor).Values.Take(joints.Length).Index())
                for (var i = 0; i < 16; i++)
                    matrices[index][i / 4, i % 4] = values[i];
        return new(joints, matrices);
    }

    private GltfAnimation ReadAnimation(JsonNode animation, int index)
    {
        var channels = new Dictionary<int, Dictionary<string, GltfChannel>>();
        foreach (var channel in Items(animation["channels"]))
        {
            var path = (string?)channel!["target"]!["path"];
            if (channel["target"]!["node"] is not { } node || path is not ("translation" or "rotation" or "scale"))
                continue;
            var sampler = animation["samplers"]![(int)channel["sampler"]!]!;
            var interpolation = (string?)sampler["interpolation"] switch { "STEP" => GltfInterpolation.Step, "CUBICSPLINE" => GltfInterpolation.Cubic, _ => GltfInterpolation.Linear };
            float[] times = [.. ReadAccessor((int)sampler["input"]!).Values.Select(value => value[0])];
            Vector4[] values = [.. ReadAccessor((int)sampler["output"]!).Values.Select(value => new Vector4(value[0], value[1], value[2], value.ElementAtOrDefault(3)))];
            if (times.Length == 0)
                continue;
            if (values.Length != times.Length * (interpolation == GltfInterpolation.Cubic ? 3 : 1))
                throw new InvalidDataException("Animacja w pliku .glb ma inną liczbę klatek i wartości.");
            if (!channels.TryGetValue((int)node, out var tracks))
                channels.Add((int)node, tracks = []);
            tracks[path] = new(times, values, interpolation);
        }
        return new((string?)animation["name"] ?? $"Animacja {index + 1}", [.. channels.Select(entry => new GltfTrack(entry.Key,
            entry.Value.GetValueOrDefault("translation"), entry.Value.GetValueOrDefault("rotation"), entry.Value.GetValueOrDefault("scale")))]);
    }

    /// <summary>Wartości tablicy jako liczby zmiennoprzecinkowe, po jednej liście na element.</summary>
    private (float[][] Values, string Type) ReadAccessor(int index)
    {
        var accessor = _json["accessors"]![index]!;
        var (type, count) = ((string)accessor["type"]!, (int)accessor["count"]!);
        var size = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" or "MAT2" => 4, "MAT3" => 9, "MAT4" => 16, _ => throw new InvalidDataException("Plik .glb ma nieznany typ danych.") };
        if (count < 0 || (long)count * size > MaxValues)
            throw new InvalidDataException("Model w pliku .glb jest zbyt duży.");
        var number = (int)accessor["componentType"]!;
        var normalized = (bool?)accessor["normalized"] ?? false;
        var values = accessor["bufferView"] is { } view
            ? ReadNumbers((int)view, (int?)accessor["byteOffset"] ?? 0, count, size, number, normalized, (int?)_json["bufferViews"]![(int)view]!["byteStride"])
            : [.. Enumerable.Range(0, count).Select(_ => new float[size])];
        if (accessor["sparse"] is { } sparse)
        {
            // Zapis z samymi zmianami. Blender używa go, gdy większość wartości to zera.
            var (places, changes, changed) = (sparse["indices"]!, sparse["values"]!, (int)sparse["count"]!);
            var at = ReadNumbers((int)places["bufferView"]!, (int?)places["byteOffset"] ?? 0, changed, 1, (int)places["componentType"]!, false, null);
            var news = ReadNumbers((int)changes["bufferView"]!, (int?)changes["byteOffset"] ?? 0, changed, size, number, normalized, null);
            for (var i = 0; i < changed; i++)
                values[(int)at[i][0]] = news[i];
        }
        return (values, type);
    }

    private float[][] ReadNumbers(int view, int offset, int count, int size, int number, bool normalized, int? stride)
    {
        var width = Sizes[number - 5120];
        var data = ReadView(view);
        var step = stride ?? width * size;
        var result = new float[count][];
        for (var i = 0; i < count; i++)
        {
            var values = result[i] = new float[size];
            for (var k = 0; k < size; k++)
                values[k] = ReadNumber(data[(offset + i * step + k * width)..], number, normalized);
        }
        return result;
    }

    // Wzory dla liczb całkowitych: glTF 2.0, rozdział 3.11.
    private static float ReadNumber(ReadOnlySpan<byte> data, int number, bool normalized) => (number, normalized) switch
    {
        (5120, false) => (sbyte)data[0],
        (5120, true) => Math.Max((sbyte)data[0] / 127f, -1),
        (5121, _) => normalized ? data[0] / 255f : data[0],
        (5122, false) => BinaryPrimitives.ReadInt16LittleEndian(data),
        (5122, true) => Math.Max(BinaryPrimitives.ReadInt16LittleEndian(data) / 32767f, -1),
        (5123, _) => BinaryPrimitives.ReadUInt16LittleEndian(data) / (normalized ? 65535f : 1),
        (5125, _) => BinaryPrimitives.ReadUInt32LittleEndian(data),
        (5126, _) => BinaryPrimitives.ReadSingleLittleEndian(data),
        _ => throw new InvalidDataException("Plik .glb ma nieznany typ liczb."),
    };

    private ReadOnlySpan<byte> ReadView(int index)
    {
        var view = _json["bufferViews"]![index]!;
        if ((int)view["buffer"]! != 0 || _json["buffers"]![0]!["uri"] is not null)
            throw new InvalidDataException("Dane modelu są poza plikiem .glb.");
        return _data.AsSpan((int?)view["byteOffset"] ?? 0, (int)view["byteLength"]!);
    }

    private static IEnumerable<JsonNode?> Items(JsonNode? list) => list as JsonArray ?? [];

    private static Vector4 ToVector(JsonNode values)
    {
        var result = new Vector4(0, 0, 0, 1);
        foreach (var (index, value) in ((JsonArray)values).Take(4).Index())
            result[index] = (float)value!;
        return result;
    }
}
