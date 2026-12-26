using System.Numerics;

namespace Shantiri.Core;

/// <summary>Promień z oka kamery, na przykład przez miejsce wskazane myszą.</summary>
/// <param name="Direction">Nie musi mieć długości 1. W jego długościach liczą się odległości na promieniu.</param>
public readonly record struct SceneRay(Vector3 Start, Vector3 Direction)
{
    public Vector3 GetPoint(float distance) => Start + Direction * distance;

    /// <summary>Ten sam promień w innym układzie. Odległość na nim jest w obu ta sama, bo kierunek nie jest skracany.</summary>
    public SceneRay Transform(Matrix4x4 matrix) => new(Vector3.Transform(Start, matrix), Vector3.TransformNormal(Direction, matrix));

    /// <summary>Odległość do pudełka albo null, gdy promień je mija. Zero, gdy zaczyna się w środku.</summary>
    public float? FindBox(Vector3 min, Vector3 max)
    {
        var (enter, exit) = (0f, float.MaxValue);
        for (var axis = 0; axis < 3; axis++)
        {
            var (start, step) = (Start[axis], Direction[axis]);
            if (step == 0)
            {
                if (start < min[axis] || start > max[axis])
                    return null;
                continue;
            }
            var (first, second) = ((min[axis] - start) / step, (max[axis] - start) / step);
            (enter, exit) = (Math.Max(enter, Math.Min(first, second)), Math.Min(exit, Math.Max(first, second)));
        }
        return enter <= exit ? enter : null;
    }
}
