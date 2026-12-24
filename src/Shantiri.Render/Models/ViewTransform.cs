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
        var level = new Vector3(yawCos, yawSin, 0);
        var (rollSin, rollCos) = MathF.SinCos(camera.Roll * MathF.PI / 180);
        var right = level * rollCos - Vector3.Cross(level, forward) * rollSin;
        var up = Vector3.Cross(right, forward);
        var eye = FindEye(camera);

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

    // H5-Render: docs/engine/16-camera.md, VA 007CD770
    public static Vector3 FindEye(SceneCamera camera)
    {
        var (yawSin, yawCos) = MathF.SinCos(camera.Yaw * MathF.PI / 180);
        var (pitchSin, pitchCos) = MathF.SinCos(camera.Pitch * MathF.PI / 180);
        return camera.Target - new Vector3(-yawSin * pitchCos, yawCos * pitchCos, pitchSin) * camera.Distance;
    }

    /// <summary>
    /// Ta sama kamera odbita w poziomej tafli. Obraz wychodzi do góry nogami, więc punkt odbicia leży w nim tam, gdzie na ekranie punkt tafli,
    /// a trójkąty zachowują swoją stronę.
    /// </summary>
    /// <param name="level">Wysokość tafli.</param>
    // H5-Render: docs/pseudocode/lighting.md §7, VA 00C45680; docs/pseudocode/water-sky.md §4 (macierz diag(1, -1, 1, 1))
    public static ViewTransform CreateMirrored(SceneCamera camera, Vector3 center, float radius, float aspect, float level)
    {
        var view = Create(camera, Flip(center, level), radius, aspect);
        Vector4[] rows = [.. view.Rows.Select(row => new Vector4(row.X, row.Y, -row.Z, row.W + 2 * level * row.Z))];
        rows[1] = -rows[1];
        return new(Flip(view.Eye, level), Flip(view.Forward, 0), Flip(view.Right, 0), Flip(view.Up, 0), rows);

        static Vector3 Flip(Vector3 value, float level) => value with { Z = 2 * level - value.Z };
    }

    /// <summary>Czy pudełko może być widoczne. Pewne jest tylko to, że niewidoczne leży całe po złej stronie jednej z krawędzi obrazu.</summary>
    /// <param name="half">Połowa wielkości pudełka.</param>
    public bool Sees(Vector3 center, Vector3 half)
    {
        return IsInside(Rows[3] + Rows[0]) && IsInside(Rows[3] - Rows[0]) && IsInside(Rows[3] + Rows[1]) && IsInside(Rows[3] - Rows[1]) && IsInside(Rows[3]);

        bool IsInside(Vector4 plane)
        {
            var side = new Vector3(plane.X, plane.Y, plane.Z);
            return Vector3.Dot(side, center) + plane.W + Vector3.Dot(Vector3.Abs(side), half) >= 0;
        }
    }

    /// <summary>Jaką częścią wysokości obrazu jest coś o tym promieniu w tym miejscu.</summary>
    public float FindSize(Vector3 center, float radius)
    {
        var depth = Vector3.Dot(center - Eye, Forward) - radius;
        return depth <= 0 ? 1 : radius * new Vector3(Rows[1].X, Rows[1].Y, Rows[1].Z).Length() / depth;
    }

    /// <summary>Płaszczyzna świata w układzie obrazu.</summary>
    public Vector4 FindClipPlane(Vector4 plane)
    {
        var matrix = new Matrix4x4(Rows[0].X, Rows[0].Y, Rows[0].Z, Rows[0].W, Rows[1].X, Rows[1].Y, Rows[1].Z, Rows[1].W,
            Rows[2].X, Rows[2].Y, Rows[2].Z, Rows[2].W, Rows[3].X, Rows[3].Y, Rows[3].Z, Rows[3].W);
        return Matrix4x4.Invert(matrix, out var inverse) ? Vector4.Transform(plane, inverse) : default;
    }
}
