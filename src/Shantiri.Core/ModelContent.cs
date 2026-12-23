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

    /// <summary>Czy jakaś tekstura przesuwa się albo obraca także wtedy, gdy model stoi.</summary>
    public bool HasMovingTextures => Parts.Any(part => part.Material is { Spin: not 0 } or { Scroll: not 0 });
}

public sealed record ModelPart(MeshPart Mesh, ModelMaterial Material)
{
    /// <summary>Nazwa siatki. Po niej animacja znajduje przezroczystość części.</summary>
    public string MeshName { get; init; } = "";
}

/// <summary>Materiał z odczytanymi teksturami. Wartości początkowe są takie, jakie gra daje polom, których nie ma w pliku.</summary>
public sealed record ModelMaterial
{
    /// <summary>Kolor, przez który mnożone jest światło.</summary>
    public Vector3 Color { get; init; } = Vector3.One;

    /// <summary>Tekstura główna. Bez niej materiał jest biały.</summary>
    public ModelTexture? Texture { get; init; }

    /// <summary>Druga tekstura koloru, z osobnymi współrzędnymi. Wbrew nazwie nie zmienia oświetlenia.</summary>
    public ModelTexture? Bump { get; init; }

    /// <summary>Kolor połysku.</summary>
    public ModelTexture? Gloss { get; init; }

    /// <summary>Ostrość połysku, od 8 do 32.</summary>
    public float SpecFactor { get; init; }
    public ModelTexture? Detail { get; init; }

    /// <summary>Ile razy szczegóły powtarzają się na teksturze głównej.</summary>
    public float DetailScale { get; init; } = 5;
    public MaterialAlpha Alpha { get; init; }

    /// <summary>Dodaje kolor do tła zamiast je zasłaniać.</summary>
    public bool IsAdditive { get; init; }
    public bool IsTwoSided { get; init; }

    /// <summary>Światło nie zmienia koloru.</summary>
    public bool IsSelfLit { get; init; }

    /// <summary>Ile światła przechodzi na drugą stronę ściany. Zero oznacza zwykły cień.</summary>
    public Vector3 Translucency { get; init; }

    /// <summary>O ile radianów na sekundę obraca się tekstura.</summary>
    public float Spin { get; init; }

    /// <summary>Ile razy na sekundę tekstura przesuwa się w pionie o całą swoją wysokość.</summary>
    public float Scroll { get; init; }

    /// <summary>Materiał M_CLOUDS_H5: sama tekstura, bez światła i koloru wierzchołków.</summary>
    public bool IsClouds { get; init; }

    /// <summary>Kolejność wśród materiałów nakładanych na nieprzezroczyste.</summary>
    public int Priority { get; init; }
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

    /// <summary>Światło, które działa bez plików gry. Wartości są takie, jak w 0_Default_AmbientLight.xdb z gry.</summary>
    public static SceneLight Default { get; } = new("Domyślne", new(0.372549f, 0.333333f, 0.313726f), new(0.109804f, 0.117647f, 0.14902f),
        new(0.156863f, 0.156863f, 0.207843f), new(0.145098f, 0.180392f, 0.270588f), Vector3.One, 35, 40);
}

/// <summary>Kamera, która krąży wokół punktu. Oś Z świata jest pionowa.</summary>
/// <param name="Yaw">Obrót wokół osi pionowej, w stopniach. Przy zerze kamera patrzy wzdłuż osi Y.</param>
/// <param name="Pitch">Pochylenie w stopniach, ujemne w dół.</param>
/// <param name="FieldOfView">Kąt widzenia w pionie, w stopniach.</param>
public sealed record SceneCamera(Vector3 Target, float Distance, float Yaw, float Pitch, float FieldOfView);

/// <param name="Background">Kolor tła, każda składowa od 0 do 1.</param>
/// <param name="Pose">Poza modelu albo null, gdy ma stać tak, jak zapisano go w siatce.</param>
/// <param name="Seconds">Zegar ruchu tekstur.</param>
public sealed record ModelView(SceneLight Light, SceneCamera Camera, int Width, int Height, Vector3 Background, ModelPose? Pose = null, float Seconds = 0);

/// <summary>Rysuje modele. Implementuje go moduł Render. Można go wołać z dowolnego wątku.</summary>
public interface IModelRenderer : IDisposable
{
    /// <exception cref="RenderException">Karta graficzna nie mogła narysować modelu.</exception>
    TextureImage Draw(ModelContent model, ModelView view);
}

public sealed class RenderException(string message) : Exception(message);
