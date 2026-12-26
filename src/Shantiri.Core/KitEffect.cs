using System.Numerics;
using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>
/// Efekt z gry przypięty do części, na przykład ogień na ostrzu. Zestaw pamięta tylko, skąd go wziąć i gdzie ma być. Miejsce liczy się od nowa z
/// gotowej siatki, więc efekt idzie za częścią, gdy zmieni się jej położenie albo wielkość.
/// </summary>
/// <param name="File">Plik z obiektem Effect w grze.</param>
/// <param name="Fit">Wielkość, przy której efekt pasuje do części. Mnoży ją <see cref="Size"/>.</param>
public sealed record KitEffect(string Id, string Name, string File, float Fit)
{
    public const int MostSpots = 8;
    public const float LeastSize = 0.1f, MostSize = 5, LeastSpeed = 0.1f, MostSpeed = 4;

    /// <summary>Numer trójkąta części, przy którym jest efekt, albo null, gdy leży wzdłuż całej części.</summary>
    public int? Triangle { get; init; }

    /// <summary>W ilu miejscach części powtarza się efekt.</summary>
    public int Spots { get; init; } = 1;

    /// <summary>Od jakiego miejsca części leży efekt. Zero to koniec przy kości, na przykład rękojeść, a jeden to drugi koniec.</summary>
    public float From { get; init; }
    public float To { get; init; } = 1;
    public float Size { get; init; } = 1;

    /// <summary>Tempo nagrania.</summary>
    public float Speed { get; init; } = 1;

    /// <summary>Przesunięcie w jednostkach gry, w pozie, w której jednostka stoi. Osie jak w <see cref="KitPlace"/>.</summary>
    public float X { get; init; }
    public float Y { get; init; }
    public float Z { get; init; }

    /// <summary>Obrót w stopniach. Bez niego efekt stoi pionowo, gdy jednostka stoi.</summary>
    public float TurnX { get; init; }
    public float TurnY { get; init; }
    public float TurnZ { get; init; }

    [JsonIgnore]
    public Vector3 Move => new(X, Y, Z);

    [JsonIgnore]
    public Quaternion Rotation => RotationAngles.ToRotation(new(TurnX, TurnY, TurnZ));

    /// <summary>Ten sam efekt na drugiej stronie ciała.</summary>
    public KitEffect Mirror() => this with { X = -X, TurnY = -TurnY, TurnZ = -TurnZ };
}

/// <summary>Co jest w efekcie z gry.</summary>
/// <param name="Emitters">Ile ma nagrań cząsteczek i modeli.</param>
/// <param name="Lights">Ile ma świateł. Gra przyczepia je tylko do kości EffectN, więc na części ich nie będzie.</param>
public sealed record KitEffectFacts(int Emitters, int Lights, IReadOnlyList<string> Problems);
