using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>
/// Zamienia animację z edytora na klip gry. Kości, których ruch się nie zmienił, zostawia z ich dotychczasowymi krzywymi, a pozostałym zapisuje
/// klatkę po klatce.
/// </summary>
/// <param name="skeleton">Szkielet, z którym model będzie w grze.</param>
/// <param name="size">Wielkość modelu. Od niej zależy, jakie przesunięcie widać.</param>
internal sealed class ClipImporter(GltfScene scene, SceneConverter converter, SkeletonContent skeleton, IAnimator animator, float size)
{
    // Blender zapisuje ruch na nowo, zwykle 24 razy na sekundę, więc liczby nigdy nie wracają takie same.
    private const float SameRotation = 0.99998f; // cos połowy kąta, około 0,7°
    private const float SameScale = 0.01f;
    private const float FrameLength = 1 / 24f;
    private const float DefaultStep = 1 / 30f;

    private readonly float _samePlace = size * 2e-3f;
    private readonly int[] _nodes = FindNodes(scene, converter, skeleton);

    /// <param name="original">Klip z gry albo null, gdy całej animacji w grze nie ma.</param>
    /// <param name="changed">Kości, których ruch jest inny niż w grze.</param>
    /// <returns>Null, gdy nic się nie zmieniło.</returns>
    public ClipContent? Import(GltfAnimation animation, ClipContent? original, out IReadOnlyList<string> changed)
    {
        var end = animation.Duration;
        var step = original is { TimeStep: > 0 } ? original.TimeStep : DefaultStep;
        // Edytor kończy na pełnej klatce, więc koniec może wypaść trochę wcześniej albo później.
        var hasNewLength = original is null || Math.Abs(end - original.Duration) > 1.5f * Math.Max(FrameLength, step);
        var duration = hasNewLength ? Math.Max(end, step) : original!.Duration;
        var tracks = animation.Tracks.GroupBy(track => track.Node).ToDictionary(group => group.Key, group => group.First());
        var known = (original?.Tracks ?? []).DistinctBy(track => track.Bone).ToDictionary(track => track.Bone);

        var isChanged = new (bool Position, bool Rotation, bool Scale)[skeleton.Bones.Count];
        if (hasNewLength)
            Array.Fill(isChanged, (true, true, true));
        else
        {
            float[] moments = [.. animation.Tracks.SelectMany(track => new[] { track.Position, track.Rotation, track.Scale }).Select(channel => channel?.Times ?? [])
                .MaxBy(times => times.Length)?.Where(time => time <= duration) ?? []];
            var found = Sample(moments, tracks);
            var times = ModelExporter.GetTimes(original!);
            for (var bone = 0; bone < isChanged.Length; bone++)
                if (_nodes[bone] >= 0)
                    isChanged[bone] = Compare(ModelExporter.Sample(original!, known.GetValueOrDefault(skeleton.Bones[bone].Name), skeleton.Bones[bone], times, animator, out _), times, found[bone], moments, skeleton.Bones[bone].Parent < 0);
        }
        changed = [.. isChanged.Index().Where(bone => bone.Item != default).Select(bone => skeleton.Bones[bone.Index].Name)];
        if (changed.Count == 0)
            return null;

        var content = (original ?? new(animation.Name, 0, step, [], [], [])) with { Duration = duration, TimeStep = step };
        var frames = ModelExporter.GetTimes(content);
        var places = Sample(frames, tracks);
        var result = new List<BoneTrack>();
        foreach (var (index, bone) in skeleton.Bones.Index())
        {
            var old = known.GetValueOrDefault(bone.Name);
            if (isChanged[index] == default)
            {
                if (old is not null)
                    result.Add(old);
                continue;
            }
            var (position, rotation, scale) = isChanged[index];
            // Bez ścieżki kość stoi w pozie spoczynkowej, więc nowa ścieżka musi mieć komplet krzywych.
            result.Add(new(bone.Name,
                position || old is null ? CreateCurve(frames, places[index], place => [place.Position.X, place.Position.Y, place.Position.Z]) : old.Position,
                rotation || old is null ? CreateRotation(frames, places[index]) : old.Rotation,
                scale || old is null ? CreateScale(frames, places[index]) : old.Scale));
        }
        // Ścieżki, które nie pasują do żadnej kości, należą do innych modeli.
        result.AddRange(content.Tracks.Where(track => skeleton.Bones.All(bone => bone.Name != track.Bone)));
        return content with { Tracks = result };
    }

