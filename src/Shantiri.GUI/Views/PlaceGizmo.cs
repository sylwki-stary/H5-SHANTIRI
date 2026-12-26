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

    /// <summary>Kształt części. Zmieniają go tylko suwaki.</summary>
    Shape,
}

/// <summary>Część modelu, którą można ustawić uchwytami.</summary>
/// <param name="Center">Środek części w pozie z pliku.</param>
/// <param name="Axes">Kierunki uchwytów: osie modelu albo osie obróconej części.</param>
/// <param name="Parts">Numery części modelu, które się na nią składają.</param>
public sealed record PlaceTarget(PlaceTool Tool, Vector3 Center, Matrix4x4 Axes, IReadOnlyList<int> Parts)
{
    /// <summary>Jedyna kość, z którą idą uchwyty, na przykład przy efekcie, albo null, gdy idą za częściami.</summary>
    public int? Bone { get; init; }

    /// <summary>Kierunki uchwytów to osie świata. Nie zależą wtedy od tego, jak w tej chwili animacji obrócone są kości.</summary>
    public bool IsStraight { get; init; }

    /// <summary>Co proporcje ciała robią z ruchem części, zanim zobaczy go podgląd.</summary>
    public Matrix4x4 Stretch { get; init; } = Matrix4x4.Identity;

    /// <summary>Z pozy, w której jest <see cref="Center"/>, do pozy z pliku.</summary>
    public Matrix4x4 Frame { get; init; } = Matrix4x4.Identity;
}

/// <summary>Ile przeciągnięto od naciśnięcia przycisku myszy.</summary>
/// <param name="Axis">Numer osi, 3, gdy chodzi o wszystkie naraz, albo dalszy, gdy o płaszczyznę.</param>
/// <param name="Move">Przesunięcie w pozie, w której jest <see cref="PlaceTarget.Center"/>.</param>
/// <param name="Around">Oś obrotu w tej samej pozie.</param>
/// <param name="Amount">Obrót w radianach albo ile razy zmieniła się wielkość.</param>
public readonly record struct PlaceDrag(PlaceTool Tool, int Axis, Vector3 Move, Vector3 Around, float Amount);

/// <summary>
/// Uchwyty narysowane na podglądzie dla jednej kamery i pozy: strzałki, pierścienie albo kwadraty, po jednym na oś, i środkowy dla wszystkich
/// osi. Przy przesuwaniu są jeszcze pola między strzałkami, które ruszają częścią w jednej płaszczyźnie. Chodzą za częścią także wtedy, gdy animacja ruszyła jej kośćmi.
/// </summary>
internal sealed class PlaceGizmo
{
    public const int All = 3;

    /// <summary>Od tego numeru idą płaszczyzny, w kolejności osi, do których są prostopadłe.</summary>
    private const int Plane = 4;

    private const float PlaneStart = 0.32f, PlaneEnd = 0.6f; // Gdzie na strzałkach zaczyna się i kończy pole między nimi.
    private const float ThinPlane = 0.15f; // Płaszczyzna widziana prawie z boku jest za wąska, żeby w niej ciągnąć.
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
    private readonly Point[]?[] _planes = new Point[]?[3];

