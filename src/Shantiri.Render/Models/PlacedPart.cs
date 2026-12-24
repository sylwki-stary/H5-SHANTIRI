using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Część modelu w jednym miejscu sceny. Wiele miejsc może używać tych samych danych na karcie.</summary>
internal sealed class PlacedPart
{
    public PlacedPart(ModelPart content, PartBuffers buffers, Matrix4x4 place, float opacity, Vector4? outline = null, SceneObject? source = null)
    {
        (Content, Buffers, Place, Opacity, Outline, Source) = (content, buffers, place, opacity, outline, source);
        var (half, x, y, z) = ((buffers.Max - buffers.Min) / 2, place.M11, place.M12, place.M13);
        Center = place.IsIdentity ? buffers.Center : Vector3.Transform(buffers.Center, place);
        Half = place.IsIdentity ? half : Vector3.Abs(new Vector3(x, y, z)) * half.X + Vector3.Abs(new Vector3(place.M21, place.M22, place.M23)) * half.Y
            + Vector3.Abs(new Vector3(place.M31, place.M32, place.M33)) * half.Z;
    }

    public ModelPart Content { get; }
    public PartBuffers Buffers { get; }
    public Matrix4x4 Place { get; }
    public float Opacity { get; }

    /// <summary>Kolor obrysu albo null, gdy obiekt go nie ma.</summary>
    public Vector4? Outline { get; }

    /// <summary>Obiekt sceny, do którego należy część, albo null.</summary>
    public SceneObject? Source { get; }

    /// <summary>Środek pudełka wokół części i połowa jego wielkości, już na scenie.</summary>
    public Vector3 Center { get; }
    public Vector3 Half { get; }
    public Vector3 Min => Center - Half;
    public Vector3 Max => Center + Half;

    /// <summary>Wiersze macierzy dla programu karty, a po nich czynnik, który przywraca normalnym długość 1.</summary>
    public Vector4[] GetRows()
    {
        var length = new Vector3(Place.M11, Place.M12, Place.M13).Length();
        return
        [
            new(Place.M11, Place.M21, Place.M31, Place.M41), new(Place.M12, Place.M22, Place.M32, Place.M42), new(Place.M13, Place.M23, Place.M33, Place.M43),
            new(length > 0 ? 1 / length : 1, 0, 0, 0),
        ];
    }

    /// <summary>
    /// O ile radianów kołysanie w tym miejscu różni się od kołysania w środku sceny. Dzięki temu drzewa obok siebie nie poruszają się równo.
    /// </summary>
    // H5-Render: docs/engine/06-geometry.md §4, VA 00AABDC0. Gra dodaje do sumy współrzędnych liczbę losową od 0 do 3,
    // a tutaj wynika ona z miejsca, żeby obraz był za każdym razem taki sam.
    public float FindWindPhase()
    {
        if (Place.IsIdentity)
            return 0;
        var random = MathF.Abs(MathF.Sin(Place.M41 * 12.9898f + Place.M42 * 78.233f) * 43758.547f) % 1;
        return (Place.M41 + Place.M42 + random * 3) * 0.2f;
    }
}
