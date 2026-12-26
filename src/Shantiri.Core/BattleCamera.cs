namespace Shantiri.Core;

/// <summary>
/// Kamera bitwy na zwykłym polu, czyli wszędzie poza małym polem i oblężeniem. Gra stawia ją nad środkiem pola, a gracz może ją potem zbliżyć,
/// obrócić i pochylić, ale tylko w tych granicach. Odległości są w jednostkach świata, a kratka pola ma bok 2.
/// </summary>
// H5-Render: docs/engine/16-camera.md §5, VA 007D3990 (początek walki), 007D34C0, 007D35A0 i 007D3650 (odległości), 007D3730 (granice);
// docs/pseudocode/combat.md §3, VA 00AF1450 (zwykłe pole ma szerokość 16)
public static class BattleCamera
{
    public const float StartPitch = -45, SteepestPitch = -60, FlattestPitch = -35;
    public const float Nearest = 2 * 5, Farthest = 2 * 21;

    /// <summary>Obrót, przy którym model stoi tak jak jednostka atakującego na początku walki: patrzy w prawo.</summary>
    // Kamera zaczyna z obrotem 0 i patrzy wzdłuż Y, a atakujący stoi po lewej i patrzy wzdłuż X (docs/pseudocode/combat-placement.md §2).
    // Model bez obrotu patrzy w stronę ujemnych Y, więc zamiast niego obraca się kamera.
    public const float StartYaw = -90;

    private const float FieldOfView = 54; // W poziomie, na ekranie 4:3 i szerszym.
    private const float TargetDepth = 2; // Kamera celuje tyle pod grunt.

    /// <summary>Odległość na początku walki. Na zwykłym polu to zarazem największa.</summary>
    public static float FindStart(double screenWidth, double screenHeight) => Farthest * MathF.Sqrt(Math.Max(1, FindShape(screenWidth, screenHeight)));

    /// <summary>Kamera z początku walki na ekranie 4:3, dla sceny z polem bitwy, którego środek leży w punkcie 0, 0.</summary>
    public static SceneCamera CreateScene()
    {
        // Gra celuje pod grunt. Na tej samej prostej leży punkt na gruncie i wokół niego wygodniej obracać widok.
        var (sin, cos) = MathF.SinCos(-StartPitch * MathF.PI / 180);
        var shift = TargetDepth / sin;
        return new(new(0, -shift * cos, 0), Farthest - shift, 0, StartPitch, FindFieldOfView(3, 4, 3));
    }

    /// <summary>
    /// Pionowy kąt widzenia dla podglądu o tej wysokości. Podgląd jest wtedy jak wycinek ze środka gry na pełnym ekranie, więc model ma tyle samo
    /// pikseli co w grze.
    /// </summary>
    // H5-Render: docs/pseudocode/camera.md §4, VA 00CF7C30
    public static float FindFieldOfView(double height, double screenWidth, double screenHeight)
    {
        // Szeroki ekran traci górę i dół, a węższy niż 4:3 trzyma stały kąt w pionie.
        var half = MathF.Tan(FieldOfView * MathF.PI / 360) * 0.75f * Math.Min(1, FindShape(screenWidth, screenHeight));
        return MathF.Atan(half * (float)(height / Math.Max(1, screenHeight))) * 360 / MathF.PI;
    }

    /// <summary>Jak daleko od kamery jest środek jednostki, która stoi na środku pola.</summary>
    /// <param name="distance">Odległość kamery od punktu, w który celuje.</param>
    /// <param name="height">Wysokość środka jednostki nad gruntem.</param>
    public static float FindDepth(float distance, float height, float pitch) => distance + (height + TargetDepth) * MathF.Sin(pitch * MathF.PI / 180);

    /// <summary>Wysokość ekranu do szerokości, liczona względem 4:3. Powyżej 1 ekran jest węższy.</summary>
    private static float FindShape(double width, double height) => (float)(height / Math.Max(1, width) * 4 / 3);
}
