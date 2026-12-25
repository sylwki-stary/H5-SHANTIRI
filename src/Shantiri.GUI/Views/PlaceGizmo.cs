using System.Numerics;
using System.Windows;
using System.Windows.Media;
using Shantiri.Core;
using Vector = System.Windows.Vector;

namespace Shantiri.GUI.Views;

/// <summary>Co robią uchwyty na podglądzie.</summary>
public enum PlaceTool
{
    Move,
    Turn,
    Size,
}

/// <summary>Część modelu, którą można ustawić uchwytami.</summary>
/// <param name="Center">Środek części w pozie z pliku.</param>
/// <param name="Axes">Kierunki uchwytów: osie modelu albo osie obróconej części.</param>
/// <param name="Parts">Numery części modelu, które się na nią składają.</param>
public sealed record PlaceTarget(PlaceTool Tool, Vector3 Center, Matrix4x4 Axes, IReadOnlyList<int> Parts);

/// <summary>Ile przeciągnięto od naciśnięcia przycisku myszy.</summary>
/// <param name="Axis">Numer osi albo 3, gdy chodzi o wszystkie naraz.</param>
/// <param name="Move">Przesunięcie w pozie z pliku.</param>
/// <param name="Amount">Obrót w radianach albo ile razy zmieniła się wielkość.</param>
public readonly record struct PlaceDrag(PlaceTool Tool, int Axis, Vector3 Move, float Amount);

/// <summary>
/// Uchwyty narysowane na podglądzie dla jednej kamery i pozy: strzałki, pierścienie albo kwadraty, po jednym na oś, i środkowy dla wszystkich
/// osi. Chodzą za częścią także wtedy, gdy animacja ruszyła jej kośćmi.
/// </summary>
internal sealed class PlaceGizmo
{
    public const int All = 3;

    private const float Length = 84, CenterSize = 9, HeadSize = 7, HitDistance = 9; // W punktach ekranu.
    private const float PixelsPerDouble = 120; // Tyle trzeba przeciągnąć środkowy uchwyt, żeby część była dwa razy większa.
    private const int RingPoints = 48;

    // Oś skierowana prawie w kamerę jest za krótka, żeby ją ciągnąć.
    private const float ShortAxis = 0.12f;
    private static readonly string[] Colors = ["AxisX", "AxisY", "AxisZ"];

    private readonly PlaceTool _tool;
    private readonly Point _center;
    private readonly Vector3 _right, _up;
    private readonly float _unitsPerPixel, _length;
    private readonly Matrix4x4 _back; // Z pozy na podglądzie do pozy z pliku.
    private readonly Vector3[] _axes = new Vector3[3];
    private readonly Point?[] _ends = new Point?[3];
    private readonly Point[]?[] _rings = new Point[]?[3];
    private readonly bool[] _faces = new bool[3];

