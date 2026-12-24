using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Zamienia model z gry na scenę glTF. Czego glTF nie zna, trafia do uwag.</summary>
internal sealed class ModelExporter(ExchangeSource source, IAnimator animator)
{
    private const float SameValue = 1e-5f;

    private readonly List<string> _notes = [];

    public (GltfScene Scene, IReadOnlyList<string> Notes) Export()
    {
        var (images, materials) = CreateMaterials();
        // Wspólny węzeł nad kośćmi i siatkami. Blender robi z niego obiekt szkieletu.
        var nodes = new List<GltfNode> { new(source.File.ShortName, -1, GltfTransform.Identity) };
        var bones = source.Skeleton?.Bones ?? [];
        const int firstBone = 1;
        foreach (var bone in bones)
            nodes.Add(new(bone.Name, bone.Parent < 0 ? 0 : bone.Parent + firstBone, GetRest(bone)));

        var meshes = new List<GltfMesh>();
        foreach (var parts in source.Parts.GroupBy(part => part.Mesh))
        {
            nodes.Add(new(parts.First().Name, 0, GltfTransform.Identity, meshes.Count, parts.Any(part => part.Content.Skin.Length > 0) && bones.Count > 0 ? 0 : -1));
            meshes.Add(new(parts.First().Name, [.. parts.Select(CreatePart)]));
        }
        GltfSkin[] skins = bones.Count == 0 ? [] :
            [new([.. Enumerable.Range(firstBone, bones.Count)], [.. bones.Select(bone => ExchangeAxes.ToGame * bone.InverseBind)])];

        GltfAnimation[] animations = [.. source.Clips.Select(clip => new GltfAnimation(clip.Name, CreateTracks(clip.Content, firstBone)))];
        Describe();
        return (new(nodes, meshes, materials, images, skins, animations, []), _notes);
    }

    /// <summary>Część siatki w układzie glTF.</summary>
    public static GltfPrimitive CreatePart(SourcePart part)
    {
        var vertices = part.Content.Vertices;
        return new([.. vertices.Select(vertex => Vector3.Transform(vertex.Position, ExchangeAxes.ToGltf))],
            // Zapis w bajtach skraca normalną, a glTF wymaga długości jeden.
            [.. vertices.Select(vertex => Vector3.TransformNormal(Normalize(vertex.Normal), ExchangeAxes.ToGltf))],
            [.. vertices.Select(vertex => vertex.Texture)], vertices.Any(vertex => vertex.Texture2 != Vector2.Zero) ? [.. vertices.Select(vertex => vertex.Texture2)] : [],
            [.. part.Content.Skin.Select(skin => ReadInfluences(skin).ToArray())], [.. part.Content.Indices.Select(index => (int)index)], part.Material);
    }

    /// <summary>Kości, których gra naprawdę używa. Pojedyncza ma zawsze pełną wagę.</summary>
    // H5-Render: docs/pseudocode/skinning.md; to samo robi Render/Models/Skinning.cs
    public static IEnumerable<GltfInfluence> ReadInfluences(SkinWeights skin)
    {
        if ((skin.Normal >> 8 & 255) == 0)
        {
            yield return new((int)(skin.Bones & 255), 1);
            yield break;
        }
        for (var i = 0; i < 4 && (skin.Normal >> i * 8 & 255) != 0; i++)
            if (skin.Position[i] > 0)
                yield return new((int)(skin.Bones >> i * 8 & 255), skin.Position[i]);
    }

    private static Vector3 Normalize(Vector3 vector) => vector.LengthSquared() > 1e-6f ? Vector3.Normalize(vector) : Vector3.UnitZ;

    private static GltfTransform GetRest(Bone bone) => ToNode(bone.Rest, bone.Parent < 0, out _);

