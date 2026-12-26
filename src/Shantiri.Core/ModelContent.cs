using System.Numerics;

namespace Shantiri.Core;

/// <summary>Model gotowy do narysowania: części siatek razem z materiałami i teksturami, w pozie zapisanej w siatce.</summary>
/// <param name="Name">Nazwa pliku z modelem.</param>
/// <param name="Min">Róg pudełka wokół wszystkich części.</param>
/// <param name="Problems">Czego brakuje i czego podgląd nie pokazuje tak, jak gra.</param>
public sealed record ModelContent(string Name, IReadOnlyList<ModelPart> Parts, Vector3 Min, Vector3 Max, IReadOnlyList<string> Problems)
{
    /// <summary>Szkielet, który porusza częściami, albo null.</summary>
    public SkeletonContent? Skeleton { get; init; }

    /// <summary>Scena, którą pokazuje ta pusta lista części, albo null, gdy to zwykły model.</summary>
    public SceneContent? Scene { get; init; }

    /// <summary>Czy jakiś materiał rusza się także wtedy, gdy model stoi: tekstura się przesuwa, woda faluje albo liście kołyszą się na wietrze.</summary>
    public bool HasMovingMaterials => Parts.Any(part => part.Material is
        { Spin: not 0 } or { Scroll: not 0 } or { WindSpeed: not null } or { Kind: MaterialKind.ReflectingWater });
}

public sealed record ModelPart(MeshPart Mesh, ModelMaterial Material)
{
    /// <summary>Nazwa siatki. Po niej animacja znajduje przezroczystość części.</summary>
    public string MeshName { get; init; } = "";

    /// <summary>Gotowe światło sceny, nałożone na tę część, albo null.</summary>
    public ModelTexture? Lightmap { get; init; }
}

/// <summary>Materiał z odczytanymi teksturami. Wartości początkowe są takie, jakie gra daje polom, których nie ma w pliku.</summary>
public sealed record ModelMaterial
{
    /// <summary>Kolor, przez który mnożone jest światło.</summary>
    public Vector3 Color { get; init; } = Vector3.One;

    /// <summary>Tekstura główna. Bez niej materiał jest biały.</summary>
    public ModelTexture? Texture { get; init; }

    /// <summary>Materiał podaje teksturę, której gra nie ma. W jej miejsce widać wtedy białe kwadraty na czarnym tle.</summary>
    public bool IsTextureMissing { get; init; }

    /// <summary>Druga tekstura koloru, z osobnymi współrzędnymi. Wbrew nazwie nie zmienia oświetlenia.</summary>
    public ModelTexture? Bump { get; init; }

    /// <summary>Kolor połysku, dodawany w świetle słońca.</summary>
    public ModelTexture? Gloss { get; init; }

    /// <summary>Ostrość połysku, od 8 do 32.</summary>
    public float SpecFactor { get; init; }
    public ModelTexture? Detail { get; init; }

    /// <summary>Ile razy szczegóły powtarzają się na teksturze głównej.</summary>
    public float DetailScale { get; init; } = 5;

    /// <summary>Kolor i siła odbicia w każdym miejscu. Bez niej odbicie jest wszędzie takie samo.</summary>
    public ModelTexture? Mirror { get; init; }

    /// <summary>Siła odbicia widoczna z każdej strony, jak na metalu.</summary>
    public float MetalMirror { get; init; }

    /// <summary>Siła odbicia, która rośnie przy patrzeniu pod ostrym kątem, jak na szkle. W wodzie odbijającej to jej krycie.</summary>
    public float DielMirror { get; init; }
    public bool IsMirror => Kind == MaterialKind.Generic && (MetalMirror > 0 || DielMirror > 0);
    public MaterialAlpha Alpha { get; init; }

    /// <summary>Dodaje kolor do tła zamiast je zasłaniać.</summary>
    public bool IsAdditive { get; init; }
    public bool IsTwoSided { get; init; }

    /// <summary>Światło nie zmienia koloru.</summary>
    public bool IsSelfLit { get; init; }

    /// <summary>Znak programu, na przykład pole mapy, a nie część modelu. Kolor ma znaczenie, więc zostaje też w podglądzie bez tekstur.</summary>
    public bool IsMark { get; init; }

    /// <summary>Część znika we mgle sceny.</summary>
    public bool IsInFog { get; init; } = true;

