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

    /// <summary>
    /// Nazwa kości, do której efekt jest przypięty wprost, albo null, gdy leży na części. Z częścią łączy go wtedy tylko to, że znika razem z nią.
    /// </summary>
    public string? Bone { get; init; }

    /// <summary>Numer trójkąta części, przy którym jest efekt, albo null, gdy leży wzdłuż całej części.</summary>
    public int? Triangle { get; init; }

    /// <summary>Efekt leży wzdłuż całej części.</summary>
    [JsonIgnore]
    public bool IsSpread => Triangle is null && Bone is null;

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

    /// <summary>Przypina efekt do kości i ustawia go od nowa przy niej.</summary>
    public KitEffect PinTo(string bone) => this with { Bone = bone, Triangle = null, X = 0, Y = 0, Z = 0 };

    /// <summary>Kładzie efekt na części: przy trójkącie albo, bez niego, wzdłuż całej.</summary>
    public KitEffect PutOn(int? triangle) => Bone is null && triangle is null ? this with { Triangle = null } : this with { Bone = null, Triangle = triangle, X = 0, Y = 0, Z = 0 };

    public KitEffect WithMove(Vector3 move) => this with { X = move.X, Y = move.Y, Z = move.Z };

    /// <summary>Obraca efekt tam, gdzie teraz jest, wokół osi świata.</summary>
    public KitEffect WithTurn(Vector3 axis, float radians)
    {
        var angles = RotationAngles.FromRotation(Quaternion.CreateFromAxisAngle(axis, radians) * Rotation);
        return this with { TurnX = angles.X, TurnY = angles.Y, TurnZ = angles.Z };
    }

    /// <summary>Ten sam efekt na drugiej stronie ciała.</summary>
    /// <param name="bones">Nazwy kości szkieletu.</param>
    public KitEffect Mirror(IReadOnlyCollection<string> bones) => this with { Bone = Bone is null ? null : BoneSides.FindPair(Bone, bones), X = -X, TurnY = -TurnY, TurnZ = -TurnZ };
}

/// <summary>Gdzie leży efekt i jak przenieść go na podgląd w dowolnej chwili animacji.</summary>
/// <param name="Bone">Numer kości, z którą się rusza.</param>
/// <param name="Center">Miejsce w pozie, w której jednostka stoi. W niej liczy się też <see cref="KitEffect.Move"/>.</param>
/// <param name="Frame">Z tej pozy do pozy z siatki. Dalej prowadzi ruch kości z animacji.</param>
public sealed record KitEffectSpot(int Bone, Vector3 Center, Matrix4x4 Frame);

/// <summary>Co jest w efekcie z gry.</summary>
/// <param name="Emitters">Ile ma nagrań cząsteczek i modeli.</param>
/// <param name="Lights">Ile ma świateł. Gra przyczepia je tylko do kości EffectN, więc na części ich nie będzie.</param>
public sealed record KitEffectFacts(int Emitters, int Lights, IReadOnlyList<string> Problems);
