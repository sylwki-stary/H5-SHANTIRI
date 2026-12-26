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
    private const float Rounding = 1e-3f;
    private const float ShortBone = 0.03f; // Część najdłuższej kości. W krótszej za dużo ważą zaokrąglenia.
    private const float SameOffset = 0.1f; // Część długości kości.
    private const float SameShare = 0.75f;

    private readonly Matrix4x4[] _turns;
    private readonly Matrix4x4[] _moves;

    /// <param name="inverseBind">Macierze z pliku według numerów kości z gry. Null, gdy w pliku nie ma takiej kości.</param>
    public BindFit(SkeletonContent skeleton, Matrix4x4?[] inverseBind)
    {
        int[] known = [.. Enumerable.Range(0, inverseBind.Length).Where(bone => inverseBind[bone] is not null)];
        Matrix4x4[] places = [.. skeleton.Bones.Select(bone => ExchangeAxes.Invert(bone.InverseBind))];
        var found = new Matrix4x4[inverseBind.Length];
        foreach (var bone in known)
            found[bone] = ExchangeAxes.Invert(inverseBind[bone]!.Value);
        // Dalej liczą się miejsca i kierunki. Skala kości w tej pozie bywa w grze prawie zerowa, a osobno jej nie widać.
        var scales = found.Select(GetScale).ToArray();
        // Edytor, który gubi skalę kości, przelicza też siatkę. Widać to także wtedy, gdy same kości stoją w obu pozach tak samo.
        var hasLostScale = CountScaled(found) < CountScaled(places);
        foreach (var bone in known)
            found[bone] = RemoveScale(found[bone]);

        Matrix4x4[] exact = [.. places.Select(RemoveScale)];
        var edited = RemoveScales(skeleton, places, out var isSkewed);
        var size = FindSize(known.Select(bone => exact[bone].Translation));
        // Zwykły przypadek: kości stoją tam, gdzie po eksporcie. Wtedy liczby siatki wracają bez błędów zaokrągleń.
        var ways = hasLostScale ? new[] { edited, exact } : [exact, edited];
        var (wanted, fit) = ways.Select(places => (Places: places, Fit: ExchangeAxes.ToGame)).MaxBy(way => CountClose(way, Rounding));
        if (CountClose((wanted, fit), Rounding) <= known.Length / 2)
            (wanted, fit) = ways.Select(places => (Places: places, Fit: Fit(known, found, places, size))).MaxBy(way => CountClose(way, MaxMove));
        // Inny układ osi w kościach to nie ruch, o ile dotyczy większości z nich, a same kości stoją na swoich miejscach.
        var hasOwnAxes = known.Count(bone => ExchangeAxes.GetDifference(RemoveScale(found[bone] * fit), wanted[bone]) > MaxTurn) > known.Length / 2;
        if (hasOwnAxes && CountClose((wanted, fit), MaxMove) < SameShare * known.Length && IsPosed(skeleton, known, found, exact, out var ratio))
            (hasOwnAxes, wanted, fit) = (false, exact, ExchangeAxes.Invert(found[known[0]]) * Matrix4x4.CreateScale(ratio) * exact[known[0]]); // Pierwsza jest nadrzędna dla reszty, więc idzie z nią cały model.
        IsRemapped = wanted == edited;
        ToGame = fit;
        Scale = 1 / GetScale(ToGame);

        // Powiększony obiekt szkieletu ma skalę także w kościach. Po zatwierdzeniu skali w edytorze (Ctrl+A) większe są tylko odległości.
        var boneScale = known.Length == 0 ? 1 : known.Select(bone => wanted == edited ? scales[bone] : scales[bone] / GetScale(places[bone])).Order().ElementAt(known.Length / 2);
        var unit = Math.Abs(MathF.Log(boneScale)) < Math.Abs(MathF.Log(boneScale / Scale)) ? Scale : 1;
        (_turns, _moves) = (new Matrix4x4[inverseBind.Length], new Matrix4x4[inverseBind.Length]);
        var moved = new List<string>();
        foreach (var bone in known)
        {
            var place = RemoveScale(found[bone] * ToGame);
            // Stały obrót między osiami kości z gry i z pliku.
            _turns[bone] = Matrix4x4.CreateScale(unit) * (hasOwnAxes ? GetAxes(wanted[bone]) * ExchangeAxes.Invert(GetAxes(place)) : Matrix4x4.Identity);
            _moves[bone] = FindMove(inverseBind[bone]!.Value, skeleton.Bones[bone].InverseBind, places[bone], _turns[bone], size);
            if (!(IsRemapped && isSkewed[bone]) && (Vector3.Distance(place.Translation, wanted[bone].Translation) > MaxMove * size || !hasOwnAxes && ExchangeAxes.GetDifference(place, wanted[bone]) > MaxTurn))
                moved.Add(skeleton.Bones[bone].Name);
        }
        Moved = moved;
        Known = known;

        int CountScaled(Matrix4x4[] bones)
        {
            var middle = known.Length == 0 ? 1 : known.Select(bone => GetScale(bones[bone])).Order().ElementAt(known.Length / 2);
            return known.Count(bone => Enumerable.Range(0, 3).Any(axis => Math.Abs(GetAxis(bones[bone], axis).Length() - middle) > 0.01f * middle));
        }

        int CountClose((Matrix4x4[] Places, Matrix4x4 Fit) way, float tolerance) => known.Count(bone => RemoveScale(found[bone] * way.Fit) is var place
            && Vector3.Distance(place.Translation, way.Places[bone].Translation) <= tolerance * size && (tolerance > Rounding || ExchangeAxes.GetDifference(place, way.Places[bone]) <= tolerance));
    }

    /// <summary>
    /// Pokrewna jednostka może mieć te same kości, a siatkę połączoną z nimi w innej pozie. Fanatyk z Renegatów stoi w niej z bronią w ręku, a Zbrojny
    /// ma ręce rozłożone. Miejsce kości względem nadrzędnej nie zależy od pozy, a po zmianie osi w edytorze jest inne.
    /// </summary>
    /// <param name="ratio">Ile razy kości w grze są dłuższe.</param>
    // Sprawdzone na modelach Zbrojnego, Miecznika i Fanatyka z gry.
    private static bool IsPosed(SkeletonContent skeleton, int[] known, Matrix4x4[] found, Matrix4x4[] wanted, out float ratio)
    {
        ratio = 1;
        var pairs = new List<(Vector3 From, Vector3 To)>();
        foreach (var bone in known)
        {
            var parent = skeleton.Bones[bone].Parent;
            while (parent >= 0 && Array.BinarySearch(known, parent) < 0)
                parent = skeleton.Bones[parent].Parent;
            if (parent >= 0)
                pairs.Add((GetInside(found, bone, parent), GetInside(wanted, bone, parent)));
        }
        if (pairs.Count == 0)
            return false;
        var shortest = ShortBone * pairs.Max(pair => pair.To.Length());
        float[] ratios = [.. pairs.Where(pair => pair.To.Length() > shortest && pair.From.Length() > float.Epsilon).Select(pair => pair.To.Length() / pair.From.Length()).Order()];
        if (ratios.Length < 3) // Dwie kości mogą się zgadzać przypadkiem.
            return false;
        var middle = ratio = ratios[ratios.Length / 2];
        return pairs.Count(pair => Vector3.Distance(pair.From * middle, pair.To) <= Math.Max(shortest, SameOffset * pair.To.Length())) >= SameShare * pairs.Count;

        static Vector3 GetInside(Matrix4x4[] places, int bone, int parent) => Vector3.Transform(places[bone].Translation, ExchangeAxes.Invert(places[parent]));
    }

    /// <summary>Zamienia punkt z pliku na punkt w układzie gry.</summary>
    public Matrix4x4 ToGame { get; }

    /// <summary>Ile razy model w pliku jest większy.</summary>
    public float Scale { get; }

    /// <summary>Kości, które w pliku stoją gdzie indziej niż w grze.</summary>
    public IReadOnlyList<string> Moved { get; }
    public IReadOnlyList<int> Known { get; }

    /// <summary>Edytor przeliczył siatkę na własną pozę łączenia, więc wierzchołek z kilkoma kośćmi trzeba przeliczyć odwrotnie do tego, co zrobił.</summary>
    public bool IsRemapped { get; }

    /// <summary>Zamienia punkt siatki połączony z tą kością na punkt siatki z gry.</summary>
    public Matrix4x4 GetMove(int bone) => _moves[bone];

    /// <summary>Miejsce kości z gry, gdy kość z pliku stoi w podanym miejscu.</summary>
    public Matrix4x4 GetPlace(int bone, Matrix4x4 place) => _turns[bone] * place;

    /// <summary>Miejsce kości z gry względem nadrzędnej, gdy znane jest miejsce kości z pliku względem jej nadrzędnej.</summary>
    public Matrix4x4 GetPlace(int bone, Matrix4x4 place, int parent) => _turns[bone] * place * ExchangeAxes.Invert(_turns[parent]);

    /// <summary>
    /// Blender łączy siatkę z kośćmi po swojemu: kość główną zostawia w pozie spoczynkowej, a z pozostałych bierze przesunięcie i obrót względem
    /// nadrzędnej, bez skali. Siatkę przelicza tak, żeby wyglądała tak samo. Kości stoją wtedy gdzie indziej niż w grze, choć nikt ich nie ruszał.
    /// </summary>
    /// <param name="isSkewed">Kości, których obrotu w tej pozie nie da się przewidzieć: skala nadrzędnej, inna dla każdej osi, pochyliła im osie.</param>
    // Sprawdzone na plikach zapisanych przez Blendera. Odbicie lustrzane zamienia on na odwrócenie wszystkich osi.
    private static Matrix4x4[] RemoveScales(SkeletonContent skeleton, Matrix4x4[] places, out bool[] isSkewed)
    {
        var result = new Matrix4x4[places.Length];
        isSkewed = new bool[places.Length];
        foreach (var (index, bone) in skeleton.Bones.Index())
        {
            var local = bone.Parent < 0 ? ModelExporter.ToMatrix(bone.Rest) : places[index] * skeleton.Bones[bone.Parent].InverseBind;
            var axes = GetAxes(RemoveScale(local));
            if (axes.GetDeterminant() < 0)
                axes *= -1;
            var turn = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes)));
            isSkewed[index] = bone.Parent >= 0 && isSkewed[bone.Parent] || ExchangeAxes.GetDifference(turn, axes with { M44 = 1 }) > Rounding;
            result[index] = (turn with { Translation = local.Translation }) * (bone.Parent < 0 ? Matrix4x4.Identity : result[bone.Parent]);
        }
        return result;
    }

    /// <summary>Punkt siatki ma względem kości z gry leżeć tam, gdzie leży względem kości z pliku.</summary>
    private Matrix4x4 FindMove(Matrix4x4 inverseBind, Matrix4x4 known, Matrix4x4 place, Matrix4x4 turn, float size)
    {
        // Najpierw sprawdzenie bez odwracania, bo przy skali bliskiej zera odwrotność jest niedokładna.
        if (IsSame(inverseBind, ToGame * known, 1e-4f, size))
            return ToGame;
        var move = inverseBind * ExchangeAxes.Invert(turn) * place;
        return Vector3.Distance(move.Translation, ToGame.Translation) <= 1e-5f * size && ExchangeAxes.GetDifference(move, ToGame) <= 1e-5f ? ToGame : move;
    }

    // Skala kości mnoży kolumny, więc każdą porównuje się z jej własną wielkością.
    private static bool IsSame(Matrix4x4 a, Matrix4x4 b, float tolerance, float size)
    {
        for (var column = 0; column < 3; column++)
        {
            var length = new Vector3(b[0, column], b[1, column], b[2, column]).Length();
            for (var row = 0; row < 4; row++)
                if (Math.Abs(a[row, column] - b[row, column]) > tolerance * length * (row == 3 ? size : 1))
                    return false;
        }
        return true;
    }

    private static Vector3 GetAxis(Matrix4x4 matrix, int row) => new(matrix[row, 0], matrix[row, 1], matrix[row, 2]);

    private static Matrix4x4 GetAxes(Matrix4x4 matrix) => matrix with { Translation = Vector3.Zero };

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

    private static Matrix4x4 RemoveScale(Matrix4x4 matrix)
    {
        for (var row = 0; row < 3; row++)
        {
            var axis = GetAxis(matrix, row);
            axis /= Math.Max(axis.Length(), float.Epsilon);
            (matrix[row, 0], matrix[row, 1], matrix[row, 2]) = (axis.X, axis.Y, axis.Z);
        }
        return matrix;
    }

    // Skala jest wspólna, więc oś ściśnięta do zera nic o niej nie mówi. Bierze się środkową z trzech.
    private static float GetScale(Matrix4x4 matrix) =>
        Enumerable.Range(0, 3).Select(row => GetAxis(matrix, row).Length()).Order().ElementAt(1);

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
