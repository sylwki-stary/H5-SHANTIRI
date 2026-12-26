using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Liczy, gdzie na części leży przypięty efekt. Gra zna tylko miejsce względem kości, więc każde trafia do tej, która najmocniej rusza tym kawałkiem
/// części. Efekt stoi pionowo wtedy, gdy stoi jednostka, a w ruchu pochyla się razem z kością.
/// </summary>
// H5-Render: docs/pseudocode/attachments.md §2 i §3, VA 00B721A0 i 00895140
internal sealed class EffectPlacer
{
    /// <summary>Część tyle razy dłuższa niż szersza, na przykład miecz, dostaje efekt w kilku miejscach.</summary>
    private const float LongPart = 3;

    /// <summary>Bliżej kości jest zwykle rękojeść, którą trzyma dłoń.</summary>
    private const float Handle = 0.35f;

    /// <summary>Broń z kością dalej od końca niż tyle długości ma drzewce trzymane w środku, na przykład widły.</summary>
    private const float Pole = 0.2f;

    /// <summary>Tyle długości drzewca zajmuje jego koniec roboczy: zęby wideł, ostrze włóczni.</summary>
    private const float Head = 0.35f;

    private readonly SkeletonContent _skeleton;
    private readonly Matrix4x4[] _standing;

    /// <param name="moves">Ruch kości względem pozy z siatki w chwili, w której jednostka stoi. Puste oznacza samą pozę z siatki.</param>
    public EffectPlacer(SkeletonContent skeleton, Matrix4x4[] moves)
    {
        _skeleton = skeleton;
        _standing = [.. skeleton.Bones.Select((bone, number) => ExchangeAxes.Invert(bone.InverseBind) * (number < moves.Length ? moves[number] : Matrix4x4.Identity))];
    }

    /// <summary>Miejsca efektu na gotowej części, już po zmianie proporcji.</summary>
    public IReadOnlyList<EffectPlace> Find(ReadyPart part, KitEffect effect)
    {
        var points = Read(part);
        if (points.Count == 0)
            return [];
        if (effect.Triangle is { } triangle)
            return points.FirstOrDefault(point => point.Number == triangle) is { Weight: > 0 } chosen ? [Place(chosen.Bone, chosen.Center, effect)] : [];
        var line = FindLine(points, _skeleton);
        var count = Math.Clamp(effect.Spots, 1, KitEffect.MostSpots);
        var (from, length) = (Math.Clamp(Math.Min(effect.From, effect.To), 0, 1), Math.Abs(Math.Clamp(effect.To, 0, 1) - Math.Clamp(effect.From, 0, 1)));
        return [.. Enumerable.Range(0, count).Select(spot =>
        {
            var at = line.Start + (from + length * (spot + 0.5f) / count) * line.Length;
            // Środek plastra części, żeby efekt leżał też na wygiętej, na przykład na łuku.
            var (reach, center, weight) = (Math.Max(length / count, 0.05f) * line.Length / 2, Vector3.Zero, 0f);
            foreach (var point in points)
                if (Math.Abs(Vector3.Dot(point.Center, line.Axis) - at) <= reach)
                    (center, weight) = (center + point.Center * point.Weight, weight + point.Weight);
            center = weight > 0 ? center / weight : line.Center + line.Axis * (at - Vector3.Dot(line.Center, line.Axis));
            return Place(points.MinBy(point => Vector3.DistanceSquared(point.Center, center)).Bone, center, effect);
        })];
    }

    /// <summary>Efekt przypięty wprost do kości.</summary>
    /// <param name="point">Miejsce przy tej kości, w pozie z siatki.</param>
    public EffectPlace Pin(int bone, Vector3 point, KitEffect effect) => Place(bone, point, effect);

    /// <summary>To samo miejsce dla uchwytów na podglądzie.</summary>
    public KitEffectSpot Locate(EffectPlace place)
    {
        var bone = _skeleton.Bones.Index().First(known => known.Item.Name == place.Bone).Index;
        return new(bone, Vector3.Transform(place.Position, _standing[bone]), ExchangeAxes.Invert(_standing[bone]) * ExchangeAxes.Invert(_skeleton.Bones[bone].InverseBind));
    }

