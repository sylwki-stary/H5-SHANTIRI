using System.Numerics;
using System.Runtime.InteropServices;

namespace Shantiri.Core;

/// <summary>Odczytana zawartość pliku, który nie jest obiektem XDB: tekstury, siatki, szkieletu albo klipu animacji.</summary>
public abstract record ResourceContent;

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
/// <param name="IsSkinned">Położenia wierzchołków zależą od kości.</param>
public sealed record MeshPart(MeshVertex[] Vertices, ushort[] Indices, bool IsSkinned);

/// <summary>Wierzchołek w pozie zapisanej w pliku.</summary>
/// <param name="Texture">Współrzędne tekstury głównej.</param>
/// <param name="Texture2">Współrzędne drugiej tekstury.</param>
/// <param name="Color">Mnoży światło. Bajty od najmłodszego: niebieski, zielony, czerwony, krycie.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshVertex(Vector3 Position, Vector3 Normal, Vector2 Texture, Vector2 Texture2, uint Color);

public sealed record SkeletonContent(string Name, IReadOnlyList<Bone> Bones) : ResourceContent;

/// <param name="Parent">Numer kości nadrzędnej albo -1.</param>
public sealed record Bone(string Name, int Parent);

/// <param name="Duration">Czas trwania w sekundach.</param>
/// <param name="TimeStep">Odstęp klatek w sekundach.</param>
/// <param name="Tracks">Liczba animowanych kości.</param>
public sealed record ClipContent(string Name, float Duration, float TimeStep, int Tracks, IReadOnlyList<ClipMarker> Markers) : ResourceContent;

/// <summary>Znacznik w klipie, na przykład chwila trafienia.</summary>
/// <param name="Time">Czas od początku w sekundach.</param>
public sealed record ClipMarker(float Time, string Text);