    /// <summary>Ile światła przechodzi na drugą stronę ściany. Zero oznacza zwykły cień.</summary>
    public Vector3 Translucency { get; init; }

    /// <summary>O ile radianów na sekundę obraca się tekstura.</summary>
    public float Spin { get; init; }

    /// <summary>Ile razy na sekundę tekstura przesuwa się w pionie o całą swoją wysokość.</summary>
    public float Scroll { get; init; }

    /// <summary>Tempo kołysania na wietrze. Null, gdy część się nie kołysze.</summary>
    public float? WindSpeed { get; init; }

    public MaterialKind Kind { get; init; }

    /// <summary>Krycie zapisane w wierzchołkach też się liczy, na przykład przy brzegu wody.</summary>
    public bool UsesVertexAlpha { get; init; }

    /// <summary>Niebo, które widać także w odbiciu na mapie przygody.</summary>
    public bool IsVirtualSky { get; init; }

    /// <summary>Powiększenie obrazu nieba.</summary>
    public float Zoom { get; init; } = 1;

    /// <summary>Wysokość tafli, która odbija otoczenie. Zero oznacza średnią wysokość jej wierzchołków.</summary>
    public float WaterLevel { get; init; }

    /// <summary>Woda jest na mapie, więc płynie. Na pojedynczym modelu stoi.</summary>
    public bool IsFlowing { get; init; }

    /// <summary>Na mapie część układa się na powierzchni gruntu, wierzchołek po wierzchołku.</summary>
    public bool LiesOnGround { get; init; }

    /// <summary>Na mapie część jest kawałkiem gruntu i dostaje jego tekstury zamiast własnej.</summary>
    public bool IsGround { get; init; }

    public bool CastsShadow { get; init; } = true;

    /// <summary>Część rzuca cień jak ruchoma, choć stoi.</summary>
    public bool IsDynamic { get; init; }

    /// <summary>Kolejność wśród materiałów nakładanych na nieprzezroczyste.</summary>
    public int Priority { get; init; }
}

/// <summary>Rodzaj materiału, czyli pole Effect. Każdy ma w grze własny wzór koloru.</summary>
public enum MaterialKind
{
    Generic,

    /// <summary>M_CLOUDS_H5: sama tekstura, bez światła i koloru wierzchołków.</summary>
    Clouds,

    /// <summary>M_SIMPLE_SKY i M_VIRTUAL_SKY: tło, które wszystko zakrywa.</summary>
    Sky,

    /// <summary>M_WATER: nieruchoma woda, z Bump jako drugą warstwą koloru.</summary>
    Water,

    /// <summary>M_ANIM_WATER: arkusz 4 na 4 klatki. Na modelu stoi na pierwszej z nich.</summary>
    AnimatedWater,

    /// <summary>M_REFLECT_WATER: ten sam arkusz w ruchu i odbicie sceny.</summary>
    ReflectingWater,

    /// <summary>M_SURF: fala przyboju.</summary>
    Surf,

    /// <summary>M_TERRAIN: przejście między warstwami gruntu.</summary>
    Terrain,

    /// <summary>M_TRACKS: ślady, które przyciemniają to, na czym leżą.</summary>
    Tracks,
}

/// <summary>AlphaMode z pliku materiału, w tej samej kolejności.</summary>
public enum MaterialAlpha
{
    Opaque,
    Overlay,
    OverlayWithDepth,
    Transparent,
    Test,
    Decal,
}

/// <param name="Levels">Poziomy od największego.</param>
/// <param name="WrapX">Tekstura powtarza się w poziomie. Bez tego jej brzeg jest rozciągany.</param>
public sealed record ModelTexture(IReadOnlyList<TextureImage> Levels, bool WrapX, bool WrapY);

/// <summary>Światło sceny z pliku AmbientLight.</summary>
/// <param name="Light">Kolor ściany zwróconej do słońca. 0,25 oznacza teksturę bez zmian.</param>
/// <param name="Ambient">Kolor ściany ustawionej bokiem.</param>
/// <param name="Shade">Kolor ściany odwróconej od słońca.</param>
/// <param name="IncidentShadow">Kolor ściany zwróconej do słońca, ale w cieniu.</param>
/// <param name="Pitch">Odchylenie promieni od pionu, w stopniach.</param>
/// <param name="Yaw">Kierunek promieni wokół osi pionowej, w stopniach.</param>
public sealed record SceneLight(string Name, Vector3 Light, Vector3 Ambient, Vector3 Shade, Vector3 IncidentShadow, Vector3 Gloss, float Pitch, float Yaw)
{
    /// <summary>Kolor dymu i chmur. 0,25 oznacza obrazek bez zmian.</summary>
    public Vector3 Particles { get; init; } = new(0.25f);

