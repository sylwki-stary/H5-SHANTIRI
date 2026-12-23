using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Położenie i osie kamery oraz cztery wiersze macierzy, która zamienia punkt świata na punkt obrazu.</summary>
internal sealed record ViewTransform(Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up, Vector4[] Rows)
{
    private const float DepthRange = 5000;

    /// <param name="center">Środek modelu.</param>
    /// <param name="radius">Promień kuli wokół modelu.</param>
    public static ViewTransform Create(SceneCamera camera, Vector3 center, float radius, float aspect)
    {
        // H5-Render: docs/engine/16-camera.md, VA 007CD4F0 (Forward), 007CD600 (Right), 007CD120 (Up)
        var (yawSin, yawCos) = MathF.SinCos(camera.Yaw * MathF.PI / 180);
        var (pitchSin, pitchCos) = MathF.SinCos(camera.Pitch * MathF.PI / 180);
        var forward = new Vector3(-yawSin * pitchCos, yawCos * pitchCos, pitchSin);
        var right = new Vector3(yawCos, yawSin, 0);
        var up = Vector3.Cross(right, forward);
        var eye = camera.Target - forward * camera.Distance;

        // Tylko tyle głębi, ile zajmuje model, bo jej dokładność jest ograniczona.
        var middle = Vector3.Dot(center - eye, forward);
        var far = Math.Max(middle + radius, 0.001f) * 1.01f;
        var near = Math.Max((middle - radius) * 0.99f, far / DepthRange);
        var scale = 1 / MathF.Tan(camera.FieldOfView * MathF.PI / 360);
        var depth = far / (far - near);
        return new(eye, forward, right, up,
        [
            Row(right * (scale / aspect), 0),
            Row(up * scale, 0),
            Row(forward * depth, -near * depth),
            Row(forward, 0),
        ]);

        Vector4 Row(Vector3 axis, float offset) => new(axis, offset - Vector3.Dot(axis, eye));
    }
}