    /// <summary>Ustawienia, od których zaczyna nowy efekt na tej części.</summary>
    /// <param name="height">Wysokość efektu w jego własnej wielkości albo zero, gdy nie wiadomo.</param>
    public KitEffect Fit(ReadyPart part, KitEffect effect, float height)
    {
        var points = Read(part);
        if (points.Count == 0)
            return effect;
        var line = FindLine(points, _skeleton);
        var isLong = line.Length > LongPart * line.Width;
        // Ogień na całym drzewcu paliłby jednostce ręce i twarz.
        var from = !isLong ? 0 : line.IsPole ? 1 - Head : Handle;
        var spots = !isLong ? 1 : line.IsPole ? 2 : 3;
        var size = line.Length * (1 - from) / spots;
        // Sąsiednie płomienie mają się stykać, więc każdy jest trochę większy niż jego odcinek.
        return effect with { Spots = spots, From = from, To = 1, Fit = height > 0 ? size * 1.3f / height : 1 };
    }

    private EffectPlace Place(int bone, Vector3 point, KitEffect effect)
    {
        var standing = _standing[bone];
        var place = Vector3.Transform(Vector3.Transform(point, _skeleton.Bones[bone].InverseBind), standing) + effect.Move;
        // Założenie: gra mnoży wielkość cząsteczki tylko przez skalę klocka, a jej miejsce także przez skalę kości. Kości jednostek mają skalę bliską 1,
        // więc klocek dostaje samą wielkość efektu.
        return new(Vector3.Transform(place, ExchangeAxes.Invert(standing)), Quaternion.Normalize(Quaternion.Conjugate(FindTurn(standing)) * effect.Rotation), effect.Fit * effect.Size,
            _skeleton.Bones[bone].Name);
    }