    private PlaceGizmo(PlaceTarget target, Matrix4x4 pose, Matrix4x4 back, SceneCamera camera, Size area)
    {
        (_tool, _back) = (target.Tool, back);
        var (yawSin, yawCos) = MathF.SinCos(camera.Yaw * MathF.PI / 180);
        var (pitchSin, pitchCos) = MathF.SinCos(camera.Pitch * MathF.PI / 180);
        (_right, _up) = (new(yawCos, yawSin, 0), new(yawSin * pitchSin, -yawCos * pitchSin, pitchCos));
        var forward = new Vector3(-yawSin * pitchCos, yawCos * pitchCos, pitchSin);
        var eye = camera.Target - forward * camera.Distance;
        var pixels = (float)area.Height / 2 / MathF.Tan(camera.FieldOfView * MathF.PI / 360);
        var center = Vector3.Transform(target.Center, pose);
        var depth = Vector3.Dot(center - eye, forward);
        IsVisible = depth > camera.Distance * 0.01f;
        if (!IsVisible)
            return;
        (_center, _unitsPerPixel) = (Project(center), depth / pixels);
        _length = Length * _unitsPerPixel;
        for (var axis = 0; axis < 3; axis++)
        {
            // Strzałka pokazuje do przodu, tak jak suwak, a przód modelu patrzy w stronę ujemnych Y.
            var sign = _tool == PlaceTool.Move && axis == 1 ? -1 : 1;
            var direction = Vector3.TransformNormal(Vector3.TransformNormal(GetAxis(axis) * sign, target.Axes), pose);
            _axes[axis] = direction = direction.LengthSquared() > 0 ? Vector3.Normalize(direction) : GetAxis(axis);
            _faces[axis] = Vector3.Dot(direction, eye - center) > 0;
            if (_tool == PlaceTool.Turn)
            {
                var side = Vector3.Normalize(Vector3.Cross(direction, MathF.Abs(direction.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
                var other = Vector3.Cross(direction, side);
                _rings[axis] = [.. Enumerable.Range(0, RingPoints).Select(i => MathF.SinCos(i * MathF.Tau / RingPoints)).Select(turn => Project(center + (side * turn.Cos + other * turn.Sin) * _length))];
            }
            else if (Project(center + direction * _length) is var end && (end - _center).Length > Length * ShortAxis)
                _ends[axis] = end;
        }

        Point Project(Vector3 place)
        {
            var away = place - eye;
            var scale = pixels / Math.Max(1e-6f, Vector3.Dot(away, forward));
            return new(area.Width / 2 + Vector3.Dot(away, _right) * scale, area.Height / 2 - Vector3.Dot(away, _up) * scale);
        }
    }

    private bool IsVisible { get; }

    /// <summary>Środek części w tej pozie.</summary>
    public Vector3 Center { get; private init; }

    public static PlaceGizmo? Create(PlaceTarget target, ModelContent model, ModelPose? pose, SceneCamera camera, Size area)
    {
        if (area.Width < 1 || area.Height < 1)
            return null;
        var matrix = FindPose(model, target.Parts, pose);
        return Matrix4x4.Invert(matrix, out var back) && new PlaceGizmo(target, matrix, back, camera, area) { Center = Vector3.Transform(target.Center, matrix) } is { IsVisible: true } gizmo ? gizmo : null;
    }

    /// <summary>Średni ruch kości, z którymi idzie część.</summary>
    private static Matrix4x4 FindPose(ModelContent model, IReadOnlyList<int> parts, ModelPose? pose)
    {
        if (pose is not { Bones: { Length: > 0 } bones })
            return Matrix4x4.Identity;
        var (sum, weight) = (Matrix4x4.Identity * 0, 0f);
        foreach (var skin in parts.Where(part => part < model.Parts.Count).SelectMany(part => model.Parts[part].Mesh.Skin))
            for (var i = 0; i < 4; i++)
                if (skin.Position[i] > 0 && (int)(skin.Bones >> i * 8 & 255) is var bone && bone < bones.Length)
                    (sum, weight) = (sum + bones[bone] * skin.Position[i], weight + skin.Position[i]);
        return weight > 0 ? sum * (1 / weight) : Matrix4x4.Identity;
    }

    private static Vector3 GetAxis(int axis) => axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };

    /// <summary>Numer osi uchwytu pod myszą, <see cref="All"/> dla środkowego albo null.</summary>
    public int? Find(Point mouse)
    {
        if (_tool != PlaceTool.Turn && (mouse - _center).Length <= CenterSize + 3)
            return All;
        var found = Enumerable.Range(0, 3).Select(axis => (Axis: axis, Distance: GetDistance(mouse, axis))).MinBy(axis => axis.Distance);
        return found.Distance <= HitDistance ? found.Axis : null;
    }

    private double GetDistance(Point mouse, int axis)
    {
        if (_rings[axis] is { } ring)
            return Enumerable.Range(0, ring.Length).Min(i => GetDistance(mouse, ring[i], ring[(i + 1) % ring.Length]));
        return _ends[axis] is { } end ? GetDistance(mouse, _center, end) : double.MaxValue;
    }

    private static double GetDistance(Point place, Point from, Point to)
    {
        var along = to - from;
        var share = along.LengthSquared > 0 ? Math.Clamp((place - from) * along / along.LengthSquared, 0, 1) : 0;
        return (place - (from + along * share)).Length;
    }

    /// <summary>Zmiana po przeciągnięciu uchwytu między tymi miejscami.</summary>
    public PlaceDrag Drag(int axis, Point from, Point to)
    {
        var mouse = to - from;
        if (_tool == PlaceTool.Turn)
        {
            // Pierścień obraca się razem z miejscem, za które go złapano.
            var ring = _rings[axis]!;
            var nearest = Enumerable.Range(0, ring.Length).MinBy(i => (ring[i] - from).LengthSquared);
            var step = ring[(nearest + 1) % ring.Length] - ring[(nearest + ring.Length - 1) % ring.Length];
            var perRadian = step / (2 * MathF.Tau / ring.Length);
            // Patrząc wzdłuż pierścienia, miejsce pod myszą prawie się nie rusza, więc długość ma dolną granicę.
            return new(_tool, axis, default, (float)(mouse * perRadian / Math.Max(perRadian.LengthSquared, Length * Length * 0.1)));
        }
        if (axis == All)
            return _tool == PlaceTool.Move ? new(_tool, axis, Bring((_right * (float)mouse.X - _up * (float)mouse.Y) * _unitsPerPixel), 1)
                : new(_tool, axis, default, MathF.Pow(2, (float)(mouse.X - mouse.Y) / PixelsPerDouble));
        var line = _ends[axis]!.Value - _center;
        var share = (float)(mouse * line / line.LengthSquared);
        return _tool == PlaceTool.Move ? new(_tool, axis, Bring(_axes[axis] * _length * share), 1) : new(_tool, axis, default, Math.Max(0.05f, 1 + share));

        Vector3 Bring(Vector3 move) => Vector3.TransformNormal(move, _back);
    }

    /// <param name="active">Uchwyt pod myszą albo ciągnięty.</param>
    public void Draw(DrawingContext context, int? active, Func<string, Brush> findColor)
    {
        // Uchwyty zwrócone do kamery leżą na wierzchu.
        foreach (var axis in Enumerable.Range(0, 3).OrderBy(axis => _faces[axis]))
        {
            var color = findColor(axis == active ? "PrimaryText" : Colors[axis]);
            var pen = new Pen(color, axis == active ? 4 : 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (_rings[axis] is { } ring)
                context.DrawGeometry(null, pen, CreateShape(ring));
            else if (_ends[axis] is { } end)
            {
                var along = end - _center;
                along.Normalize();
                var side = new Vector(-along.Y, along.X) * HeadSize;
                context.DrawLine(pen, _center + along * CenterSize, end);
                if (_tool == PlaceTool.Move)
                    context.DrawGeometry(color, null, CreateShape([end + side, end + along * HeadSize * 2, end - side]));
                else
                    context.DrawGeometry(color, null, CreateShape([end + side + along * HeadSize, end - side + along * HeadSize, end - side - along * HeadSize, end + side - along * HeadSize]));
            }
        }
        if (_tool != PlaceTool.Turn)
            context.DrawEllipse(findColor(active == All ? "PrimaryText" : "Accent"), new(findColor("FrameBackground"), 1.5), _center, CenterSize, CenterSize);
    }

    private static StreamGeometry CreateShape(Point[] points)
    {
        var shape = new StreamGeometry();
        using (var pen = shape.Open())
        {
            pen.BeginFigure(points[0], isFilled: true, isClosed: true);
            pen.PolyLineTo(points[1..], isStroked: true, isSmoothJoin: true);
        }
        shape.Freeze();
        return shape;
    }
}
