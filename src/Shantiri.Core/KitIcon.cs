using System.Numerics;
using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>
/// Ujęcie, z którego powstaje ikona jednostki. Zestaw pamięta samo ujęcie, a obrazek rysuje się od nowa, więc ikona zawsze pokazuje obecny wygląd.
/// </summary>
/// <param name="X">Punkt, na który patrzy kamera.</param>
/// <param name="Yaw">Tak jak w <see cref="SceneCamera"/>.</param>
public sealed record KitIcon(float X, float Y, float Z, float Distance, float Yaw, float Pitch)
{
    /// <summary>Kąt widzenia ikony. Mniejszy niż w podglądzie, bo ikona to wycinek jego środka.</summary>
    public const float FieldOfView = 28;

    /// <summary>Klucz animacji z <see cref="ModelAnimation.Key"/> albo null, gdy model stoi tak, jak zapisano go w siatce.</summary>
    public string? Clip { get; init; }

    /// <summary>Chwila animacji, w sekundach.</summary>
    public float Time { get; init; }

    /// <summary>Ruch innej jednostki, który grał w tej chwili. Ikona nie zmienia pozy, gdy ruch zmieni się później.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KitLoan? Loan { get; init; }

    [JsonIgnore]
    public SceneCamera Camera => new(new(X, Y, Z), Distance, Yaw, Pitch, FieldOfView);

    /// <summary>To samo ujęcie z innego miejsca.</summary>
    public KitIcon With(SceneCamera camera) => this with
    {
        X = camera.Target.X, Y = camera.Target.Y, Z = camera.Target.Z, Distance = camera.Distance, Yaw = camera.Yaw, Pitch = camera.Pitch,
    };

    public static KitIcon Create(SceneCamera camera) => new KitIcon(0, 0, 0, 0, 0, 0).With(camera);
}

/// <summary>Głowa modelu z ramionami, czyli to, co pokazuje większość ikon w grze.</summary>
/// <param name="Size">Bok kwadratu, w którym się mieści.</param>
public sealed record KitPortrait(Vector3 Center, float Size)
{
    // Twarz jest w trzech czwartych, zwrócona w lewą stronę obrazka, tak jak na ikonach z gry. Model patrzy w stronę -Y.
    private const float Yaw = 28, Pitch = -4;

    public SceneCamera Camera => new(Center, Size / 2 / MathF.Tan(KitIcon.FieldOfView * MathF.PI / 360), Yaw, Pitch, KitIcon.FieldOfView);
}

/// <summary>Co poza modelem z bitwy pokazuje w grze jednostkę, która go używa.</summary>
/// <param name="Maps">Opisy jednostek na mapie przygody.</param>
/// <param name="Icons">Obrazki jednostek z gry, bez zmian z moda.</param>
public sealed record KitUnits(IReadOnlyList<KitMapUnit> Maps, IReadOnlyList<KitGameIcon> Icons)
{
    public static KitUnits None { get; } = new([], []);
}

/// <param name="File">Plik AdvMapMonsterShared.</param>
/// <param name="Scale">Ile razy jednostka będzie na mapie większa, gdy dostanie model z bitwy.</param>
public sealed record KitMapUnit(ResourceFile File, KitMapFit Fit, float Scale = 1)
{
    /// <summary>Mapa może dostać uproszczoną kopię modelu z bitwy.</summary>
    public bool CanSimplify { get; init; } = Fit == KitMapFit.Fits;
}

public enum KitMapFit
{
    /// <summary>Mapa ma własny model, a jego ruchy pasują też do modelu z bitwy.</summary>
    Fits,

    /// <summary>Mapa i bitwa mają ten sam model.</summary>
    Same,

    /// <summary>Model z mapy ma inne kości, więc jego ruchy zniekształciłyby model z bitwy.</summary>
    OtherBones,
}

/// <param name="File">Plik DDS.</param>
/// <param name="Users">Inne obiekty, które pokazują ten sam obrazek.</param>
public sealed record KitGameIcon(ResourceFile File, TextureImage Image, IReadOnlyList<string> Users);
