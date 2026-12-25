using System.Numerics;

namespace Shantiri.Core;

/// <summary>Scena gry, na przykład menu główne, miasto, arena walki albo mapa przygody. Wszystko leży w jednym układzie współrzędnych.</summary>
/// <param name="Actors">Modele sceny, każdy z własnym ruchem.</param>
/// <param name="Lights">Nieruchome światła. Nie padają na części, które mają światło zapisane w obrazie.</param>
/// <param name="Camera">Początkowe miejsce kamery.</param>
/// <param name="Light">Światło, z którym gra pokazuje tę scenę, albo null.</param>
public sealed record SceneContent(IReadOnlyList<SceneActor> Actors, IReadOnlyList<PointLight> Lights, SceneCamera Camera, SceneLight? Light)
{
    /// <summary>Modele, które nigdy się nie ruszają. Jeden model może stać w wielu miejscach.</summary>
    public IReadOnlyList<PlacedModel> Props { get; init; } = [];

    /// <summary>Scena jest mapą przygody: kamera przesuwa się poziomo i może się oddalić tak, żeby było widać całość.</summary>
    public bool IsMap { get; init; }

    /// <summary>Dźwięki tła, muzyka i dźwięki obiektów. Dźwięki animacji są przy modelach.</summary>
    public SceneSoundLinks Sounds { get; init; } = new([], [], []);

    /// <summary>Miejsca obiektów, których nie widać jako osobnych modeli.</summary>
    public IReadOnlyList<SceneMark> Marks { get; init; } = [];

    /// <summary>Mapa ma podziemia i powierzchnię, a tu jest jedno z nich.</summary>
    public bool HasTwoFloors { get; init; }
}

/// <param name="Place">Miejsce modelu na scenie.</param>
public sealed record PlacedModel(ModelContent Model, Matrix4x4 Place)
{
    /// <summary>Kolor obrysu, gdy widok pokazuje obrysy, albo null, gdy obiekt go nie ma.</summary>
    public Vector4? Outline { get; init; }

    /// <summary>Obiekt, do którego należy model, albo null.</summary>
    public SceneObject? Source { get; init; }
}

/// <summary>Kolory, którymi gra obrysowuje obiekty. Każda składowa jest od 0 do 1, a krycie zero oznacza samo rozjaśnienie.</summary>
// H5-Render: docs/pseudocode/adventure-screen-code.md §6, VA 0058F850 (obiekty) i 0058F680 (bohater bez koloru gracza)
public static class OutlineColors
{
    public static Vector4 Object { get; } = new(0.3f, 0.6f, 1, 0);
    public static Vector4 NeutralHero { get; } = new(0.5f, 0.2f, 0.1f, 0.4f);

    /// <summary>Obiekt wskazany w podglądzie. Gra nie ma takiego koloru, więc nie myli się on z jej obrysami.</summary>
    public static Vector4 Chosen { get; } = new(1, 0.8f, 0.1f, 0.3f);
}

/// <param name="Animation">Ruch w pętli albo null, gdy model stoi.</param>
public sealed record SceneActor(ModelContent Model, AnimationContent? Animation)
{
    /// <summary>Miejsce modelu na scenie.</summary>
    public Matrix4x4 Place { get; init; } = Matrix4x4.Identity;

    /// <summary>Po ilu sekundach od początku sceny rusza animacja. Wcześniej jej efektu nie widać.</summary>
    public float Delay { get; init; }

    /// <summary>Droga, po której porusza się całe miejsce, albo null.</summary>
    public SceneRoute? Route { get; init; }

    /// <summary>Kolor obrysu, gdy widok pokazuje obrysy, albo null, gdy obiekt go nie ma.</summary>
    public Vector4? Outline { get; init; }

    /// <summary>Obiekt, do którego należy model, albo null.</summary>
    public SceneObject? Source { get; init; }
}

/// <summary>Ruch po prostej. Co pewien czas zaczyna się od nowa z następnego punktu listy.</summary>
/// <param name="Starts">Początki kolejnych odcinków. Po ostatnim wraca pierwszy.</param>
/// <param name="Velocity">Przesunięcie w ciągu sekundy.</param>
/// <param name="Period">Ile sekund trwa odcinek.</param>
/// <param name="Offset">Ile sekund ruchu minęło przed początkiem sceny.</param>
public sealed record SceneRoute(IReadOnlyList<Vector3> Starts, Vector3 Velocity, float Period, float Offset)
{
    public Vector3 Find(float seconds)
    {
        var time = Math.Max(0, seconds + Offset);
        var number = MathF.Floor(time / Period);
        return Starts[(int)(number % Starts.Count)] + Velocity * (time - number * Period);
    }
}

/// <summary>Nagrany przejazd kamery. Po dojściu do końca wraca do początku ujęcia.</summary>
/// <param name="Clip">Porusza kością "camera".</param>
/// <param name="Speed">Tempo klipu.</param>
/// <param name="Start">Od której sekundy klipu zaczyna się ujęcie.</param>
/// <param name="View">Kąt widzenia i odległość punktu, wokół którego obraca się kamera.</param>
public sealed record CameraFlight(SkeletonContent Skeleton, ClipContent Clip, float Speed, float Start, SceneCamera View)
{
    /// <summary>Długość ujęcia w sekundach.</summary>
    public float Duration => (Clip.Duration - Start) / Speed;
}

/// <summary>Mgła, która gęstnieje z odległością i z wysokością. Decyduje gęstsza z nich.</summary>
/// <param name="Near">Odległość, od której zaczyna się mgła.</param>
/// <param name="Far">Odległość, od której widać tylko mgłę.</param>
/// <param name="ClearHeight">Wysokość, na której mgły nie ma.</param>
/// <param name="FullHeight">Wysokość, na której widać tylko mgłę.</param>
public sealed record SceneFog(Vector3 Color, float Near, float Far, float ClearHeight, float FullHeight)
{
    /// <summary>Panorama, z której mgła bierze kolor według kierunku patrzenia, albo null. Zastępuje <see cref="Color"/>.</summary>
    public TextureImage? Panorama { get; init; }
}