    /// <summary>Miejsce kości jako węzeł. Zmiana osi jest w kości głównej, więc pozostałe mają te same liczby co w grze.</summary>
    public static GltfTransform ToNode(BoneTransform place, bool isRoot, out bool isExact)
    {
        if (place.Scale == Matrix4x4.Identity)
        {
            isExact = true;
            var rotation = Quaternion.Normalize(place.Rotation);
            return isRoot ? new(Vector3.Transform(place.Position, ExchangeAxes.ToGltf), Quaternion.Concatenate(rotation, AxisRotation), Vector3.One)
                : new(place.Position, rotation, Vector3.One);
        }
        var matrix = place.Scale * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(place.Rotation));
        matrix.Translation = place.Position;
        return ExchangeAxes.Split(isRoot ? matrix * ExchangeAxes.ToGltf : matrix, out isExact);
    }

    private static readonly Quaternion AxisRotation = Quaternion.CreateFromRotationMatrix(ExchangeAxes.ToGltf);

    private List<GltfTrack> CreateTracks(ClipContent clip, int firstBone)
    {
        var times = GetTimes(clip);
        var tracks = clip.Tracks.DistinctBy(track => track.Bone).ToDictionary(track => track.Bone);
        var result = new List<GltfTrack>();
        var skewed = new List<string>();
        foreach (var (index, bone) in source.Skeleton!.Bones.Index())
        {
            var rest = GetRest(bone);
            var frames = Sample(clip, tracks.GetValueOrDefault(bone.Name), bone, times, animator, out var isExact);
            if (!isExact)
                skewed.Add(bone.Name);
            // Bez kanału edytor bierze pozę, w której połączono siatkę z kośćmi, a nie zawsze jest nią poza spoczynkowa.
            var bind = ExchangeAxes.Split(GetBind(index), out _);
            bool isAtRest = IsSame(rest, bind);
            result.Add(new(index + firstBone,
                Create(frames, frame => new(frame.Position, 0), isAtRest ? new(rest.Position, 0) : null),
                Create(frames, frame => GltfChannel.ToVector(frame.Rotation), isAtRest ? GltfChannel.ToVector(rest.Rotation) : null),
                Create(frames, frame => new(frame.Scale, 0), isAtRest ? new(rest.Scale, 0) : null)));
        }
        if (skewed.Count > 0)
            _notes.Add($"Pochylenie kości nie mieści się w formacie .glb, więc w edytorze ruch może się trochę różnić: {string.Join(", ", skewed.Distinct().Take(5))}.");
        return [.. result.Where(track => track.Position is not null || track.Rotation is not null || track.Scale is not null)];

        GltfChannel? Create(GltfTransform[] frames, Func<GltfTransform, Vector4> read, Vector4? rest)
        {
            Vector4[] values = [.. frames.Select(read)];
            if (values.Any(value => (value - values[0]).Length() > SameValue))
                return new(times, values);
            return rest is { } same && (values[0] - same).Length() <= SameValue ? null : new([0], [values[0]]);
        }
    }

    /// <summary>Miejsce kości względem nadrzędnej, w którym połączono ją z siatką, w układzie glTF.</summary>
    private Matrix4x4 GetBind(int index)
    {
        var bone = source.Skeleton!.Bones[index];
        return ExchangeAxes.Invert(bone.InverseBind) * (bone.Parent < 0 ? ExchangeAxes.ToGltf : source.Skeleton.Bones[bone.Parent].InverseBind);
    }

    private static bool IsSame(GltfTransform a, GltfTransform b) => Vector3.Distance(a.Position, b.Position) < 1e-4f
        && Math.Abs(Quaternion.Dot(a.Rotation, b.Rotation)) > 1 - 1e-6f && Vector3.Distance(a.Scale, b.Scale) < 1e-3f;

    /// <summary>Chwile, w których klip ma klatki.</summary>
    public static float[] GetTimes(ClipContent clip)
    {
        var step = clip.TimeStep > 0 ? clip.TimeStep : 1 / 30f;
        var last = Math.Max(1, (int)MathF.Round(clip.Duration / step));
        return [.. Enumerable.Range(0, last).Select(frame => frame * step), Math.Max(clip.Duration, (last - 0.5f) * step)];
    }

    /// <summary>Ruch jednej kości, klatka po klatce. Kość bez ścieżki stoi w pozie spoczynkowej.</summary>
    public static GltfTransform[] Sample(ClipContent clip, BoneTrack? track, Bone bone, float[] times, IAnimator animator, out bool isExact)
    {
        isExact = true;
        var frames = new GltfTransform[track is null ? 1 : times.Length];
        for (var i = 0; i < frames.Length; i++)
        {
            frames[i] = ToNode(track is null ? bone.Rest : animator.GetTransform(clip, track, times[i]), bone.Parent < 0, out var isFrameExact);
            isExact &= isFrameExact;
            // Edytory łączą klatki liczba po liczbie, więc sąsiednie obroty muszą mieć ten sam znak.
            if (i > 0 && Quaternion.Dot(frames[i - 1].Rotation, frames[i].Rotation) < 0)
                frames[i] = frames[i] with { Rotation = -frames[i].Rotation };
        }
        return frames;
    }

    private (List<GltfImage> Images, List<GltfMaterial> Materials) CreateMaterials()
    {
        var (images, names) = (new List<GltfImage>(), new UniqueNames());
        var known = new Dictionary<ResourceFile, int>();
        var materials = new List<GltfMaterial>();
        foreach (var material in source.Materials)
        {
            var image = -1;
            if (material is { Texture: { } file, Look.Texture: { } texture } && !known.TryGetValue(file, out image))
            {
                known.Add(file, image = images.Count);
                images.Add(new(names.Add(Path.GetFileNameWithoutExtension(file.ShortName)), PngFile.Write(texture.Levels[0])));
            }
            materials.Add(new(material.Name, new(material.Look.Color, 1), image)
            {
                Alpha = material.Look.Alpha switch { MaterialAlpha.Opaque => "OPAQUE", MaterialAlpha.Test => "MASK", _ => "BLEND" },
                AlphaCutoff = AlphaCutoff,
                IsTwoSided = material.Look.IsTwoSided,
                IsUnlit = material.Look.IsSelfLit,
                WrapX = material.Look.Texture?.WrapX ?? true,
                WrapY = material.Look.Texture?.WrapY ?? true,
            });
        }
        return (images, materials);
    }

    // H5-Render: docs/pseudocode/materials.md, VA 00898E10
    private const float AlphaCutoff = 0x78 / 255f;

    private void Describe()
    {
        List("Połysk i odbicia widać dopiero w grze", look => look.Gloss is not null || look.IsMirror);
        List("Drugiej tekstury i szczegółów edytor nie pokaże", look => look.Bump is not null || look.Detail is not null);
        List("Ruch tekstury widać dopiero w grze", look => look.Spin != 0 || look.Scroll != 0);
        List("Specjalny materiał, na przykład wodę, edytor pokaże jako zwykłą teksturę", look => look.Kind != MaterialKind.Generic);
        List("Dodawanie koloru do tła widać dopiero w grze", look => look.IsAdditive);
        _notes.AddRange(source.Problems);

        void List(string text, Func<ModelMaterial, bool> applies)
        {
            string[] names = [.. source.Materials.Where(material => applies(material.Look)).Select(material => material.Name)];
            if (names.Length > 0)
                _notes.Add($"{text}: {string.Join(", ", names)}.");
        }
    }
}
