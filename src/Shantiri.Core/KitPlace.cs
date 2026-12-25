using System.Numerics;
using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>
/// Poprawka położenia własnej części. Plik części się nie zmienia, więc zawsze można wrócić do tego, co zrobiono w Blenderze.
/// Osie są osiami modelu w grze: X to bok, Y idzie od przodu do tyłu, a Z w górę. Wielkość i obrót liczą się wokół środka części.
/// </summary>
/// <param name="X">Przesunięcie w jednostkach gry.</param>
/// <param name="TurnX">Obrót w stopniach. Najpierw wokół X, potem Y, na końcu Z.</param>
/// <param name="Size">Wielkość całej części. Mnoży ją wielkość w każdej osi.</param>
/// <param name="Pull">Jak mocno część przylega do ciała: 0 zostawia jej kształt, a 1 zostawia tylko cienki odstęp.</param>
public sealed record KitPlace(float X = 0, float Y = 0, float Z = 0, float TurnX = 0, float TurnY = 0, float TurnZ = 0,
    float Size = 1, float SizeX = 1, float SizeY = 1, float SizeZ = 1, float Pull = 0)
{
    public static KitPlace Original { get; } = new();

    [JsonIgnore]
    public bool IsOriginal => this == Original;

    [JsonIgnore]
    public Vector3 Move => new(X, Y, Z);

    [JsonIgnore]
    public Vector3 Scale => Size * new Vector3(SizeX, SizeY, SizeZ);

    [JsonIgnore]
    public Matrix4x4 Rotation => Matrix4x4.CreateRotationX(ToRadians(TurnX)) * Matrix4x4.CreateRotationY(ToRadians(TurnY)) * Matrix4x4.CreateRotationZ(ToRadians(TurnZ));

    public KitPlace WithMove(Vector3 move) => this with { X = move.X, Y = move.Y, Z = move.Z };

    /// <summary>Rozkłada obrót na trzy kąty.</summary>
    public KitPlace WithRotation(Matrix4x4 rotation)
    {
        var y = MathF.Asin(Math.Clamp(-rotation.M13, -1, 1));
        // Przy 90 stopniach wokół Y obroty X i Z robią to samo, więc całość przejmuje Z.
        var isLocked = MathF.Abs(rotation.M13) > 0.99999f;
        var x = isLocked ? 0 : MathF.Atan2(rotation.M23, rotation.M33);
        var z = isLocked ? MathF.Atan2(-rotation.M21, rotation.M22) : MathF.Atan2(rotation.M12, rotation.M11);
        return this with { TurnX = ToDegrees(x), TurnY = ToDegrees(y), TurnZ = ToDegrees(z) };
    }

    /// <summary>To samo położenie po drugiej stronie ciała.</summary>
    public KitPlace Mirror() => this with { X = -X, TurnY = -TurnY, TurnZ = -TurnZ };

    /// <summary>Przekształcenie bez dociskania, które jest osobno dla każdego wierzchołka.</summary>
    public Matrix4x4 CreateMatrix(Vector3 center) => Matrix4x4.CreateTranslation(-center) * Matrix4x4.CreateScale(Scale) * Rotation * Matrix4x4.CreateTranslation(center + Move);

    private static float ToRadians(float degrees) => degrees * MathF.PI / 180;

    private static float ToDegrees(float radians) => radians * 180 / MathF.PI;
}
