using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Core;
using Pointer = Shantiri.Assets.Content.GrannyFile.Pointer;

namespace Shantiri.Assets.Exchange;

/// <summary>
/// Zapisuje ruch i szkielet w formacie Granny 2. Wychodzi od pliku z gry i podmienia w nim tylko ścieżki albo kości, więc nazwy, znaczniki
/// i wszystko, czego program nie zna, zostaje. Miejsca pól są w <see cref="GrannyReader"/>.
/// </summary>
// H5-Render: docs/pseudocode/granny.md §4 i §6, docs/pseudocode/granny-sampling.md §1, §2 i §5
internal static class GrannyWriter
{
    private const int RootModels = 0x3C, RootSkeletons = 0x1C, RootGroups = 0x44, RootAnimations = 0x4C;
    private const int TransformSize = 0x44;

    /// <param name="original">Klip z gry albo null, gdy ma powstać całkiem nowy plik.</param>
    /// <param name="root">Nazwa kości głównej, dla nowego pliku. W plikach gry tak samo nazywa się grupa ścieżek i model ze szkieletem.</param>
    public static byte[] WriteClip(byte[]? original, ClipContent clip, string root)
    {
        var file = original is null ? CreateClip(clip, root) : new GrannyFile(original);
        var isOld = file.Tag == GrannyReader.OldTag;
        if (file.Items(file.Root + RootAnimations).FirstOrDefault() is not { } animation || file.Items(animation + (isOld ? 0x0C : 0x10)).FirstOrDefault() is not { } group)
            throw new InvalidDataException("Klip z gry nie ma żadnego ruchu, więc nie da się go podmienić.");
        file.Set(animation + 4, clip.Duration);
        file.Set(animation + 8, clip.TimeStep);

        var writer = new Writer(file, group.Section);
        // Przy bicie 2 flag grupy biblioteka szuka ścieżek połówkowo, więc muszą leżeć w kolejności nazw. H5-Render: docs/pseudocode/granny-sampling.md §5
        BoneTrack[] tracks = [.. clip.Tracks.OrderBy(track => track.Bone, StringComparer.Ordinal)];
        var list = file.Add(group.Section, new byte[tracks.Length * GrannyReader.BoneTrackSize]);
        foreach (var (index, track) in tracks.Index())
        {
            var at = list + index * GrannyReader.BoneTrackSize;
            file.Point(at, writer.AddText(track.Bone));
            writer.WriteCurve(at + 0x04, track.Position);
            writer.WriteCurve(at + 0x18, track.Rotation);
            writer.WriteCurve(at + 0x2C, track.Scale);
        }
        if (original is not null)
            WriteTimes(file, writer, group, isOld, GrannyReader.ReadClip(original), clip);
        else
            AddTimes(file, writer, group, clip);
        file.Set(group + 0x0C, tracks.Length);
        file.Point(group + 0x10, tracks.Length > 0 ? list : null);
        return file.Write();
    }

    /// <summary>Znaczniki i liczby zmienne w czasie, na przykład przezroczystość. Klip o innym tempie musi mieć je w innych chwilach.</summary>
    private static void WriteTimes(GrannyFile file, Writer writer, Pointer group, bool isOld, ClipContent old, ClipContent clip)
    {
        var (start, size) = isOld ? (0x04, 0x04 + GrannyReader.CurveSize) : (0x08, 0x08 + GrannyReader.CurveSize);
        if (clip.Numbers.Count == old.Numbers.Count && file.Follow(group + 0x08) is { } numbers)
            foreach (var (index, (before, after)) in old.Numbers.Zip(clip.Numbers).Index())
                if (before.Curve.Degree != after.Curve.Degree || !before.Curve.Knots.AsSpan().SequenceEqual(after.Curve.Knots) || !before.Curve.Points.AsSpan().SequenceEqual(after.Curve.Points))
                    writer.WriteCurve(numbers + (index * size + start), after.Curve);
        if (!clip.Markers.SequenceEqual(old.Markers))
            WriteMarkers(file, writer, group, isOld, clip.Markers);
    }

    /// <summary>Znaczniki i liczby w całkiem nowym pliku, który zawsze ma nowszy układ pól.</summary>
    private static void AddTimes(GrannyFile file, Writer writer, Pointer group, ClipContent clip)
    {
        const int start = 0x08, size = start + GrannyReader.CurveSize;
        if (clip.Numbers.Count > 0)
        {
            var numbers = file.Add(group.Section, new byte[clip.Numbers.Count * size]);
            foreach (var (index, track) in clip.Numbers.Index())
            {
                file.Point(numbers + index * size, writer.AddText(track.Name));
                writer.WriteCurve(numbers + (index * size + start), track.Curve);
            }
            file.Set(group + 0x04, clip.Numbers.Count);
            file.Point(group + 0x08, numbers);
        }
        if (clip.Markers.Count > 0)
            WriteMarkers(file, writer, group, false, clip.Markers);
    }

    // Lista ścieżek z tekstem, a w niej nazwa ścieżki i wpisy {czas, tekst}. H5-Render: docs/pseudocode/granny.md §4 (TextTracks)
    private static void WriteMarkers(GrannyFile file, Writer writer, Pointer group, bool isOld, IReadOnlyList<ClipMarker> list)
    {
        const int markerSize = 8, trackSize = 0x0C;
        var place = group + (isOld ? 0x14 : 0x1C);
        if (file.Follow(place + 4) is not { } texts)
        {
            texts = file.Add(group.Section, new byte[trackSize]);
            file.Point(texts, writer.AddText(""));
            file.Set(place, 1);
            file.Point(place + 4, texts);
        }
        var markers = file.Add(group.Section, new byte[list.Count * markerSize]);
        foreach (var (index, marker) in list.Index())
        {
            file.Set(markers + index * markerSize, marker.Time);
            file.Point(markers + (index * markerSize + 4), writer.AddText(marker.Text));
        }
        file.Set(texts + 4, list.Count);
        file.Point(texts + 8, list.Count > 0 ? markers : null);
    }

