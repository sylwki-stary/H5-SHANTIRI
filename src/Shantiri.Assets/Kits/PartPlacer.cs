using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <param name="Center">Środek, wokół którego część się obraca, już po przesunięciu.</param>
internal sealed record PlacedPart(ReadyPart Part, Vector3 Center)
{
    /// <summary>Trójkąty ciała, których pod częścią nie ma.</summary>
    public IReadOnlySet<int> Hidden { get; init; } = new HashSet<int>();

    /// <summary>Kość i miejsce przy niej, za które trzyma się broń. Większa dłoń przesuwa taką część, ale jej nie powiększa. Null dla pozostałych części.</summary>
    public (int Bone, Vector3 Place)? Grip { get; init; }
}

/// <summary>
/// Ustawia własną część na modelu według <see cref="KitPlace"/>. To pomoc edytora, a nie zachowanie gry: gra dostaje gotową siatkę.
/// Wagi kości zostają, więc część rusza się z tą samą częścią ciała co przedtem.
/// </summary>
internal sealed class PartPlacer(BodySurface body)
{
    // Od wielkości ciała zależą wszystkie odległości. Długa broń w ręce się do niej nie liczy.
    private readonly float _size = body.Size;

    // Przy krawędzi cięcia część zostaje na miejscu, żeby nie zrobiła się szpara. Cała poprawka działa dopiero w tej odległości.
    public const float EdgeReach = 0.08f;

    // Dalej od ciała leży już coś, co ma odstawać, na przykład rondo kapelusza. Między połową tej odległości a całością docisk słabnie.
    private const float PullReach = 0.04f;

    // Wierzchołki bliżej siebie przesuwają się razem, dzięki czemu blacha zachowuje grubość.
    private const float PullArea = 0.02f;

    // Na koniec część jeszcze się spłaszcza, bo gruba odstaje także wtedy, gdy od spodu dotyka już ciała.
    private const float Flattening = 0.5f;

    // Zupełnie przylegające powierzchnie migotałyby na sobie, a w ruchu ciało by przez nie wystawało.
    private const float Gap = 0.004f;
    private const int PullSteps = 4, SnugSteps = 8, OutsideSteps = 4;

    // Udziały wierzchołków w miejscach, w których sprawdza się trójkąt: rogi, po dwa miejsca na bokach i środek.
    private static readonly Vector3[] Samples = [.. from a in Enumerable.Range(0, 4) from b in Enumerable.Range(0, 4 - a) select new Vector3(a, b, 3 - a - b) / 3];

    // Tyle miejsc części może się schować w ciele przy dosuwaniu. Bez tego zatrzymałoby je pierwsze pojedyncze.
    private const float SunkShare = 0.02f;

    /// <summary>Miejsce, wokół którego część się obraca.</summary>
    public static Vector3 FindCenter(ReadyPart part) => part.Pivot ?? FindMiddle(part);

