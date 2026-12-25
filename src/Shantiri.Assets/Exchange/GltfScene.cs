using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Zawartość pliku .glb: tylko to, co ma odpowiednik w grze. Układ osi jest taki, jak w glTF.</summary>
/// <param name="Unread">Czego z pliku program nie bierze.</param>
internal sealed record GltfScene(IReadOnlyList<GltfNode> Nodes, IReadOnlyList<GltfMesh> Meshes, IReadOnlyList<GltfMaterial> Materials,
    IReadOnlyList<GltfImage> Images, IReadOnlyList<GltfSkin> Skins, IReadOnlyList<GltfAnimation> Animations, IReadOnlyList<string> Unread)
{
    /// <summary>Miejsce węzła na scenie w pozie zapisanej w pliku.</summary>
    public Matrix4x4 GetPlace(int node) =>
        Nodes[node].Parent < 0 ? Nodes[node].Local.ToMatrix() : Nodes[node].Local.ToMatrix() * GetPlace(Nodes[node].Parent);
}

/// <param name="Parent">Numer węzła nadrzędnego albo -1.</param>
/// <param name="Mesh">Numer siatki albo -1.</param>
/// <param name="Skin">Numer szkieletu, który porusza siatką, albo -1.</param>
internal sealed record GltfNode(string Name, int Parent, GltfTransform Local, int Mesh = -1, int Skin = -1);

/// <summary>Najpierw skala, potem obrót i przesunięcie.</summary>
internal readonly record struct GltfTransform(Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
    public static GltfTransform Identity { get; } = new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    public Matrix4x4 ToMatrix()
    {
        var matrix = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation);
        matrix.Translation = Position;
        return matrix;
    }
}

/// <param name="Primitives">Po jednej części na materiał.</param>
internal sealed record GltfMesh(string Name, IReadOnlyList<GltfPrimitive> Primitives);

/// <param name="Normals">Puste, gdy plik ich nie ma.</param>
/// <param name="Texture2">Drugie współrzędne tekstury. Puste, gdy plik ich nie ma.</param>
/// <param name="Skin">Kości i wagi wierzchołków. Puste, gdy siatka jest sztywna.</param>
/// <param name="Material">Numer materiału albo -1.</param>
internal sealed record GltfPrimitive(Vector3[] Positions, Vector3[] Normals, Vector2[] Texture, Vector2[] Texture2, GltfInfluence[][] Skin,
    int[] Indices, int Material);

/// <param name="Joint">Numer na liście kości szkieletu.</param>
internal readonly record struct GltfInfluence(int Joint, float Weight);

/// <param name="Color">Mnoży teksturę.</param>
/// <param name="Image">Numer obrazu z kolorem albo -1.</param>
internal sealed record GltfMaterial(string Name, Vector4 Color, int Image)
{
    /// <summary>OPAQUE, MASK albo BLEND.</summary>
    public string Alpha { get; init; } = "OPAQUE";
    public float AlphaCutoff { get; init; } = 0.5f;
    public bool IsTwoSided { get; init; }

    /// <summary>Światło nie zmienia koloru.</summary>
    public bool IsUnlit { get; init; }
    public bool WrapX { get; init; } = true;
    public bool WrapY { get; init; } = true;

    /// <summary>Które współrzędne tekstury bierze kolor.</summary>
    public int TextureSet { get; init; }

    /// <summary>Przesunięcie, obrót i skala współrzędnych tekstury.</summary>
    public Matrix3x2 TextureMove { get; init; } = Matrix3x2.Identity;

    /// <summary>Materiał innego modelu z gry, z którego pochodzi ten. Nie trafia do pliku .glb.</summary>
    public GameMaterial? Game { get; init; }

    /// <summary>Zmiany pól, których glTF nie zna. Nie trafiają do pliku .glb.</summary>
    public MaterialFinish? Finish { get; init; }
}

/// <param name="Gloss">Maska połysku, gdy część ma go dostać.</param>
/// <param name="SpecFactor">Ostrość odblasku w takiej postaci, w jakiej zapisuje ją gra.</param>
internal sealed record MaterialFinish(KitFinish Fields, TextureImage? Gloss, float SpecFactor);

/// <param name="Number">Miejsce na liście materiałów tamtego modelu.</param>
/// <param name="IsRepainted">Obrazu nie ma w plikach gry, bo zmieniono jego kolory albo jest z moda, więc materiał potrzebuje własnej tekstury.</param>
internal sealed record GameMaterial(ExchangeSource Source, int Number, bool IsRepainted = false);

internal sealed record GltfImage(string Name, byte[] File);

/// <param name="Joints">Numery węzłów, które są kośćmi.</param>
/// <param name="InverseBind">Zamienia punkt siatki na punkt względem kości.</param>
internal sealed record GltfSkin(int[] Joints, Matrix4x4[] InverseBind);

internal sealed record GltfAnimation(string Name, IReadOnlyList<GltfTrack> Tracks)
{
    public float Duration => Tracks.Count == 0 ? 0 : Tracks.Max(track => track.End);
}

/// <summary>Ruch jednego węzła. Puste kanały zostawiają węzeł tam, gdzie stoi w pozie z pliku.</summary>
internal sealed record GltfTrack(int Node, GltfChannel? Position, GltfChannel? Rotation, GltfChannel? Scale)
{
    public float End => new[] { Position, Rotation, Scale }.Max(channel => channel?.Times[^1] ?? 0);
}

internal enum GltfInterpolation
{
    Linear,
    Step,
    Cubic,
}

/// <param name="Values">Po jednej wartości na czas, a przy krzywych po trzy: styczna wejścia, wartość i styczna wyjścia.</param>
internal sealed record GltfChannel(float[] Times, Vector4[] Values, GltfInterpolation Interpolation = GltfInterpolation.Linear)
{
    /// <param name="isRotation">Wartość jest obrotem, więc przejście idzie krótszą drogą.</param>
    public Vector4 Read(float time, bool isRotation)
    {
        var next = Array.BinarySearch(Times, time);
        if (next >= 0)
            return Value(next);
        next = ~next;
        if (next == 0 || next == Times.Length)
            return Value(Math.Clamp(next, 0, Times.Length - 1));
        var (from, to) = (Value(next - 1), Value(next));
        var length = Times[next] - Times[next - 1];
        var part = (time - Times[next - 1]) / length;
        switch (Interpolation)
        {
            case GltfInterpolation.Step:
                return from;
            case GltfInterpolation.Cubic:
                var (square, cube) = (part * part, part * part * part);
                var curve = (2 * cube - 3 * square + 1) * from + (cube - 2 * square + part) * length * Values[(next - 1) * 3 + 2]
                    + (3 * square - 2 * cube) * to + (cube - square) * length * Values[next * 3];
                return isRotation ? Vector4.Normalize(curve) : curve;
            default:
                return isRotation ? ToVector(Quaternion.Slerp(ToRotation(from), ToRotation(to), part)) : Vector4.Lerp(from, to, part);
        }
    }

    public static Quaternion ToRotation(Vector4 value) => new(value.X, value.Y, value.Z, value.W);

    public static Vector4 ToVector(Quaternion value) => new(value.X, value.Y, value.Z, value.W);

    private Vector4 Value(int index) => Values[Interpolation == GltfInterpolation.Cubic ? index * 3 + 1 : index];
}