    /// <summary>Mnoży kolor świateł z efektów.</summary>
    public Vector3 PointLights { get; init; } = Vector3.One;

    /// <summary>Kierunek rzucanych cieni, gdy jest inny niż kierunek światła.</summary>
    public (float Pitch, float Yaw)? ShadowDirection { get; init; }

    /// <summary>Do tej wysokości gra rozróżnia, co rzuca cień, a co jest nad nim.</summary>
    public float MaxShadowHeight { get; init; } = 20;

    /// <summary>
    /// Obraz otoczenia, który widać w lustrach: sześć ścian kostki w kolejności +X, +Y, +Z, -X, -Y, -Z, wszystkie tej samej wielkości.
    /// Puste, gdy światło go nie ma.
    /// </summary>
    public IReadOnlyList<ModelTexture> Environment { get; init; } = [];

    /// <summary>Mgła sceny. Pojedynczy model pokazuje się bez niej.</summary>
    public SceneFog? Fog { get; init; }

    /// <summary>Kopuła nieba, która jedzie za kamerą. Widać ją tylko w scenie.</summary>
    public ModelContent? SkyDome { get; init; }

    /// <summary>Odblaski słońca na ekranie albo null. Widać je tylko w scenie.</summary>
    public SunFlares? SunFlares { get; init; }

    /// <summary>Obraz cieni, które rzucają chmury, albo null. Widać je tylko w scenie.</summary>
    public ModelTexture? Clouds { get; init; }

    /// <summary>Cztery obrazki kropel deszczu, który pada wokół kamery. Puste, gdy nie pada. Widać go tylko w scenie.</summary>
    public IReadOnlyList<EffectPicture?> Rain { get; init; } = [];

    /// <summary>Czego nie udało się odczytać. Puste, gdy wszystko jest.</summary>
    public string Problem { get; init; } = "";

    /// <summary>Światło, które działa bez plików gry. Wartości są takie, jak w 0_Default_AmbientLight.xdb z gry.</summary>
    public static SceneLight Default { get; } = new("Domyślne", new(0.372549f, 0.333333f, 0.313726f), new(0.109804f, 0.117647f, 0.14902f),
        new(0.156863f, 0.156863f, 0.207843f), new(0.145098f, 0.180392f, 0.270588f), Vector3.One, 35, 40);

    /// <summary>Światło, które pokazuje kolory takie jak w pliku. Nie ma go w grze.</summary>
    public static SceneLight Plain { get; } = Default with { Name = "Bez koloru", Light = new(0.33f), Ambient = new(0.26f), Shade = new(0.17f), IncidentShadow = new(0.26f) };
}

/// <summary>Odblaski na linii od słońca przez środek ekranu. Gasną, gdy coś zasłoni słońce.</summary>
/// <param name="Pitch">Odchylenie promieni od pionu, w stopniach. Może być inne niż w świetle sceny.</param>
/// <param name="OverBright">Rozbłysk całego ekranu, najsilniejszy ze słońcem na środku, albo null.</param>
public sealed record SunFlares(float Pitch, float Yaw, IReadOnlyList<SunFlare> Flares, ModelTexture? OverBright);

/// <param name="Distance">Miejsce na linii: 1 na słońcu, 0 na środku ekranu, a -1 po drugiej stronie.</param>
/// <param name="Scale">O ile rośnie na środku ekranu. Zero oznacza stałą wielkość.</param>
/// <param name="Fades">Blednie w stronę brzegu ekranu.</param>
public sealed record SunFlare(ModelTexture Texture, float Distance, float Scale, bool Fades);