    private (bool, bool, bool) Compare(GltfTransform[] wanted, float[] times, BoneTransform[] found, float[] moments, bool isRoot)
    {
        var (position, rotation, scale) = (false, false, false);
        foreach (var (index, moment) in moments.Index())
        {
            var place = ModelExporter.ToNode(found[index], isRoot, out _);
            var next = Math.Clamp(Array.BinarySearch(times, moment) is var exact && exact < 0 ? ~exact : exact, 1, times.Length - 1);
            var (from, to) = wanted.Length == 1 ? (wanted[0], wanted[0]) : (wanted[next - 1], wanted[next]);
            var part = Math.Clamp((moment - times[next - 1]) / (times[next] - times[next - 1]), 0, 1);
            position |= Vector3.Distance(place.Position, Vector3.Lerp(from.Position, to.Position, part)) > _samePlace;
            rotation |= Math.Abs(Quaternion.Dot(place.Rotation, Quaternion.Slerp(from.Rotation, to.Rotation, part))) < SameRotation;
            scale |= Vector3.Distance(place.Scale, Vector3.Lerp(from.Scale, to.Scale, part)) > SameScale;
        }
        return (position, rotation, scale);
    }

    /// <summary>Miejsca wszystkich kości względem nadrzędnych, w układzie gry. Kości spoza pliku stoją w pozie spoczynkowej.</summary>
    private BoneTransform[][] Sample(float[] times, Dictionary<int, GltfTrack> tracks)
    {
        var result = new BoneTransform[skeleton.Bones.Count][];
        for (var bone = 0; bone < result.Length; bone++)
            result[bone] = new BoneTransform[times.Length];
        Parallel.For(0, times.Length, frame =>
        {
            var world = new Matrix4x4[scene.Nodes.Count];
            var isReady = new bool[world.Length];
            var places = new Matrix4x4[skeleton.Bones.Count];
            foreach (var (index, bone) in skeleton.Bones.Index())
            {
                var parent = bone.Parent < 0 ? Matrix4x4.Identity : places[bone.Parent];
                if (_nodes[index] < 0)
                {
                    result[index][frame] = bone.Rest;
                    places[index] = ToMatrix(bone.Rest) * parent;
                    continue;
                }
                places[index] = converter.Fit!.GetPlace(index, GetWorld(_nodes[index]) * converter.WorldToGame);
                var place = ExchangeAxes.Split(places[index] * ExchangeAxes.Invert(parent), out _);
                result[index][frame] = new(place.Position, place.Rotation, Matrix4x4.CreateScale(place.Scale));
            }

            Matrix4x4 GetWorld(int node)
            {
                if (isReady[node])
                    return world[node];
                var (_, parent, local, _, _) = scene.Nodes[node];
                if (tracks.TryGetValue(node, out var track))
                    local = new(track.Position?.Read(times[frame], false).AsVector3() ?? local.Position,
                        track.Rotation is { } turn ? Quaternion.Normalize(GltfChannel.ToRotation(turn.Read(times[frame], true))) : local.Rotation,
                        track.Scale?.Read(times[frame], false).AsVector3() ?? local.Scale);
                isReady[node] = true;
                return world[node] = parent < 0 ? local.ToMatrix() : local.ToMatrix() * GetWorld(parent);
            }
        });
        return result;
    }

    private static Matrix4x4 ToMatrix(BoneTransform place)
    {
        var matrix = place.Scale * Matrix4x4.CreateFromQuaternion(place.Rotation);
        matrix.Translation = place.Position;
        return matrix;
    }

    private static int[] FindNodes(GltfScene scene, SceneConverter converter, SkeletonContent skeleton)
    {
        var result = new int[skeleton.Bones.Count];
        Array.Fill(result, -1);
        if (converter.Fit is { } fit)
            foreach (var joint in scene.Skins.SelectMany(skin => skin.Joints))
                if (converter.FindOwnBone(joint) is >= 0 and var bone && result[bone] < 0 && fit.Known.Contains(bone))
                    result[bone] = joint;
        return result;
    }

    // Krzywa pierwszego stopnia łączy klatki prostymi. H5-Render: docs/pseudocode/granny-sampling.md §3 (granny2.dll 5003CFC0)
    private static MotionCurve CreateCurve(float[] times, BoneTransform[] places, Func<BoneTransform, float[]> read)
    {
        float[][] values = [.. places.Select(read)];
        const float same = 1e-6f;
        return values.All(value => value.Zip(values[0]).All(pair => Math.Abs(pair.First - pair.Second) <= same))
            ? new(0, [0], values[0]) : new(1, times, [.. values.SelectMany(value => value)]);
    }

    private static MotionCurve CreateRotation(float[] times, BoneTransform[] places)
    {
        var previous = Quaternion.Identity;
        return CreateCurve(times, places, place =>
        {
            // Gra łączy klatki liczba po liczbie, więc sąsiednie obroty muszą mieć ten sam znak.
            previous = Quaternion.Dot(previous, place.Rotation) < 0 ? -place.Rotation : place.Rotation;
            return [previous.X, previous.Y, previous.Z, previous.W];
        });
    }

    // Pusta krzywa to skala 1.
    private static MotionCurve CreateScale(float[] times, BoneTransform[] places) => places.All(place => place.Scale == Matrix4x4.Identity) ? new(0, [], [])
        : CreateCurve(times, places, place => [place.Scale.M11, 0, 0, 0, place.Scale.M22, 0, 0, 0, place.Scale.M33]);
}