    /// <summary>Środek siatek części.</summary>
    public static Vector3 FindMiddle(ReadyPart part)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var vertex in part.Meshes.SelectMany(mesh => mesh.Vertices))
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        return (min + max) / 2;
    }

    /// <param name="edge">Punkty krawędzi cięcia. Puste, gdy część żadnej nie ma.</param>
    public PlacedPart Place(ReadyPart part, KitPlace place, IReadOnlyList<Vector3> edge)
    {
        var center = FindCenter(part);
        if (place.IsOriginal)
            return new(part, center);
        var matrix = place.CreateMatrix(center);
        // Normalną obraca odwrotność przekształcenia, bo przy nierównej skali sama skala by ją przekrzywiła.
        var normals = Matrix4x4.Invert(matrix, out var inverse) ? Matrix4x4.Transpose(inverse with { M41 = 0, M42 = 0, M43 = 0 }) : Matrix4x4.Identity;
        var index = edge.Count == 0 ? null : new PointIndex(edge);
        ImportedPart[] meshes = [.. part.Meshes.Select(mesh => mesh with { Vertices = [.. mesh.Vertices.Select(vertex =>
        {
            var share = index is null ? 1 : Smooth(Vector3.Distance(vertex.Position, edge[index.FindNearest(vertex.Position)]) / (EdgeReach * _size));
            return vertex with
            {
                Position = Vector3.Lerp(vertex.Position, Vector3.Transform(vertex.Position, matrix), share),
                Normal = Normalize(Vector3.Lerp(vertex.Normal, Normalize(Vector3.TransformNormal(vertex.Normal, normals), vertex.Normal), share), vertex.Normal),
            };
        })] })];
        if (place.Pull > 0)
            meshes = Pull(meshes, Math.Min(place.Pull, 1), index, edge);
        return new(part with { Meshes = meshes }, center + place.Move);
    }

    /// <summary>
    /// Zbliża powierzchnię części do ciała. Każde miejsce przesuwa się o tyle, ile brakuje do ciała najbliższej warstwie w jego okolicy, więc
    /// zewnętrzna strona idzie za wewnętrzną. Na końcu grubość się zmniejsza.
    /// </summary>
    private ImportedPart[] Pull(ImportedPart[] meshes, float strength, PointIndex? edgeIndex, IReadOnlyList<Vector3> edge)
    {
        // Na szwach tekstury w jednym miejscu jest kilka wierzchołków, a mają iść razem.
        var numbers = new Dictionary<Vector3, int>();
        int[][] owners = [.. meshes.Select(mesh => mesh.Vertices.Select(vertex =>
        {
            if (!numbers.TryGetValue(vertex.Position, out var number))
                numbers.Add(vertex.Position, number = numbers.Count);
            return number;
        }).ToArray())];
        Vector3[] start = [.. numbers.Keys];
        var (area, gap) = (PullArea * _size, Gap * _size);
        var index = new PointIndex(start);
        var near = new (int Point, float Weight)[start.Length][];
        var (first, places) = (new float[start.Length], (Vector3[])start.Clone());
        Parallel.For(0, start.Length, point =>
        {
            near[point] = [.. index.Find(start[point], area).Select(other => (other, 1 - Smooth(Vector3.Distance(start[point], start[other]) / area * 0.9f)))];
            first[point] = body.Measure(start[point], out _);
        });
        var (distances, directions, moves) = (new float[start.Length], new Vector3[start.Length], new Vector3[start.Length]);
        for (var step = 0; step <= PullSteps; step++)
        {
            var flattening = step == PullSteps ? Flattening : 0;
            Parallel.For(0, start.Length, point => distances[point] = body.Measure(places[point], out directions[point]));
            Parallel.For(0, start.Length, point =>
            {
                // Pojedyncze wierzchołki schowane w ciele, na przykład koniec paska, nie zatrzymują reszty.
                var isSunk = near[point].Count(other => distances[other.Point] < 0) * 2 > near[point].Length;
                var layer = isSunk ? 0 : near[point].Where(other => distances[other.Point] >= 0).Select(other => distances[other.Point]).DefaultIfEmpty(0).Min();
                var missing = Math.Max(0, layer - gap) + Math.Max(0, distances[point] - layer - gap) * flattening;
                // Siła zależy od pierwszej odległości, żeby kolejne kroki nie wciągały ronda.
                var share = 1 - Smooth((near[point].Min(other => Math.Max(0, first[other.Point])) / (PullReach * _size) - 0.5f) * 2);
                var toward = near[point].Aggregate(Vector3.Zero, (sum, other) => sum + directions[other.Point] * other.Weight);
                moves[point] = -Normalize(toward, directions[point]) * missing * share;
            });
            for (var point = 0; point < start.Length; point++)
            {
                var (sum, weight) = (Vector3.Zero, 0f);
                foreach (var (other, share) in near[point])
                    (sum, weight) = (sum + moves[other] * share, weight + share);
                // Przy spłaszczaniu każda warstwa idzie o inną odległość, więc średnia by je zrównała.
                places[point] += flattening > 0 ? moves[point] : weight > 0 ? sum / weight : Vector3.Zero;
            }
        }
        KeepOutside(start, places, [.. meshes.SelectMany((mesh, i) => mesh.Indices.Select(index => owners[i][index]))], gap);
        Parallel.For(0, start.Length, point =>
        {
            var share = edgeIndex is null ? 1 : Smooth(Vector3.Distance(start[point], edge[edgeIndex.FindNearest(start[point])]) / (EdgeReach * _size));
            places[point] = Vector3.Lerp(start[point], places[point], strength * share);
        });
        var (before, after) = (FindNormals(start), FindNormals(places));
        return [.. meshes.Select((mesh, i) => mesh with { Vertices = [.. mesh.Vertices.Select((vertex, k) => (vertex, Point: owners[i][k])).Select(item => item.vertex with
        {
            Position = places[item.Point],
            Normal = Normalize(Vector3.TransformNormal(item.vertex.Normal, TurnBetween(before[item.Point], after[item.Point])), item.vertex.Normal),
        })] })];

        // Średnia ze ścian. Pokazuje tylko, o ile obróciła się powierzchnia, a ostre krawędzie zostają takie, jak w pliku.
        Vector3[] FindNormals(Vector3[] points)
        {
            var sums = new Vector3[points.Length];
            foreach (var (number, mesh) in meshes.Index())
                for (var i = 0; i < mesh.Indices.Length; i += 3)
                {
                    var (a, b, c) = (owners[number][mesh.Indices[i]], owners[number][mesh.Indices[i + 1]], owners[number][mesh.Indices[i + 2]]);
                    var normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                    (sums[a], sums[b], sums[c]) = (sums[a] + normal, sums[b] + normal, sums[c] + normal);
                }
            return [.. sums.Select(sum => Normalize(sum, Vector3.Zero))];
        }
    }

    /// <summary>
    /// Odsuwa część tam, gdzie po docisku ciało przez nią wystaje, a przedtem nie wystawało. Sprawdza także wnętrza trójkątów, bo ciało potrafi
    /// przebić duży trójkąt, chociaż jego wierzchołki leżą na wierzchu.
    /// </summary>
    private void KeepOutside(Vector3[] start, Vector3[] places, int[] corners, float gap)
    {
        (int Triangle, Vector3 Share)[] samples = [.. Enumerable.Range(0, corners.Length / 3).SelectMany(triangle => Samples.Select(share => (triangle, share)))];
        // Spodnia warstwa, która od początku dotykała ciała, jest i tak zakryta. Odsunięta przebiłaby wierzchnią.
        var distances = new float[samples.Length];
        Parallel.For(0, samples.Length, i => distances[i] = body.Measure(Find(start, samples[i]), out _));
        samples = [.. samples.Where((_, i) => distances[i] > gap)];
        var pushes = new Vector3[samples.Length];
        for (var step = 0; step < OutsideSteps; step++)
        {
            Parallel.For(0, samples.Length, i => pushes[i] = body.Measure(Find(places, samples[i]), out var direction) is var distance && distance < gap
                ? direction * (gap - distance) : Vector3.Zero);
            var longest = new Vector3[places.Length];
            for (var i = 0; i < samples.Length; i++)
                for (var corner = 0; corner < 3; corner++)
                    if (samples[i].Share[corner] > 0 && corners[samples[i].Triangle * 3 + corner] is var point && pushes[i].LengthSquared() > longest[point].LengthSquared())
                        longest[point] = pushes[i];
            for (var point = 0; point < places.Length; point++)
                places[point] += longest[point];
        }

        Vector3 Find(Vector3[] points, (int Triangle, Vector3 Share) sample) => points[corners[sample.Triangle * 3]] * sample.Share.X
            + points[corners[sample.Triangle * 3 + 1]] * sample.Share.Y + points[corners[sample.Triangle * 3 + 2]] * sample.Share.Z;
    }

    /// <summary>Gęsta siatka ma setki tysięcy punktów, a do oceny miejsca wystarcza ich tyle, rozłożonych równo.</summary>
    private const int MostSamples = 3000, MostSnugSamples = 20_000;

    private static Vector3[] Thin(Vector3[] points, int most) => points.Length <= most ? points : [.. Enumerable.Range(0, most).Select(i => points[(int)((long)i * points.Length / most)])];

    /// <summary>Jaka część wierzchołków jest schowana w ciele, od 0 do 1.</summary>
    public float FindSunk(ReadyPart part)
    {
        Vector3[] points = Thin([.. part.Meshes.SelectMany(mesh => mesh.Vertices).Select(vertex => vertex.Position)], MostSamples);
        return points.Length == 0 ? 0 : (float)points.Count(point => body.Measure(point, out _) < 0) / points.Length;
    }

    /// <summary>
    /// Przenosi część w inne miejsce ciała. Zostaje po tej samej stronie, na przykład z tyłu, i dotyka powierzchni. Część, która ciało otacza,
    /// na przykład karwasz, otoczy nowe miejsce.
    /// </summary>
    public KitPlace MoveTo(ReadyPart part, KitPlace place, Vector3 target)
    {
        var center = FindCenter(part) + place.Move;
        var points = Thin([.. Place(part, place with { Pull = 0 }, []).Part.Meshes.SelectMany(mesh => mesh.Vertices).Select(vertex => vertex.Position)], MostSamples);
        var move = target - center;
        if (body.Measure(center, out var side) < 0)
        {
            // Naramiennik obejmuje ramię, ale nie obejmie klatki piersiowej, tylko się w niej schowa. Wtedy trafia na najbliższą powierzchnię.
            // Porównuje się z miejscem z pliku, bo teraz część może już być schowana.
            if (CountSunk(move) <= CountSunk(-place.Move) + points.Length * LostShare)
                return place.WithMove(place.Move + move);
            body.Measure(target, out side);
        }
        var radius = points.Max(point => Vector3.Distance(point, center));
        // Kapelusz przy biodrze nie może leżeć na wierzchu, bo nad biodrem jest tułów. Szuka wtedy wolnej strony, najpierw z przodu.
        Vector3[] sides = [side, Vector3.Normalize(new Vector3(side.X, side.Y, 0) - Vector3.UnitY * 1e-3f), -Vector3.UnitY, Vector3.UnitY];
        var (way, depth) = sides.Select(way => (Way: way, Depth: FindWayOut(target, way, radius))).FirstOrDefault(way => way.Depth is not null, (-Vector3.UnitY, radius));
        return Snug(part, place.WithMove(place.Move + move + way * (depth!.Value + radius + PullReach * _size)));

        int CountSunk(Vector3 by) => points.Count(point => body.Measure(point + by, out _) < 0);
    }

    /// <summary>Jak daleko w tę stronę kończy się ciało. Null, gdy zaraz za wyjściem zaczyna się znowu albo końca nie ma blisko.</summary>
    private float? FindWayOut(Vector3 from, Vector3 way, float free)
    {
        var (step, exit) = (PullReach * _size / 4, (float?)null);
        for (var along = 0f; along < (exit ?? LongestWay * _size) + (exit is null ? 0 : 2 * free); along += step)
            if (body.Measure(from + way * along, out _) < 0)
            {
                if (exit is not null)
                    return null;
            }
            else
                exit ??= along;
        return exit;
    }

    /// <summary>Kość leży najwyżej tak głęboko w ciele, licząc w wysokościach modelu.</summary>
    private const float LongestWay = 0.25f;

    /// <summary>Gdy po przeniesieniu o tyle większy udział części chowa się w ciele, część go nie otoczy.</summary>
    private const float LostShare = 0.15f;

    /// <summary>Przesuwa całą część w stronę ciała, aż się go dotknie. Kształtu, obrotu i wielkości nie zmienia.</summary>
    public KitPlace Snug(ReadyPart part, KitPlace place)
    {
        // Także środki trójkątów i ich boków, bo przez duży trójkąt ciało wystaje, chociaż żaden wierzchołek się w nim nie schował.
        var points = Thin([.. Place(part, place with { Pull = 0 }, []).Part.Meshes.SelectMany(mesh => mesh.Indices.Select(index => mesh.Vertices[index].Position).Chunk(3))
            .SelectMany(corners => corners.Concat([(corners[0] + corners[1] + corners[2]) / 3, (corners[0] + corners[1]) / 2, (corners[1] + corners[2]) / 2, (corners[2] + corners[0]) / 2])).Distinct()], MostSnugSamples);
        var (distances, directions, move) = (new float[points.Length], new Vector3[points.Length], Vector3.Zero);
        Measure(move);
        // Co było w ciele od początku, na przykład koniec paska, zostaje w nim i nie wpływa na wynik.
        points = [.. points.Where((_, point) => distances[point] >= 0)];
        if (points.Length == 0)
            return place;
        (distances, directions) = (new float[points.Length], new Vector3[points.Length]);
        Measure(move);
        for (var step = 0; step < SnugSteps; step++)
        {
            // Liczy się strona zwrócona do ciała. Część, która leży daleko, zaczyna od swoich najbliższych miejsc.
            var limit = Math.Max(0, distances.Min()) + PullReach * _size;
            var wanted = FindMove(limit);
            if (wanted.Length() < 1e-4f * _size)
                break;
            var (from, share) = (move, 1f);
            for (; share > 0.02f; share /= 2)
                if (Measure(from + wanted * share) <= points.Length * SunkShare)
                    break;
            if (share <= 0.02f)
                break;
            move = from + wanted * share;
        }
        return place.WithMove(place.Move + move);

        int Measure(Vector3 by)
        {
            Parallel.For(0, points.Length, point => distances[point] = body.Measure(points[point] + by, out directions[point]));
            return distances.Count(distance => distance < 0);
        }

        // Najmniejsze kwadraty: jedno przesunięcie, po którym wszystkie bliskie miejsca są najbliżej ciała.
        Vector3 FindMove(float limit)
        {
            var (sum, right) = (Matrix4x4.Identity * 0, Vector3.Zero);
            var count = 0;
            for (var i = 0; i < points.Length; i++)
            {
                if (distances[i] > limit)
                    continue;
                var (n, missing) = (directions[i], Gap * _size - distances[i]);
                sum.M11 += n.X * n.X;
                sum.M12 += n.X * n.Y;
                sum.M13 += n.X * n.Z;
                sum.M22 += n.Y * n.Y;
                sum.M23 += n.Y * n.Z;
                sum.M33 += n.Z * n.Z;
                right += n * missing;
                count++;
            }
            // Mały dodatek na przekątnej nie pozwala uciec w bok tam, gdzie ciało jest płaskie.
            var steady = count * 0.05f + 1e-6f;
            (sum.M11, sum.M22, sum.M33, sum.M44) = (sum.M11 + steady, sum.M22 + steady, sum.M33 + steady, 1);
            (sum.M21, sum.M31, sum.M32) = (sum.M12, sum.M13, sum.M23);
            return Matrix4x4.Invert(sum, out var inverse) ? Vector3.TransformNormal(right, inverse) : Vector3.Zero;
        }
    }

    private static Matrix4x4 TurnBetween(Vector3 from, Vector3 to)
    {
        var axis = Vector3.Cross(from, to);
        return axis.LengthSquared() < 1e-12f ? Matrix4x4.Identity : Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Atan2(axis.Length(), Vector3.Dot(from, to)));
    }

    private static Vector3 Normalize(Vector3 value, Vector3 other) => value.LengthSquared() > 1e-16f ? Vector3.Normalize(value) : other;

    private static float Smooth(float value) => Math.Clamp(value, 0, 1) is var x ? x * x * (3 - 2 * x) : 0;
}
