using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Animation.Clips;

/// <summary>Wartość krzywej B-spline w danej chwili.</summary>
// H5-Render: docs/pseudocode/granny-sampling.md §3 (granny2.dll 5003CFC0, 50012B90)
internal static class CurveSampler
{
    /// <param name="frame">Numer klatki, dla krzywych z jednym punktem na klatkę.</param>
    /// <param name="result">Tyle liczb, ile ma jeden punkt.</param>
    /// <returns>Fałsz, gdy krzywa jest pusta. Wynik się wtedy nie zmienia.</returns>
    public static bool TryRead(MotionCurve curve, float time, int frame, Span<float> result)
    {
        var size = result.Length;
        var (degree, knots, points) = curve;
        if (points.Length == 0)
            return false;
        if (knots.Length <= 1)
        {
            Point(knots.Length == 1 ? 0 : Math.Min(frame, points.Length / size - 1)).CopyTo(result);
            return true;
        }

        var last = knots.Length - 1;
        var next = Array.BinarySearch(knots, time);
        if (next < 0)
            next = ~next;
        while (next > 0 && knots[next - 1] >= time)
            next--; // Przy równych węzłach liczy się pierwszy.
        next = Math.Clamp(next, 1, last);
        if (degree == 0)
        {
            Point(next).CopyTo(result);
            return true;
        }

        // Punkty krzywej leżą obok ruchu, a nie na nim, więc łączy się po degree + 1 naraz. Poza końcami powtarza się skrajny.
        Span<float> window = stackalloc float[(degree + 1) * size];
        for (var i = 0; i <= degree; i++)
        {
            var point = window.Slice(i * size, size);
            Point(Math.Clamp(next - degree + i, 0, last)).CopyTo(point);
            // Gra wyrównuje znaki obrotów tylko wtedy, gdy okno wystaje poza krzywą.
            if (size == 4 && i > 0 && (next < degree || next + degree > knots.Length)
                && Vector4.Dot(new(window.Slice((i - 1) * size, size)), new(point)) < 0)
                (-new Vector4(point)).CopyTo(point);
        }
        for (var round = 1; round <= degree; round++)
            for (var i = degree; i >= round; i--)
            {
                var (from, to) = (Knot(next - 1 - degree + i), Knot(next + i - round));
                var part = (time - from) / (to - from);
                for (var k = 0; k < size; k++)
                    window[i * size + k] = (1 - part) * window[(i - 1) * size + k] + part * window[i * size + k];
            }
        window[^size..].CopyTo(result);
        return true;

        ReadOnlySpan<float> Point(int index) => points.AsSpan(index * size, size);
        float Knot(int index) => knots[Math.Clamp(index, 0, last)];
    }
}