    /// <param name="original">Szkielet z gry albo null, gdy ma powstać całkiem nowy plik.</param>
    public static byte[] WriteSkeleton(byte[]? original, SkeletonContent skeleton)
    {
        var file = original is null ? CreateSkeleton(skeleton) : new GrannyFile(original);
        if (file.Items(file.Root + RootModels).FirstOrDefault() is not { } model || file.Follow(model + 4) is not { } target)
            throw new InvalidDataException("Plik z gry nie zawiera szkieletu.");
        var writer = new Writer(file, target.Section);
        var bones = file.Add(target.Section, new byte[skeleton.Bones.Count * GrannyReader.BoneSize]);
        foreach (var (index, bone) in skeleton.Bones.Index())
        {
            var at = bones + index * GrannyReader.BoneSize;
            file.Point(at, writer.AddText(bone.Name));
            file.Set(at + 4, bone.Parent);
            const int hasPosition = 1, hasRotation = 2, hasScale = 4;
            file.Set(at + 8, hasPosition | hasRotation | (bone.Rest.Scale == Matrix4x4.Identity ? 0 : hasScale));
            writer.WriteTransform(at + 8, bone.Rest);
            writer.WriteFloats(at + 0x4C, MemoryMarshal.Cast<Matrix4x4, float>([bone.InverseBind]));
        }
        file.Set(target + 4, skeleton.Bones.Count);
        file.Point(target + 8, bones);
        return file.Write();
    }

    private static GrannyFile CreateClip(ClipContent clip, string root)
    {
        var file = GrannyFile.CreateEmpty();
        var writer = new Writer(file, 0);
        const int animationSize = 0x18, groupSize = 0x90;
        var (animation, group) = (file.Add(0, new byte[animationSize]), file.Add(0, new byte[groupSize]));
        file.Point(animation, writer.AddText(clip.Name));
        file.Point(group, writer.AddText(root));
        file.Set(animation + 0x0C, 1f);
        writer.WriteTransform(group + 0x24, new(Vector3.Zero, Quaternion.Identity, Matrix4x4.Identity));
        writer.AddList(animation + 0x10, group);
        writer.AddList(file.Root + RootGroups, group);
        writer.AddList(file.Root + RootAnimations, animation);
        return file;
    }

    private static GrannyFile CreateSkeleton(SkeletonContent skeleton)
    {
        var file = GrannyFile.CreateEmpty();
        var writer = new Writer(file, 0);
        const int modelSize = 0x60, skeletonSize = 0x20;
        var (model, target) = (file.Add(0, new byte[modelSize]), file.Add(0, new byte[skeletonSize]));
        file.Point(model, writer.AddText(skeleton.Bones[0].Name));
        file.Point(target, writer.AddText(skeleton.Name));
        file.Point(model + 4, target);
        writer.WriteTransform(model + 8, new(Vector3.Zero, Quaternion.Identity, Matrix4x4.Identity));
        writer.AddList(file.Root + RootSkeletons, target);
        writer.AddList(file.Root + RootModels, model);
        return file;
    }

    private sealed class Writer(GrannyFile file, int section)
    {
        private readonly Dictionary<string, Pointer> _texts = [];

        public Pointer AddText(string text)
        {
            if (!_texts.TryGetValue(text, out var known))
                _texts.Add(text, known = file.Add(section, [.. Encoding.Latin1.GetBytes(text), 0]));
            return known;
        }

        /// <summary>Lista z jednym elementem, zapisana jako liczba i wskaźnik na tablicę wskaźników.</summary>
        public void AddList(Pointer at, Pointer item)
        {
            var array = file.Add(section, new byte[4]);
            file.Point(array, item);
            file.Set(at, 1);
            file.Point(at + 4, array);
        }

        public void WriteCurve(Pointer at, MotionCurve curve)
        {
            file.Set(at, curve.Degree);
            file.Set(at + 4, curve.Knots.Length);
            file.Point(at + 8, curve.Knots.Length > 0 ? AddFloats(curve.Knots) : null);
            file.Set(at + 12, curve.Points.Length);
            file.Point(at + 16, curve.Points.Length > 0 ? AddFloats(curve.Points) : null);
        }

        /// <summary>Miejsce, obrót i skala. Flagi stojące na początku zostają bez zmian.</summary>
        public void WriteTransform(Pointer at, BoneTransform transform)
        {
            var (position, rotation, scale) = transform;
            float[] values =
            [
                position.X, position.Y, position.Z, rotation.X, rotation.Y, rotation.Z, rotation.W,
                scale.M11, scale.M21, scale.M31, scale.M12, scale.M22, scale.M32, scale.M13, scale.M23, scale.M33,
            ];
            WriteFloats(at + (TransformSize - values.Length * 4), values);
        }

        public void WriteFloats(Pointer at, ReadOnlySpan<float> values)
        {
            foreach (var value in values)
            {
                file.Set(at, value);
                at += 4;
            }
        }

        private Pointer AddFloats(float[] values) => file.Add(section, MemoryMarshal.AsBytes<float>(values));
    }
}