/// <summary>Kamera, która krąży wokół punktu. Oś Z świata jest pionowa.</summary>
/// <param name="Yaw">Obrót wokół osi pionowej, w stopniach. Przy zerze kamera patrzy wzdłuż osi Y.</param>
/// <param name="Pitch">Pochylenie w stopniach, ujemne w dół.</param>
/// <param name="FieldOfView">Kąt widzenia w pionie, w stopniach.</param>
public sealed record SceneCamera(Vector3 Target, float Distance, float Yaw, float Pitch, float FieldOfView)
{
    /// <summary>Przechył na bok w stopniach, dodatni opuszcza prawą stronę. Ma go tylko kamera z nagranego przejazdu.</summary>
    public float Roll { get; init; }

    /// <param name="point">Miejsce na obrazie: od -1 do 1, w prawo i w górę.</param>
    /// <param name="aspect">Szerokość obrazu podzielona przez wysokość.</param>
    // H5-Render: docs/engine/16-camera.md, VA 007CD4F0 (Forward), 007CD600 (Right), 007CD120 (Up) i 007CD770 (oko)
    public SceneRay GetRay(Vector2 point, float aspect)
    {
        var (yawSin, yawCos) = MathF.SinCos(Yaw * MathF.PI / 180);
        var (pitchSin, pitchCos) = MathF.SinCos(Pitch * MathF.PI / 180);
        var (rollSin, rollCos) = MathF.SinCos(Roll * MathF.PI / 180);
        var forward = new Vector3(-yawSin * pitchCos, yawCos * pitchCos, pitchSin);
        var level = new Vector3(yawCos, yawSin, 0);
        var right = level * rollCos - Vector3.Cross(level, forward) * rollSin;
        var half = MathF.Tan(FieldOfView * MathF.PI / 360);
        return new(Target - forward * Distance, forward + right * (point.X * aspect * half) + Vector3.Cross(right, forward) * (point.Y * half));
    }
}

/// <param name="Background">Kolor tła, każda składowa od 0 do 1.</param>
/// <param name="Pose">Poza modelu albo null, gdy ma stać tak, jak zapisano go w siatce.</param>
/// <param name="Seconds">Zegar ruchu tekstur, wody i wiatru.</param>
public sealed record ModelView(SceneLight Light, SceneCamera Camera, int Width, int Height, Vector3 Background, ModelPose? Pose = null, float Seconds = 0)
{
    /// <summary>Tekstury widziane pod kątem, na przykład grunt w oddali, zostają ostre.</summary>
    public bool SharpTextures { get; init; }

    public SurfaceView Surface { get; init; }

    /// <summary>Na powierzchni widać krawędzie trójkątów.</summary>
    public bool ShowsEdges { get; init; }

    /// <summary>Kolor krawędzi, każda składowa od 0 do 1.</summary>
    public Vector3 EdgeColor { get; init; } = Vector3.One;

    /// <summary>Obiekty, z którymi w grze da się coś zrobić, i bohaterowie mają obrys. Pojedynczy model ma go zawsze.</summary>
    public bool ShowsOutlines { get; init; }

    /// <summary>Obiekt sceny, który ma obrys bez względu na to ustawienie, albo null.</summary>
    public SceneObject? Chosen { get; init; }

    /// <summary>Nazwa siatki pojedynczego modelu, której części mają obrys, albo null.</summary>
    public string? ChosenMesh { get; init; }

    /// <summary>Obraz ma barwy z tury ducha.</summary>
    public bool IsGhostTurn { get; init; }
}

/// <summary>Rysuje modele. Implementuje go moduł Render. Można go wołać z dowolnego wątku.</summary>
public interface IModelRenderer : IDisposable
{
    /// <exception cref="RenderException">Karta graficzna nie mogła narysować modelu.</exception>
    TextureImage Draw(ModelContent model, ModelView view);

    /// <summary>Obiekt sceny, który widać w danym miejscu obrazu, albo null. Nie używa karty graficznej.</summary>
    /// <param name="pose">Poza, w której jest teraz scena, albo null.</param>
    /// <param name="point">Od -1 do 1, w prawo i w górę.</param>
    /// <param name="aspect">Szerokość obrazu podzielona przez wysokość.</param>
    SceneObject? Find(SceneContent scene, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect);

    /// <summary>Numer części pojedynczego modelu i jej trójkąta, które widać w danym miejscu obrazu, albo null. Nie używa karty graficznej.</summary>
    ModelHit? Find(ModelContent model, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect);
}

public sealed class RenderException(string message) : Exception(message);
