using System.Numerics;

namespace Shantiri.Assets.Exchange;

/// <summary>
/// Układ osi. W grze Z jest pionowe i model patrzy w stronę -Y, a w glTF pionowe jest Y i model patrzy w stronę +Z.
/// Kolejność wierzchołków w trójkącie jest w obu taka sama, bo zmiana jest obrotem.
/// </summary>
internal static class ExchangeAxes
{
    public static Matrix4x4 ToGltf { get; } = new(1, 0, 0, 0, 0, 0, -1, 0, 0, 1, 0, 0, 0, 0, 0, 1);
    public static Matrix4x4 ToGame { get; } = Matrix4x4.Transpose(ToGltf);

    public static Matrix4x4 Invert(Matrix4x4 matrix) =>
        Matrix4x4.Invert(matrix, out var result) ? result : throw new InvalidDataException("Kość albo obiekt ma skalę zero, więc nie da się go przeliczyć.");

    /// <summary>Przesunięcie, obrót i skala z macierzy.</summary>
    /// <param name="isExact">Fałsz, gdy macierz ma pochylenie, którego glTF nie zapisze.</param>
    public static GltfTransform Split(Matrix4x4 matrix, out bool isExact)
    {
        const float tolerance = 1e-3f;
        if (!Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var position))
        {
            // Pochylenie: osie nie są do siebie prostopadłe. Zostaje obrót najbliższy osiom Z i Y.
            scale = new(Row(matrix, 0).Length(), Row(matrix, 1).Length(), Row(matrix, 2).Length());
            var (up, side) = (Vector3.Normalize(Row(matrix, 2)), Row(matrix, 1));
            side = Vector3.Normalize(side - up * Vector3.Dot(side, up));
            var front = Vector3.Cross(side, up);
            rotation = Quaternion.CreateFromRotationMatrix(new(front.X, front.Y, front.Z, 0, side.X, side.Y, side.Z, 0, up.X, up.Y, up.Z, 0, 0, 0, 0, 1));
            position = matrix.Translation;
        }
        // Bez tego skala każdej kości różniłaby się od jedynki o błąd zaokrąglenia.
        if (Vector3.Distance(scale, Vector3.One) < 1e-5f)
            scale = Vector3.One;
        var result = new GltfTransform(position, Quaternion.Normalize(rotation), scale);
        isExact = GetDifference(result.ToMatrix(), matrix) < tolerance * Math.Max(1, scale.Length());
        return result;
    }

    /// <summary>Największa różnica w obrocie i skali.</summary>
    public static float GetDifference(Matrix4x4 a, Matrix4x4 b)
    {
        var difference = a - b;
        return Math.Max(Row(difference, 0).Length(), Math.Max(Row(difference, 1).Length(), Row(difference, 2).Length()));
    }

    private static Vector3 Row(Matrix4x4 matrix, int row) => new(matrix[row, 0], matrix[row, 1], matrix[row, 2]);
}
