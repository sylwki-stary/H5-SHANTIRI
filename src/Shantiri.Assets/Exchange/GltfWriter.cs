using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Shantiri.Assets.Exchange;

/// <summary>Zapisuje scenę do pliku .glb. Wszystko jest w jednym pliku, także tekstury.</summary>
internal sealed class GltfWriter
{
    private const int Float = 5126, Int16 = 5123, Int32 = 5125, Byte = 5121; // typy liczb z glTF, bez znaku
    private const int Vertices = 34962, Indices = 34963;

    private readonly MemoryStream _data = new();
    private readonly JsonArray _views = [], _accessors = [];
    private readonly Dictionary<float[], int> _times = new(ReferenceEqualityComparer.Instance);

    public static byte[] Write(GltfScene scene) => new GltfWriter().Create(scene).Write();

    private GlbFile Create(GltfScene scene)
    {
        var json = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "SHANTIRI" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = Numbers(scene.Nodes.Index().Where(node => node.Item.Parent < 0).Select(node => node.Index)) }),
            ["nodes"] = List(scene.Nodes.Index(), node => WriteNode(node.Item, scene.Nodes.Index().Where(child => child.Item.Parent == node.Index).Select(child => child.Index))),
        };
        Add("meshes", List(scene.Meshes, mesh => new JsonObject { ["name"] = mesh.Name, ["primitives"] = List(mesh.Primitives, WritePrimitive) }));
        Add("skins", List(scene.Skins, skin => new JsonObject
        {
            ["joints"] = Numbers(skin.Joints),
            ["inverseBindMatrices"] = AddData<Matrix4x4>(skin.InverseBind, Float, "MAT4"),
        }));
        Add("materials", List(scene.Materials.Index(), material => WriteMaterial(material.Item, material.Index)));
        // Każdy materiał z obrazem ma własny wpis w textures, bo tam jest jego sposób powtarzania.
        Add("textures", List(scene.Materials.Where(material => material.Image >= 0).Index(), material =>
            new JsonObject { ["source"] = material.Item.Image, ["sampler"] = material.Index }));
        Add("samplers", List(scene.Materials.Where(material => material.Image >= 0), material => new JsonObject
        {
            ["magFilter"] = 9729, ["minFilter"] = 9987,
            ["wrapS"] = material.WrapX ? 10497 : 33071, ["wrapT"] = material.WrapY ? 10497 : 33071,
        }));
        Add("images", List(scene.Images, image => new JsonObject { ["name"] = image.Name, ["mimeType"] = "image/png", ["bufferView"] = AddView(image.File, null) }));
        Add("animations", List(scene.Animations, WriteAnimation));
        if (scene.Materials.Any(material => material.IsUnlit))
            json["extensionsUsed"] = new JsonArray("KHR_materials_unlit");
        Add("accessors", _accessors);
        Add("bufferViews", _views);
        if (_data.Length > 0)
            json["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = _data.Length });
        return new(json, _data.ToArray());

        // Pustych list glTF nie dopuszcza.
        void Add(string name, JsonArray list)
        {
            if (list.Count > 0)
                json[name] = list;
        }
    }

    private static JsonObject WriteNode(GltfNode node, IEnumerable<int> children)
    {
        var result = new JsonObject { ["name"] = node.Name };
        var (position, rotation, scale) = node.Local;
        if (position != Vector3.Zero)
            result["translation"] = Numbers(position.X, position.Y, position.Z);
        if (rotation != Quaternion.Identity)
            result["rotation"] = Numbers(rotation.X, rotation.Y, rotation.Z, rotation.W);
        if (scale != Vector3.One)
            result["scale"] = Numbers(scale.X, scale.Y, scale.Z);
        if (node.Mesh >= 0)
            result["mesh"] = node.Mesh;
        if (node.Skin >= 0)
            result["skin"] = node.Skin;
        if (Numbers(children) is { Count: > 0 } list)
            result["children"] = list;
        return result;
    }

    private JsonObject WritePrimitive(GltfPrimitive part)
    {
        var (min, max) = (part.Positions[0], part.Positions[0]);
        foreach (var position in part.Positions)
            (min, max) = (Vector3.Min(min, position), Vector3.Max(max, position));
        var places = AddData<Vector3>(part.Positions, Float, "VEC3", Vertices);
        _accessors[places]!["min"] = Numbers(min.X, min.Y, min.Z);
        _accessors[places]!["max"] = Numbers(max.X, max.Y, max.Z);
        var attributes = new JsonObject { ["POSITION"] = places };
        if (part.Normals.Length > 0)
            attributes["NORMAL"] = AddData<Vector3>(part.Normals, Float, "VEC3", Vertices);
        if (part.Texture.Length > 0)
            attributes["TEXCOORD_0"] = AddData<Vector2>(part.Texture, Float, "VEC2", Vertices);
        if (part.Texture2.Length > 0)
            attributes["TEXCOORD_1"] = AddData<Vector2>(part.Texture2, Float, "VEC2", Vertices);
        if (part.Skin.Length > 0)
        {
            var (joints, weights) = (new ushort[part.Skin.Length * 4], new Vector4[part.Skin.Length]);
            foreach (var (vertex, influences) in part.Skin.Index())
                foreach (var (i, influence) in influences.Index())
                    (joints[vertex * 4 + i], weights[vertex][i]) = ((ushort)influence.Joint, influence.Weight);
            attributes["JOINTS_0"] = AddData<ushort>(joints, Int16, "VEC4", Vertices, 4);
            attributes["WEIGHTS_0"] = AddData<Vector4>(weights, Float, "VEC4", Vertices);
        }
        var result = new JsonObject { ["attributes"] = attributes };
        result["indices"] = part.Positions.Length <= ushort.MaxValue
            ? AddData<ushort>([.. part.Indices.Select(index => (ushort)index)], Int16, "SCALAR", Indices)
            : AddData<int>(part.Indices, Int32, "SCALAR", Indices);
        if (part.Material >= 0)
            result["material"] = part.Material;
        return result;
    }

    private int _textures;

    private JsonObject WriteMaterial(GltfMaterial material, int index)
    {
        var surface = new JsonObject { ["metallicFactor"] = 0, ["roughnessFactor"] = 1 };
        if (material.Color != Vector4.One)
            surface["baseColorFactor"] = Numbers(material.Color.X, material.Color.Y, material.Color.Z, material.Color.W);
        if (material.Image >= 0)
            surface["baseColorTexture"] = new JsonObject { ["index"] = _textures++ };
        var result = new JsonObject { ["name"] = material.Name, ["pbrMetallicRoughness"] = surface, ["doubleSided"] = material.IsTwoSided };
        if (material.Alpha != "OPAQUE")
            result["alphaMode"] = material.Alpha;
        if (material.Alpha == "MASK")
            result["alphaCutoff"] = material.AlphaCutoff;
        if (material.IsUnlit)
            result["extensions"] = new JsonObject { ["KHR_materials_unlit"] = new JsonObject() };
        return result;
    }

    private JsonObject WriteAnimation(GltfAnimation animation)
    {
        var (channels, samplers) = (new JsonArray(), new JsonArray());
        foreach (var track in animation.Tracks)
        {
            Add(track.Position, "translation", 3);
            Add(track.Rotation, "rotation", 4);
            Add(track.Scale, "scale", 3);

            void Add(GltfChannel? channel, string path, int size)
            {
                if (channel is null)
                    return;
                channels.Add(new JsonObject { ["sampler"] = samplers.Count, ["target"] = new JsonObject { ["node"] = track.Node, ["path"] = path } });
                samplers.Add(new JsonObject
                {
                    ["input"] = AddTimes(channel.Times),
                    ["output"] = size == 4 ? AddData<Vector4>(channel.Values, Float, "VEC4")
                        : AddData<Vector3>([.. channel.Values.Select(value => value.AsVector3())], Float, "VEC3"),
                });
            }
        }
        return new() { ["name"] = animation.Name, ["channels"] = channels, ["samplers"] = samplers };
    }

    /// <summary>Kości jednego klipu mają zwykle te same klatki, więc ich czasy są w pliku raz.</summary>
    private int AddTimes(float[] times)
    {
        if (_times.TryGetValue(times, out var known))
            return known;
        var added = AddData<float>(times, Float, "SCALAR");
        _accessors[added]!["min"] = Numbers(times[0]);
        _accessors[added]!["max"] = Numbers(times[^1]);
        _times.Add(times, added);
        return added;
    }

    /// <param name="itemsPerElement">Ile elementów tablicy składa się na jedną wartość glTF.</param>
    private int AddData<T>(ReadOnlySpan<T> values, int number, string type, int? target = null, int itemsPerElement = 1) where T : unmanaged
    {
        _accessors.Add(new JsonObject
        {
            ["bufferView"] = AddView(MemoryMarshal.AsBytes(values), target), ["componentType"] = number,
            ["count"] = values.Length / itemsPerElement, ["type"] = type,
        });
        return _accessors.Count - 1;
    }

    private int AddView(ReadOnlySpan<byte> bytes, int? target)
    {
        while (_data.Length % 4 != 0)
            _data.WriteByte(0);
        var view = new JsonObject { ["buffer"] = 0, ["byteOffset"] = _data.Length, ["byteLength"] = bytes.Length };
        if (target is { } kind)
            view["target"] = kind;
        _views.Add(view);
        _data.Write(bytes);
        return _views.Count - 1;
    }

    private static JsonArray List<T>(IEnumerable<T> items, Func<T, JsonNode> write) => [.. items.Select(write)];

    private static JsonArray Numbers(IEnumerable<int> values) => [.. values.Select(value => JsonValue.Create(value))];

    private static JsonArray Numbers(params ReadOnlySpan<float> values)
    {
        var result = new JsonArray();
        foreach (var value in values)
            result.Add(JsonValue.Create(value));
        return result;
    }
}
