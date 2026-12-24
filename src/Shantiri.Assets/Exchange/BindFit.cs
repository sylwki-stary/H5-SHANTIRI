using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>
/// Dopasowuje szkielet z pliku do szkieletu z gry. Edytor mógł zmienić układ osi, jednostkę, miejsce całego modelu albo pozę, w której siatka
/// jest połączona z kośćmi. Gra ma swój szkielet i tego nie zmienia, więc przeliczyć trzeba siatkę i ruch.
/// </summary>
internal sealed class BindFit
{
    private const int Rounds = 4;
    private const float MaxMove = 0.01f; // Część wielkości modelu.
    private const float MaxTurn = 0.02f; // Długość różnicy osi, około jednego stopnia.

    private readonly Matrix4x4[] _turns;
    private readonly Matrix4x4?[] _moves;

    /// <param name="inverseBind">Macierze z pliku według numerów kości z gry. Null, gdy w pliku nie ma takiej kości.</param>
    public BindFit(SkeletonContent skeleton, Matrix4x4?[] inverseBind)
    {
        int[] known = [.. Enumerable.Range(0, inverseBind.Length).Where(bone => inverseBind[bone] is not null)];
        Matrix4x4[] wanted = [.. skeleton.Bones.Select(bone => ExchangeAxes.Invert(bone.InverseBind))];
        var found = new Matrix4x4[inverseBind.Length];
        foreach (var bone in known)
            found[bone] = ExchangeAxes.Invert(inverseBind[bone]!.Value);
        // Zwykły przypadek: kości stoją tam, gdzie po eksporcie. Wtedy liczby siatki wracają bez błędów zaokrągleń.
        var size = FindSize(known.Select(bone => wanted[bone].Translation));
        ToGame = known.All(bone => IsClose(found[bone] * ExchangeAxes.ToGame, wanted[bone], size)) ? ExchangeAxes.ToGame : Fit(known, found, wanted, size);

        _moves = new Matrix4x4?[inverseBind.Length];
        // Inny układ osi w kościach to nie ruch, o ile dotyczy większości z nich.
        var hasOwnAxes = known.Count(bone => GetTurn(found[bone] * ToGame, wanted[bone]) > MaxTurn) > known.Length / 2;
        var moved = new List<string>();
        foreach (var bone in known)
        {
            var place = RemoveScale(found[bone] * ToGame);
            if (Vector3.Distance(place.Translation, wanted[bone].Translation) <= MaxMove * size && (hasOwnAxes || GetTurn(place, wanted[bone]) <= MaxTurn))
                continue;
            if (hasOwnAxes) // Bez wspólnych osi nie wiadomo, o ile kość się obróciła, więc liczy się tylko przesunięcie.
                place = wanted[bone] with { Translation = place.Translation };
            _moves[bone] = ExchangeAxes.Invert(place) * wanted[bone];
            moved.Add(skeleton.Bones[bone].Name);
        }
        Moved = moved;
        Scale = 1 / GetScale(ToGame);
        _turns = new Matrix4x4[inverseBind.Length];
        // Stały obrót między osiami kości z gry i z pliku.
        foreach (var bone in known)
            _turns[bone] = ExchangeAxes.Invert(found[bone] * GetMove(bone) * skeleton.Bones[bone].InverseBind);
        Known = known;
    }

    /// <summary>Zamienia punkt z pliku na punkt w układzie gry.</summary>
    public Matrix4x4 ToGame { get; }

    /// <summary>Ile razy model w pliku jest większy.</summary>
    public float Scale { get; }

    /// <summary>Kości, które w pliku stoją gdzie indziej niż w grze.</summary>
    public IReadOnlyList<string> Moved { get; }
    public IReadOnlyList<int> Known { get; }

    /// <summary>Zamienia punkt siatki połączony z tą kością na punkt siatki z gry.</summary>
    public Matrix4x4 GetMove(int bone) => _moves[bone] is { } move ? ToGame * move : ToGame;

    /// <summary>Miejsce kości z gry, gdy kość z pliku stoi w podanym miejscu.</summary>
    public Matrix4x4 GetPlace(int bone, Matrix4x4 place) => _turns[bone] * place;

    /// <summary>Wspólne przesunięcie, obrót i skala dla większości kości. Kości, które odstają, w kolejnych rundach już się nie liczą.</summary>
    private static Matrix4x4 Fit(int[] known, Matrix4x4[] found, Matrix4x4[] wanted, float size)
    {
        var used = known;
        var result = ExchangeAxes.ToGame;
        for (var round = 0; round < Rounds && used.Length > 0; round++)
        {
            var (from, to) = (Mean(used.Select(bone => found[bone].Translation)), Mean(used.Select(bone => wanted[bone].Translation)));
            var (spreadFrom, spreadTo) = (used.Sum(bone => Vector3.Distance(found[bone].Translation, from)), used.Sum(bone => Vector3.Distance(wanted[bone].Translation, to)));
            var scale = spreadFrom > 1e-4f && spreadTo > 1e-4f ? spreadTo / spreadFrom : 1;
            var turn = FindTurn([.. used.Select(bone => (found[bone].Translation - from, wanted[bone].Translation - to))],
                [.. used.Select(bone => (found[bone], wanted[bone]))]);
            result = Matrix4x4.CreateTranslation(-from) * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(to);
            var fit = result;
            int[] close = [.. known.OrderBy(bone => Vector3.Distance((found[bone] * fit).Translation, wanted[bone].Translation)).Take(Math.Max(3, known.Length * 3 / 4))
                .Where(bone => round < Rounds - 2 || Vector3.Distance((found[bone] * fit).Translation, wanted[bone].Translation) <= MaxMove * size)];
            if (close.Length >= Math.Min(3, known.Length))
                used = close;
        }
        return result;
    }