    /// <summary>Obrót macierzy bez skali. Kość odbita na drugą stronę nie ma samego obrotu, więc wtedy trzecia oś jest odwrócona.</summary>
    private static Quaternion FindTurn(Matrix4x4 matrix)
    {
        var x = Vector3.Normalize(new Vector3(matrix.M11, matrix.M12, matrix.M13));
        var y = new Vector3(matrix.M21, matrix.M22, matrix.M23);
        y = Vector3.Normalize(y - x * Vector3.Dot(x, y));
        var z = Vector3.Cross(x, y);
        return float.IsFinite(z.X + z.Y + z.Z) ? Quaternion.CreateFromRotationMatrix(new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)) : Quaternion.Identity;
    }

    /// <summary>Najdłuższy kierunek części, zwrócony od końca, za który trzyma się ją przy kości.</summary>
    /// <param name="isLong">Część jest wyraźnie dłuższa niż szersza, na przykład miecz.</param>
    public static Vector3 FindDirection(ReadyPart part, SkeletonContent? skeleton, out bool isLong)
    {
        var points = Read(part);
        var line = points.Count == 0 ? default : FindLine(points, skeleton);
        isLong = line.Length > LongPart * line.Width;
        return points.Count == 0 ? Vector3.UnitZ : line.Axis;
    }

    private readonly record struct Point(int Number, Vector3 Center, float Weight, int Bone);

    /// <summary>Środki trójkątów z ich powierzchnią. Bez powierzchni gęste detale przeciągałyby efekt na swoją stronę.</summary>
    private static List<Point> Read(ReadyPart part)
    {
        var points = new List<Point>();
        foreach (var mesh in part.Meshes)
            for (var triangle = 0; triangle < mesh.Indices.Length / 3; triangle++)
            {
                var (a, b, c) = (mesh.Vertices[mesh.Indices[triangle * 3]], mesh.Vertices[mesh.Indices[triangle * 3 + 1]], mesh.Vertices[mesh.Indices[triangle * 3 + 2]]);
                var area = Vector3.Cross(b.Position - a.Position, c.Position - a.Position).Length();
                var bone = a.Skin.Length == 0 ? 0 : a.Skin.MaxBy(influence => influence.Weight).Joint;
                points.Add(new(triangle < mesh.Numbers.Length ? mesh.Numbers[triangle] : -1, (a.Position + b.Position + c.Position) / 3, Math.Max(area, 1e-9f), bone));
            }
        return points;
    }

    /// <summary>Oś części od końca przy kości do drugiego, a przy drzewcu trzymanym w środku od gołego końca do roboczego.</summary>
    private static (Vector3 Center, Vector3 Axis, float Start, float Length, float Width, bool IsPole) FindLine(List<Point> points, SkeletonContent? skeleton)
    {
        var total = points.Sum(point => point.Weight);
        var center = points.Aggregate(Vector3.Zero, (sum, point) => sum + point.Center * point.Weight) / total;
        var axis = FindAxis(points, center);
        var main = points.GroupBy(point => point.Bone, point => point.Weight).MaxBy(bone => bone.Sum())!.Key;
        var (start, end) = (float.MaxValue, float.MinValue);
        foreach (var point in points)
        {
            var at = Vector3.Dot(point.Center, axis);
            (start, end) = (Math.Min(start, at), Math.Max(end, at));
        }
        var hold = skeleton is null ? start : Vector3.Dot(ExchangeAxes.Invert(skeleton.Bones[main].InverseBind).Translation, axis);
        var isPole = Math.Min(hold - start, end - hold) > Pole * (end - start);
        // Założenie: koniec roboczy jest szerszy od gołego. Gra nie zapisuje, który to koniec.
        if (isPole ? FindEnd(start) > FindEnd(end) : Math.Abs(hold - start) > Math.Abs(hold - end))
            (axis, start, end) = (-axis, -end, -start);
        return (center, axis, start, end - start, FindWidth(points), isPole);

        // Drzewce bywa wygięte, więc szerokość końca liczą krótkie plastry, każdy wokół swojego środka.
        float FindEnd(float tip)
        {
            var slice = Pole * (end - start) / 5;
            return points.GroupBy(point => (int)(Math.Abs(Vector3.Dot(point.Center, axis) - tip) / slice)).Where(points => points.Key < 5).Max(FindWidth);
        }

        float FindWidth(IEnumerable<Point> points)
        {
            Vector3[] across = [.. points.Select(point => point.Center - axis * Vector3.Dot(point.Center, axis))];
            var middle = across.Aggregate(Vector3.Zero, (sum, point) => sum + point) / across.Length;
            return 2 * MathF.Sqrt(across.Max(point => (point - middle).LengthSquared()));
        }
    }

    /// <summary>Kierunek, w którym część jest najdłuższa.</summary>
    private static Vector3 FindAxis(List<Point> points, Vector3 center)
    {
        var spread = new Matrix4x4();
        foreach (var point in points)
        {
            var (x, y, z) = ((point.Center - center).X, (point.Center - center).Y, (point.Center - center).Z);
            var weight = point.Weight;
            spread.M11 += x * x * weight;
            spread.M12 += x * y * weight;
            spread.M13 += x * z * weight;
            spread.M22 += y * y * weight;
            spread.M23 += y * z * weight;
            spread.M33 += z * z * weight;
        }
        (spread.M21, spread.M31, spread.M32) = (spread.M12, spread.M13, spread.M23);
        // Wielokrotne mnożenie zostawia tylko najsilniejszy kierunek. Start nie jest równoległy do żadnej osi.
        var axis = Vector3.Normalize(new(0.3f, 0.5f, 1));
        for (var step = 0; step < 64; step++)
        {
            var next = Vector3.TransformNormal(axis, spread);
            if (next.LengthSquared() < 1e-30f)
                return Vector3.UnitZ; // Część bez wielkości.
            axis = Vector3.Normalize(next);
        }
        return axis;
    }
}
