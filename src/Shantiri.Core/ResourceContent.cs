using System.Numerics;
using System.Runtime.InteropServices;

namespace Shantiri.Core;

/// <summary>Odczytana zawartość pliku: tekstury, siatki, szkieletu, klipu animacji albo tekst.</summary>
public abstract record ResourceContent;

/// <param name="Encoding">Nazwa kodowania dla użytkownika.</param>
public sealed record TextContent(string Text, string Encoding) : ResourceContent
{
    /// <summary>Dlaczego gra nie pokaże tego tekstu, albo null.</summary>
    public string? Problem { get; init; }
}

/// <param name="Width">Wymiary największego poziomu.</param>
/// <param name="Levels">Liczba poziomów (mipmap) w pliku, razem z największym.</param>
/// <param name="Image">Odczytany poziom, być może mniejszy od największego.</param>
public sealed record TextureContent(int Width, int Height, string Format, int Levels, TextureImage Image) : ResourceContent;

/// <param name="Pixels">Od lewego górnego rogu, po cztery bajty: niebieski, zielony, czerwony, przezroczystość.</param>
public sealed record TextureImage(int Width, int Height, byte[] Pixels);

/// <param name="Min">Róg pudełka wokół wszystkich siatek.</param>
public sealed record GeometryContent(IReadOnlyList<MeshInfo> Meshes, Vector3 Min, Vector3 Max) : ResourceContent;

/// <param name="Parts">Po jednej części na materiał.</param>
public sealed record MeshInfo(IReadOnlyList<MeshPart> Parts);

/// <param name="Indices">Numery wierzchołków, po trzy na trójkąt.</param>
/// <param name="Skin">Dla każdego wierzchołka kości, z którymi się porusza. Puste, gdy siatka jest sztywna.</param>
public sealed record MeshPart(MeshVertex[] Vertices, ushort[] Indices, SkinWeights[] Skin)
{
    /// <summary>Numer obrazu z gotowym światłem w scenie, do której należy siatka. Ujemny, gdy siatka go nie ma.</summary>
    public int Lightmap { get; init; } = -1;
}

/// <summary>Wierzchołek w pozie zapisanej w pliku.</summary>
/// <param name="Texture">Współrzędne tekstury głównej.</param>
/// <param name="Texture2">Współrzędne drugiej tekstury.</param>
/// <param name="Color">Mnoży światło. Bajty od najmłodszego: niebieski, zielony, czerwony, krycie.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshVertex(Vector3 Position, Vector3 Normal, Vector2 Texture, Vector2 Texture2, uint Color);

/// <summary>Do czterech kości, z którymi porusza się wierzchołek.</summary>
/// <param name="Position">Wagi położenia.</param>
/// <param name="Normal">Wagi normalnej, po bajcie na kość. Zero u drugiej, trzeciej albo czwartej kości kończy listę.</param>
/// <param name="Bones">Numery kości, po bajcie.</param>
public readonly record struct SkinWeights(Vector4 Position, uint Normal, uint Bones);

/// <param name="Bones">Kość nadrzędna jest zawsze wcześniej niż jej kości podrzędne.</param>
public sealed record SkeletonContent(string Name, IReadOnlyList<Bone> Bones) : ResourceContent;

/// <param name="Parent">Numer kości nadrzędnej albo -1.</param>
/// <param name="Rest">Położenie spoczynkowe względem kości nadrzędnej.</param>
/// <param name="InverseBind">Zamienia punkt siatki na punkt względem kości.</param>
public sealed record Bone(string Name, int Parent, BoneTransform Rest, Matrix4x4 InverseBind);

/// <param name="Scale">Skala i pochylenie.</param>
public readonly record struct BoneTransform(Vector3 Position, Quaternion Rotation, Matrix4x4 Scale)
{
    /// <summary>Składa skalę z dziewięciu liczb zapisanych w pliku.</summary>
    public static Matrix4x4 CreateScale(ReadOnlySpan<float> values) => new(
        values[0], values[3], values[6], 0,
        values[1], values[4], values[7], 0,
        values[2], values[5], values[8], 0,
        0, 0, 0, 1);
}

/// <param name="Duration">Czas trwania w sekundach.</param>
/// <param name="TimeStep">Odstęp klatek w sekundach.</param>
/// <param name="Tracks">Ruch kości. Do szkieletu modelu pasują po nazwie.</param>
/// <param name="Numbers">Liczby zmienne w czasie, na przykład przezroczystość części.</param>
public sealed record ClipContent(string Name, float Duration, float TimeStep, IReadOnlyList<BoneTrack> Tracks, IReadOnlyList<NumberTrack> Numbers,
    IReadOnlyList<ClipMarker> Markers) : ResourceContent;

/// <param name="Position">Po 3 liczby na punkt.</param>
/// <param name="Rotation">Po 4 liczby na punkt, kwaternion x, y, z, w.</param>
/// <param name="Scale">Po 9 liczb na punkt.</param>
public sealed record BoneTrack(string Bone, MotionCurve Position, MotionCurve Rotation, MotionCurve Scale);

/// <param name="Curve">Po jednej liczbie na punkt.</param>
public sealed record NumberTrack(string Name, MotionCurve Curve);

/// <summary>Krzywa B-spline. Pusta oznacza wartość neutralną.</summary>
/// <param name="Degree">Stopień od 0 do 3. Zero oznacza skoki.</param>
/// <param name="Knots">Czasy w sekundach. Gdy ich nie ma, a są punkty, każdy punkt to jedna klatka.</param>
/// <param name="Points">Liczby wszystkich punktów po kolei.</param>
public sealed record MotionCurve(int Degree, float[] Knots, float[] Points);

/// <summary>Znacznik w klipie, na przykład chwila trafienia.</summary>
/// <param name="Time">Czas od początku w sekundach.</param>
public sealed record ClipMarker(float Time, string Text);