    /// <summary>Obrót, który najlepiej układa punkty jedne na drugich. Gdy punktów jest za mało, liczą się osie kości.</summary>
    // Metoda Horna: szukany obrót to wektor własny macierzy 4 na 4 o największej wartości.
    private static Quaternion FindTurn(IReadOnlyList<(Vector3 From, Vector3 To)> points, IReadOnlyList<(Matrix4x4 From, Matrix4x4 To)> bones)
    {
        var sum = new double[3, 3];
        var size = points.Sum(point => point.From.Length() * point.To.Length());
        foreach (var (from, to) in points)
            Add(from, to, 1);
        // Osie kości ważą mało: rozstrzygają tylko wtedy, gdy punkty leżą na jednej linii.
        var weight = Math.Max(size * 1e-3 / Math.Max(1, bones.Count), 1e-6);
        foreach (var (from, to) in bones)
            for (var axis = 0; axis < 3; axis++)
                Add(Vector3.Normalize(new(from[axis, 0], from[axis, 1], from[axis, 2])), Vector3.Normalize(new(to[axis, 0], to[axis, 1], to[axis, 2])), weight);

        var (xx, xy, xz, yx, yy, yz, zx, zy, zz) = (sum[0, 0], sum[0, 1], sum[0, 2], sum[1, 0], sum[1, 1], sum[1, 2], sum[2, 0], sum[2, 1], sum[2, 2]);
        double[,] matrix =
        {
            { xx + yy + zz, yz - zy, zx - xz, xy - yx },
            { yz - zy, xx - yy - zz, xy + yx, zx + xz },
            { zx - xz, xy + yx, yy - xx - zz, yz + zy },
            { xy - yx, zx + xz, yz + zy, zz - xx - yy },
        };
        var shift = 0d;
        for (var row = 0; row < 4; row++)
            shift = Math.Max(shift, Enumerable.Range(0, 4).Sum(column => Math.Abs(matrix[row, column])));
        for (var row = 0; row < 4; row++)
            matrix[row, row] += shift;
        // Każde podniesienie do kwadratu podwaja liczbę kroków w stronę szukanego wektora. Przy punktach na jednej linii potrzeba ich tysięcy.
        const int doublings = 40;
        for (var step = 0; step < doublings; step++)
        {
            var square = new double[4, 4];
            for (var row = 0; row < 4; row++)
                for (var column = 0; column < 4; column++)
                    square[row, column] = Enumerable.Range(0, 4).Sum(i => matrix[row, i] * matrix[i, column]);
            var largest = square.Cast<double>().Max(Math.Abs);
            for (var row = 0; row < 4; row++)
                for (var column = 0; column < 4; column++)
                    matrix[row, column] = square[row, column] / largest;
        }
        double[] start = [1, 0.1, 0.2, 0.3]; // Dowolny początek, który nie jest prostopadły do wyniku.
        double[] vector = [.. Enumerable.Range(0, 4).Select(row => Enumerable.Range(0, 4).Sum(column => matrix[row, column] * start[column]))];
        return Quaternion.Normalize(new((float)vector[1], (float)vector[2], (float)vector[3], (float)vector[0]));

        void Add(Vector3 from, Vector3 to, double times)
        {
            for (var row = 0; row < 3; row++)
                for (var column = 0; column < 3; column++)
                    sum[row, column] += (double)from[row] * to[column] * times;
        }
    }

    private static bool IsClose(Matrix4x4 a, Matrix4x4 b, float size) =>
        Vector3.Distance(a.Translation, b.Translation) <= 1e-3f * size && ExchangeAxes.GetDifference(a, b) <= 1e-3f;

    private static float GetTurn(Matrix4x4 a, Matrix4x4 b) => ExchangeAxes.GetDifference(RemoveScale(a), RemoveScale(b));

    private static Matrix4x4 RemoveScale(Matrix4x4 matrix)
    {
        for (var row = 0; row < 3; row++)
        {
            var axis = Vector3.Normalize(new(matrix[row, 0], matrix[row, 1], matrix[row, 2]));
            (matrix[row, 0], matrix[row, 1], matrix[row, 2]) = (axis.X, axis.Y, axis.Z);
        }
        return matrix;
    }

    private static float GetScale(Matrix4x4 matrix) => new Vector3(matrix.M11, matrix.M12, matrix.M13).Length();

    private static Vector3 Mean(IEnumerable<Vector3> points)
    {
        var (sum, count) = (Vector3.Zero, 0);
        foreach (var point in points)
            (sum, count) = (sum + point, count + 1);
        return sum / Math.Max(1, count);
    }

    private static float FindSize(IEnumerable<Vector3> points)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var point in points)
            (min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
        return min.X > max.X || min == max ? 1 : Vector3.Distance(min, max);
    }
}
