using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Core;

namespace Shantiri.Animation.Moves;

/// <summary>Zapisuje pozy jako krzywe klipu, klatka po klatce.</summary>
internal static class ClipWriter
{
    public static BoneTrack CreateTrack(string bone, float[] times, BoneTransform[] places)
    {
        var previous = places[0].Rotation;
        return new(bone, CreateCurve(times, [.. places.Select(place => (float[])[place.Position.X, place.Position.Y, place.Position.Z])]),
            CreateCurve(times, [.. places.Select(place =>
            {
                // Gra łączy klatki liczba po liczbie, więc sąsiednie obroty muszą mieć ten sam znak.
                previous = Quaternion.Dot(previous, place.Rotation) < 0 ? -place.Rotation : place.Rotation;
                return (float[])[previous.X, previous.Y, previous.Z, previous.W];
            })]),
            // Pusta krzywa to skala 1.
            places.All(place => place.Scale == Matrix4x4.Identity) ? new(0, [], []) : CreateCurve(times, [.. places.Select(place => place.Scale).Select(scale =>
                (float[])[scale.M11, scale.M21, scale.M31, scale.M12, scale.M22, scale.M32, scale.M13, scale.M23, scale.M33])]));
    }

    public static MotionCurve CreateNumbers(MotionCurve curve, ClipContent clip, float[] times, float[] sources) => curve.Points.Length == 0 ? curve : CreateCurve(times, [.. sources.Select(time =>
    {
        float[] value = [0];
        CurveSampler.TryRead(curve, time, ClipAnimator.FindFrame(clip, time), value);
        return value;
    })], isStepped: curve.Degree == 0);

    // Krzywa pierwszego stopnia łączy klatki prostymi. H5-Render: docs/pseudocode/granny-sampling.md §3 (granny2.dll 5003CFC0)
    private static MotionCurve CreateCurve(float[] times, float[][] values, bool isStepped = false)
    {
        const float same = 1e-6f;
        return values.All(value => value.Zip(values[0]).All(pair => Math.Abs(pair.First - pair.Second) <= same))
            ? new(0, [0], values[0]) : new(isStepped ? 0 : 1, times, [.. values.SelectMany(value => value)]);
    }
}