    private PlaceGizmo(PlaceTarget target, Matrix4x4 pose, Matrix4x4 back, SceneCamera camera, Size area)
    {
        (_tool, _back) = (target.Tool, back);
        var view = new ScreenView(camera, area);
        (_right, _up) = (view.Right, view.Up);
        var center = Vector3.Transform(target.Center, pose);
        IsVisible = view.CanSee(center);
        if (!IsVisible)
            return;
        (_center, _unitsPerPixel) = (view.Project(center), view.GetDepth(center) / view.Pixels);
        _length = Length * _unitsPerPixel;
        for (var axis = 0; axis < 3; axis++)
        {
            // Strzałka pokazuje do przodu, tak jak suwak, a przód modelu patrzy w stronę ujemnych Y.
            var sign = _tool == PlaceTool.Move && axis == 1 ? -1 : 1;
            var direction = GetAxis(axis) * sign;
            if (!target.IsStraight)
                direction = Vector3.TransformNormal(Vector3.TransformNormal(direction, target.Axes * target.Stretch), pose);
            _axes[axis] = direction = direction.LengthSquared() > 0 ? Vector3.Normalize(direction) : GetAxis(axis);
            _faces[axis] = Vector3.Dot(direction, view.Eye - center) > 0;
            if (_tool == PlaceTool.Turn)
            {
                var side = Vector3.Normalize(Vector3.Cross(direction, MathF.Abs(direction.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
                var other = Vector3.Cross(direction, side);
                _rings[axis] = [.. Enumerable.Range(0, RingPoints).Select(i => MathF.SinCos(i * MathF.Tau / RingPoints)).Select(turn => view.Project(center + (side * turn.Cos + other * turn.Sin) * _length))];
            }
            else if (view.Project(center + direction * _length) is var end && (end - _center).Length > Length * ShortAxis)
                _ends[axis] = end;
        }
        if (_tool != PlaceTool.Move)
            return;
        for (var axis = 0; axis < 3; axis++)
        {
            var (first, second) = FindSides(axis);
            if (_ends[first] is not { } one || _ends[second] is not { } other || Math.Abs(Vector.CrossProduct(one - _center, other - _center)) < ThinPlane * Length * Length)
                continue;
            _planes[axis] = [.. new[] { (PlaneStart, PlaneStart), (PlaneEnd, PlaneStart), (PlaneEnd, PlaneEnd), (PlaneStart, PlaneEnd) }
                .Select(corner => view.Project(center + (_axes[first] * corner.Item1 + _axes[second] * corner.Item2) * _length))];
        }
    }

    /// <summary>Osie, które leżą w płaszczyźnie prostopadłej do tej.</summary>
    private static (int First, int Second) FindSides(int axis) => ((axis + 1) % 3, (axis + 2) % 3);

    private bool IsVisible { get; }

    /// <summary>Środek części w tej pozie.</summary>
    public Vector3 Center { get; private init; }

    public static PlaceGizmo? Create(PlaceTarget target, ModelContent model, ModelPose? pose, SceneCamera camera, Size area)
    {
        if (area.Width < 1 || area.Height < 1)
            return null;
        var matrix = target.Bone is { } bone ? target.Frame * (pose is { Bones: { } bones } && bone < bones.Length ? bones[bone] : Matrix4x4.Identity) : FindPose(model, target.Parts, pose);
        return Matrix4x4.Invert(target.Stretch * matrix, out var back) && new PlaceGizmo(target, matrix, back, camera, area) { Center = Vector3.Transform(target.Center, matrix) } is { IsVisible: true } gizmo ? gizmo : null;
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

    /// <summary>Numer osi albo płaszczyzny uchwytu pod myszą, <see cref="All"/> dla środkowego albo null.</summary>
    public int? Find(Point mouse)
    {
        if (_tool != PlaceTool.Turn && (mouse - _center).Length <= CenterSize + 3)
            return All;
        for (var axis = 0; axis < 3; axis++)
            if (_planes[axis] is { } plane && Contains(plane, mouse))
                return Plane + axis;
        var found = Enumerable.Range(0, 3).Select(axis => (Axis: axis, Distance: GetDistance(mouse, axis))).MinBy(axis => axis.Distance);
        return found.Distance <= HitDistance ? found.Axis : null;
    }

    private static bool Contains(Point[] shape, Point place)
    {
        double[] sides = [.. shape.Select((corner, i) => Vector.CrossProduct(shape[(i + 1) % shape.Length] - corner, place - corner))];
        return sides.All(side => side >= 0) || sides.All(side => side <= 0);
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
            return new(_tool, axis, default, Vector3.Normalize(Bring(_axes[axis])), (float)(mouse * perRadian / Math.Max(perRadian.LengthSquared, Length * Length * 0.1)));
        }
        if (axis == All)
            return _tool == PlaceTool.Move ? new(_tool, axis, Bring((_right * (float)mouse.X - _up * (float)mouse.Y) * _unitsPerPixel), default, 1)
                : new(_tool, axis, default, default, MathF.Pow(2, (float)(mouse.X - mouse.Y) / PixelsPerDouble));
        if (axis >= Plane)
        {
            // Mysz idzie po ekranie, więc jej drogę składa się z dróg wzdłuż obu osi płaszczyzny.
            var (first, second) = FindSides(axis - Plane);
            var (one, other) = (_ends[first]!.Value - _center, _ends[second]!.Value - _center);
            var area = Vector.CrossProduct(one, other);
            return new(_tool, axis, Bring((_axes[first] * (float)(Vector.CrossProduct(mouse, other) / area) + _axes[second] * (float)(Vector.CrossProduct(one, mouse) / area)) * _length), default, 1);
        }
        var line = _ends[axis]!.Value - _center;
        var share = (float)(mouse * line / line.LengthSquared);
        return _tool == PlaceTool.Move ? new(_tool, axis, Bring(_axes[axis] * _length * share), default, 1) : new(_tool, axis, default, default, Math.Max(0.05f, 1 + share));

        Vector3 Bring(Vector3 move) => Vector3.TransformNormal(move, _back);
    }

    /// <param name="active">Uchwyt pod myszą albo ciągnięty.</param>
    public void Draw(DrawingContext context, int? active, Func<string, Brush> findColor)
    {
        for (var axis = 0; axis < 3; axis++)
            if (_planes[axis] is { } plane)
            {
                var color = findColor(active == Plane + axis ? "PrimaryText" : Colors[axis]);
                context.PushOpacity(active == Plane + axis ? 0.8 : 0.45);
                context.DrawGeometry(color, null, CreateShape(plane));
                context.Pop();
                context.DrawGeometry(null, new Pen(color, 1.5), CreateShape(plane));
            }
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
