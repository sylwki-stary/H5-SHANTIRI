using System.Numerics;
using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Wzdłuż czego zmienia się kształt części.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<KitAxis>))]
public enum KitAxis
{
    /// <summary>Najdłuższy kierunek części, od końca przy dłoni do drugiego, na przykład od rękojeści do czubka miecza.</summary>
    Part,

    /// <summary>Od dołu do góry.</summary>
    Height,

    /// <summary>Od prawej do lewej strony ciała.</summary>
    Side,

    /// <summary>Od przodu do tyłu.</summary>
    Depth,
}

/// <summary>
/// Zmieniony kształt części. Plik części zostaje bez zmian, więc zawsze można wrócić. Oś jest zapisana razem z ustawieniami, więc kształt nie
/// skacze, gdy z części zniknie kawałek.
/// </summary>
/// <param name="Length">Ile razy dłuższa jest część wzdłuż osi.</param>
/// <param name="Width">Ile razy szersza jest w poprzek osi.</param>
/// <param name="Taper">O ile zmienia się szerokość na końcu osi: -1 to szpic, 0 bez zmian, a 1 to koniec dwa razy szerszy.</param>
/// <param name="Bend">O tyle stopni wygina się koniec.</param>
/// <param name="Turn">W którą stronę się wygina, w stopniach wokół osi.</param>
/// <param name="From">Od którego miejsca osi działa zmiana, od 0 do 1. Reszta, na przykład rękojeść, zostaje taka sama.</param>
public sealed record KitShape(float Length = 1, float Width = 1, float Taper = 0, float Bend = 0, float Turn = 0, float From = 0)
{
    public const float LeastLength = 0.3f, MostLength = 3, LeastWidth = 0.3f, MostWidth = 3, MostBend = 180, MostFrom = 0.9f;

    public static KitShape Original { get; } = new();

    public KitAxis Axis { get; init; }

    /// <summary>Początek osi w położeniu z pliku części.</summary>
    public float X { get; init; }
    public float Y { get; init; }
    public float Z { get; init; }

    /// <summary>Kierunek osi razem z długością części. Zero, gdy kształt się jeszcze nie zmieniał.</summary>
    public float AlongX { get; init; }
    public float AlongY { get; init; }
    public float AlongZ { get; init; }

    [JsonIgnore]
    public Vector3 Start => new(X, Y, Z);

    [JsonIgnore]
    public Vector3 Along => new(AlongX, AlongY, AlongZ);

    [JsonIgnore]
    public bool IsOriginal => Length == 1 && Width == 1 && Taper == 0 && Bend == 0 || Along == Vector3.Zero;

    public KitShape WithAxis(KitAxis axis, Vector3 start, Vector3 along) =>
        this with { Axis = axis, X = start.X, Y = start.Y, Z = start.Z, AlongX = along.X, AlongY = along.Y, AlongZ = along.Z };
}
