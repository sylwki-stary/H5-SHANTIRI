using System.Numerics;
using System.Windows;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Przelicza miejsca w modelu na punkty ekranu, tak samo jak kamera podglądu. Korzysta z tego to, co podgląd rysuje na gotowym obrazie.</summary>
internal sealed class ScreenView
{
    private readonly Size _area;
    private readonly float _nearest;

    public ScreenView(SceneCamera camera, Size area)
    {
        _area = area;
        var (yawSin, yawCos) = MathF.SinCos(camera.Yaw * MathF.PI / 180);
        var (pitchSin, pitchCos) = MathF.SinCos(camera.Pitch * MathF.PI / 180);
        (Right, Up) = (new(yawCos, yawSin, 0), new(yawSin * pitchSin, -yawCos * pitchSin, pitchCos));
        Forward = new(-yawSin * pitchCos, yawCos * pitchCos, pitchSin);
        Eye = camera.Target - Forward * camera.Distance;
        Pixels = (float)area.Height / 2 / MathF.Tan(camera.FieldOfView * MathF.PI / 360);
        _nearest = camera.Distance * 0.01f;
    }

    public Vector3 Right { get; }
    public Vector3 Up { get; }
    public Vector3 Forward { get; }
    public Vector3 Eye { get; }

    /// <summary>Tyle punktów ekranu ma jednostka długości w odległości jeden od kamery.</summary>
    public float Pixels { get; }

    /// <summary>Odległość od kamery, liczona w kierunku patrzenia.</summary>
    public float GetDepth(Vector3 place) => Vector3.Dot(place - Eye, Forward);

    /// <summary>Czy miejsce jest przed kamerą.</summary>
    public bool CanSee(Vector3 place) => GetDepth(place) > _nearest;

    public Point Project(Vector3 place)
    {
        var scale = Pixels / Math.Max(1e-6f, GetDepth(place));
        return new(_area.Width / 2 + Vector3.Dot(place - Eye, Right) * scale, _area.Height / 2 - Vector3.Dot(place - Eye, Up) * scale);
    }
}
