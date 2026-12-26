using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Dopasowuje do jednostki rzecz z pliku, której nie porusza żadna z jej kości, na przykład miecz z internetu. Taki plik ma dowolną wielkość i dowolne
/// miejsce, więc broń i tarcza stają tam, gdzie te z gry, a reszta trafia na kość, do której pasuje jej rodzaj. To tylko początek: część można potem
/// przesunąć, obrócić i powiększyć jak każdą inną.
/// </summary>
// To pomoc edytora, a nie zachowanie gry.
internal sealed class LooseFitter(ExchangeSource source, KitMesh mesh, PartPlacer placer, PartRig rig, Matrix4x4[] standing, float height)
{
    /// <summary>Wysokość człowieka w metrach. Pliki glTF są w metrach.</summary>
    private const float ManHeight = 1.75f;

    /// <summary>Rzecz o takiej wielkości względem typowej zostaje, jaka jest.</summary>
    private const float LeastSize = 0.45f, MostSize = 1.4f;

    /// <summary>Uchwyt jako część długości broni, gdy plik go nie pokazuje: krótszej i długiej, na przykład włóczni. Koniec to ćwierć jej długości.</summary>
    private const float EndShare = 0.25f, ShortGrip = 0.1f, LongGrip = 0.35f, LongWeapon = 0.65f;

    /// <summary>Broń, która jest najszersza przy uchwycie, a nie na końcu, którym się uderza. Szeroki jest jelec.</summary>
    private static readonly string[] BladeWords = ["sword", "miecz", "dagger", "sztylet", "knife", "nóż", "noz", "saber", "sabre", "szabla", "rapier", "katana"];

    /// <summary>Rzeczy, które ciało otaczają. Gdy są za ciasne, trochę rosną.</summary>
    private static readonly string[] Around = [LibraryKind.Torso, LibraryKind.Belt, LibraryKind.Legs, LibraryKind.Arms, LibraryKind.Shoulders];

    private static readonly float[] Growth = [1, 1.15f, 1.3f, 1.5f];

    /// <summary>Tyle rzeczy, która otacza ciało, może być w nim schowane.</summary>
    private const float MostSunk = 0.35f;

    // Typowa wielkość jako część wysokości jednostki i kości, do których taka rzecz pasuje, od najlepszej.
    private static readonly Dictionary<string, (float Size, string[] Bones)> Places = new()
    {
        [LibraryKind.Model] = (0.5f, ["spine", "chest"]),
        [LibraryKind.Head] = (0.2f, ["head", "neck"]),
        [LibraryKind.Headwear] = (0.2f, ["head", "neck"]),
        [LibraryKind.Torso] = (0.35f, ["chest", "spine"]),
        [LibraryKind.Arms] = (0.25f, ["forearm", "arm"]),
        [LibraryKind.Legs] = (0.45f, ["thig", "leg"]),
        [LibraryKind.Weapon] = (0.65f, ["hand", "palm", "wrist", "forearm"]),
        [LibraryKind.Shield] = (0.4f, ["forearm", "hand", "wrist"]),
        [LibraryKind.Shoulders] = (0.18f, ["clavic", "shoulder", "arm"]),
        [LibraryKind.Back] = (0.4f, ["spine", "chest"]),
        [LibraryKind.Belt] = (0.15f, ["pelvis", "hip", "spine"]),
        [LibraryKind.Ornament] = (0.1f, ["chest", "spine"]),
        [LibraryKind.Other] = (0.2f, ["spine", "chest"]),
    };

    /// <param name="part">Część w układzie gry, tak jak stoi w pliku.</param>
    /// <param name="slot">Miejsce, które zajmie, albo null, gdy będzie dodatkiem.</param>
    public ReadyPart Fit(ReadyPart part, string name, string kind, ModelKit kit, out string? slot)
    {
        slot = null;
        if (kind is LibraryKind.Weapon or LibraryKind.Shield && FindHeld(kit, isShield: kind == LibraryKind.Shield) is { } held)
        {
            slot = held.Slot.Id;
            return Bind(Move(part, kind == LibraryKind.Shield ? Cover(part, held.Points) : Hold(part, name, held.Points, held.Bone)), held.Bone);
        }
        var (typical, words) = Places.GetValueOrDefault(kind, Places[LibraryKind.Other]);
        var points = GetPoints(part);
        var (min, max) = FindBox(points);
        part = Move(part, Matrix4x4.CreateTranslation(-(min + max) / 2) * Matrix4x4.CreateScale(FindScale(Largest(max - min), typical * height)));
        if (FindBone(words, isLeft: kind == LibraryKind.Shield) is not { } bone)
            return part;
        var target = rig.FindPlace(bone);
        if (kind is LibraryKind.Headwear or LibraryKind.Head && FindTop(bone) is { } top)
            // Kapelusz wchodzi na głowę od góry, a głowa staje na miejscu dotychczasowej.
            return Bind(Move(part, Matrix4x4.CreateTranslation(target with { Z = kind == LibraryKind.Head ? target.Z : (target.Z + top) / 2 + FindSize(part).Z / 4 })), bone);
        if (Around.Contains(kind))
            foreach (var scale in Growth)
                if (Move(part, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(target)) is var around && placer.FindSunk(around) <= MostSunk)
                    return Bind(around, bone);
        // Reszta leży na powierzchni ciała, od tej strony, od której zwykle się ją nosi.
        var outside = new Vector3(Math.Sign(target.X), 0, 0);
        var side = kind switch
        {
            LibraryKind.Back => Vector3.UnitY,
            LibraryKind.Shoulders or LibraryKind.Shield or LibraryKind.Arms when outside != Vector3.Zero => kind == LibraryKind.Shoulders ? Vector3.Normalize(outside + Vector3.UnitZ) : outside,
            _ => -Vector3.UnitY,
        };
        part = Move(part, Matrix4x4.CreateTranslation(target + side * height));
        return Bind(Move(part, placer.MoveTo(part, KitPlace.Original, target).CreateMatrix(PartPlacer.FindCenter(part))), bone);
    }

    /// <summary>Miejsce, w którym jednostka trzyma broń albo tarczę, razem z kością i punktami tej rzeczy.</summary>
    private (KitSlot Slot, string Bone, Vector3[] Points)? FindHeld(ModelKit kit, bool isShield)
    {
        foreach (var (number, slot) in kit.Slots.Index().Where(slot => slot.Item.IsWhole))
        {
            int[] triangles = [.. Enumerable.Range(0, mesh.Count).Where(triangle => kit.Cut[triangle] == number)];
            if (triangles.SelectMany(mesh.GetWeights).GroupBy(weight => weight.Bone, weight => weight.Weight).MaxBy(bone => bone.Sum()) is not { } main)
                continue;
            var name = source.Skeleton!.Bones[main.Key].Name;
            if (BoneNames.IsWeapon(name) && name.Contains("shield", StringComparison.OrdinalIgnoreCase) == isShield && !name.Contains("arrow", StringComparison.OrdinalIgnoreCase))
                return (slot, name, [.. triangles.SelectMany(triangle => mesh.Corners.Skip(triangle * 3).Take(3)).Distinct().Select(corner => mesh.Places[corner])]);
        }
        return null;
    }

    /// <summary>Broń w tej samej ręce, tak samo skierowana jak ta z gry.</summary>
    private Matrix4x4 Hold(ReadyPart part, string name, Vector3[] old, string bone)
    {
        var (own, known) = (Frame.Find(GetPoints(part)), Frame.Find(old));
        var size = Largest(own.Size);
        var scale = FindScale(size, Largest(known.Size));
        // Początek układu leży zwykle na uchwycie, a przy broni z gry jest tam dłoń. Dłuższa strona to ta, którą się uderza.
        var (grip, oldGrip) = (FindGrip(own, Vector3.Zero), FindGrip(known, FindHand(known, bone)));
        var ownEnd = FindEnd(own, GetPoints(part), grip, BladeWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)));
        var oldEnd = FindEnd(known, old, oldGrip, bone.Contains("sword", StringComparison.OrdinalIgnoreCase));
        // Początek na samym końcu albo pośrodku nie jest uchwytem.
        var usual = size * scale < LongWeapon * height ? ShortGrip : LongGrip;
        var share = ownEnd > 0 ? grip : 1 - grip;
        share = IsEven(grip) || share < usual ? usual : share;
        grip = ownEnd > 0 ? share : 1 - share;
        var turn = FindTurn(own, known, ownEnd * oldEnd);
        return Matrix4x4.CreateTranslation(-own.GetPoint(grip)) * Matrix4x4.CreateScale(scale) * turn * Matrix4x4.CreateTranslation(known.GetPoint(oldGrip));
    }

    /// <summary>Tarcza środkiem na środku tej z gry.</summary>
    private Matrix4x4 Cover(ReadyPart part, Vector3[] old)
    {
        var (own, known) = (Frame.Find(GetPoints(part)), Frame.Find(old));
        return Matrix4x4.CreateTranslation(-own.Center) * Matrix4x4.CreateScale(FindScale(Largest(own.Size), Largest(known.Size))) * FindTurn(own, known, 0) * Matrix4x4.CreateTranslation(known.Center);
    }

    /// <summary>Gdzie na długości rzeczy, od 0 do 1, jest uchwyt.</summary>
    private static float FindGrip(Frame frame, Vector3 place) => Math.Clamp(Vector3.Dot(place - frame.Center, frame.X) / Math.Max(frame.Size.X, 1e-6f) + 0.5f, 0, 1);

    /// <summary>Uchwyt tak blisko środka nic nie mówi o tym, gdzie jest początek.</summary>
    private static bool IsEven(float grip) => Math.Abs(grip - 0.5f) < 0.15f;

    /// <summary>Gdzie na broni z gry jest dłoń. Broń ma często własną kość obok ciała, więc liczy się postawa, a nie poza, w której zapisano siatkę.</summary>
    private Vector3 FindHand(Frame weapon, string bone)
    {
        var bones = source.Skeleton!.Bones;
        var number = bones.Index().First(item => item.Item.Name == bone).Index;
        var back = number < standing.Length ? ExchangeAxes.Invert(standing[number]) : Matrix4x4.Identity;
        var hands = bones.Index().Where(item => item.Item.Name.Contains("hand", StringComparison.OrdinalIgnoreCase) && !BoneNames.IsWeapon(item.Item.Name)).Select(item =>
            Vector3.Transform(Vector3.Transform(rig.FindPlace(item.Item.Name), item.Index < standing.Length ? standing[item.Index] : Matrix4x4.Identity), back))
            .Select(hand => (Place: hand, Distance: Vector3.Distance(hand, weapon.GetPoint(FindGrip(weapon, hand))))).OrderBy(hand => hand.Distance).ToArray();
        // Drzewce trzyma się oburącz, a miecz i łuk jedną ręką.
        return hands.Length == 0 ? weapon.Center : hands.Where(hand => hand.Distance <= Math.Max(hands[0].Distance * 1.5f, 0.1f * height)).Aggregate((Sum: Vector3.Zero, Count: 0), (sum, hand) => (sum.Sum + hand.Place, sum.Count + 1), sum => sum.Sum / sum.Count);
    }

    /// <summary>W którą stronę osi jest koniec, którym się uderza: 1 albo -1. Zwykle to ten dalej od uchwytu, a przy uchwycie pośrodku ten ostry albo szerszy.</summary>
    /// <param name="isBlade">Broń ma jelec, więc szerszy jest ten bliżej uchwytu.</param>
    private static int FindEnd(Frame frame, Vector3[] points, float grip, bool isBlade)
    {
        if (!IsEven(grip))
            return grip <= 0.5f ? 1 : -1;
        // Ostrze i grot kończą się w jednym punkcie, a głowica i koniec drzewca nie.
        var (first, second) = (GetWidth(1, EndShare), GetWidth(-1, EndShare));
        var (isFirst, isSecond) = (GetWidth(1, 0.03f) < 0.35f * first, GetWidth(-1, 0.03f) < 0.35f * second);
        return (isFirst != isSecond ? isFirst : first >= second == !isBlade) ? 1 : -1;

        float GetWidth(int side, float share)
        {
            Vector3[] last = [.. points.Select(point => point - frame.Center).Where(point => Vector3.Dot(point, frame.X) * side >= (0.499f - share) * frame.Size.X).Select(point => point - frame.X * Vector3.Dot(point, frame.X))];
            var middle = last.Aggregate(Vector3.Zero, (sum, point) => sum + point) / last.Length;
            return last.Max(point => Vector3.Distance(point, middle));
        }
    }

    /// <summary>Obrót, który nakłada na siebie osie obu rzeczy. Z kilku możliwych bierze ten, przy którym rzecz obraca się najmniej.</summary>
    /// <param name="way">1 albo -1, gdy najdłuższa oś ma iść w tę samą albo w przeciwną stronę. Zero oznacza, że to wszystko jedno.</param>
    private static Matrix4x4 FindTurn(Frame from, Frame to, int way)
    {
        var turns = from x in new[] { 1, -1 } where way == 0 || x == way from y in new[] { 1, -1 } select (X: x, Y: y);
        return turns.Select(turn => Matrix4x4.Transpose(from.Rotation) * Matrix4x4.CreateScale(turn.X, turn.Y, turn.X * turn.Y) * to.Rotation).MaxBy(turn => turn.M11 + turn.M22 + turn.M33);
    }

    /// <summary>Kość, na którą trafia rzecz, albo null, gdy szkielet nie ma żadnej z tych nazw.</summary>
    private string? FindBone(string[] words, bool isLeft)
    {
        string[] names = [.. source.Skeleton?.Bones.Select(bone => bone.Name).Where(name => !BoneNames.IsWeapon(name)) ?? []];
        return words.SelectMany(word => names.Where(name => name.Contains(word, StringComparison.OrdinalIgnoreCase)).OrderBy(name => BoneSides.IsLeft(name, names) == !isLeft)).FirstOrDefault()
            ?? names.FirstOrDefault();
    }

    /// <summary>Najwyższe miejsce, którym ta kość rusza najmocniej.</summary>
    private float? FindTop(string bone)
    {
        var number = source.Skeleton!.Bones.Index().First(item => item.Item.Name == bone).Index;
        float[] heights = [.. Enumerable.Range(0, mesh.Count).Where(triangle => mesh.GetWeights(triangle).GroupBy(weight => weight.Bone, weight => weight.Weight).MaxBy(group => group.Sum())?.Key == number)
            .Select(triangle => mesh.GetCenter(triangle).Z)];
        return heights.Length == 0 ? null : heights.Max();
    }

    /// <summary>Skala dla rzeczy tej wielkości. Zostaje jej własna, potem próbuje się metrów, a na końcu wielkość typowa.</summary>
    private float FindScale(float size, float typical)
    {
        if (size <= 0)
            return 1;
        float[] scales = [1, height / ManHeight];
        return scales.FirstOrDefault(scale => size * scale >= LeastSize * typical && size * scale <= MostSize * typical, typical / size);
    }

    private ReadyPart Bind(ReadyPart part, string bone) => rig.Bind(part, new(KitMotionKind.Bone, bone));

    private static ReadyPart Move(ReadyPart part, Matrix4x4 move) => part with
    {
        Meshes = [.. part.Meshes.Select(item => item with
        {
            Vertices = [.. item.Vertices.Select(vertex => vertex with { Position = Vector3.Transform(vertex.Position, move), Normal = Vector3.Normalize(Vector3.TransformNormal(vertex.Normal, move)) })],
        })],
    };

    private static Vector3[] GetPoints(ReadyPart part) => [.. part.Meshes.SelectMany(item => item.Vertices).Select(vertex => vertex.Position)];

    private static Vector3 FindSize(ReadyPart part) => FindBox(GetPoints(part)) is var (min, max) ? max - min : default;

    private static (Vector3 Min, Vector3 Max) FindBox(Vector3[] points) => (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));

    private static float Largest(Vector3 size) => Math.Max(size.X, Math.Max(size.Y, size.Z));

    /// <summary>Własne osie rzeczy, od tej, wzdłuż której jest najdłuższa.</summary>
    private sealed record Frame(Vector3 Center, Vector3 X, Vector3 Y, Vector3 Z, Vector3 Size)
    {
        /// <summary>Zamienia osie układu na osie rzeczy.</summary>
        public Matrix4x4 Rotation => new(X.X, X.Y, X.Z, 0, Y.X, Y.Y, Y.Z, 0, Z.X, Z.Y, Z.Z, 0, 0, 0, 0, 1);

        /// <param name="share">Miejsce na najdłuższej osi, od 0 do 1.</param>
        public Vector3 GetPoint(float share) => Center + X * ((share - 0.5f) * Size.X);

        public static Frame Find(Vector3[] points)
        {
            var middle = points.Aggregate(Vector3.Zero, (sum, point) => sum + point) / points.Length;
            var spread = new double[3, 3];
            foreach (var point in points)
                for (var row = 0; row < 3; row++)
                    for (var column = 0; column < 3; column++)
                        spread[row, column] += (double)(point - middle)[row] * (point - middle)[column];
            var axes = FindAxes(spread).Select(axis => (Axis: axis, Min: points.Min(point => Vector3.Dot(point, axis)), Max: points.Max(point => Vector3.Dot(point, axis)))).OrderByDescending(axis => axis.Max - axis.Min).ToArray();
            var center = axes.Aggregate(Vector3.Zero, (sum, axis) => sum + axis.Axis * ((axis.Min + axis.Max) / 2));
            // Trzecia oś z iloczynu, żeby układ zawsze był prawoskrętny, a obrót nie robił odbicia.
            var third = Vector3.Cross(axes[0].Axis, axes[1].Axis);
            return new(center, axes[0].Axis, axes[1].Axis, third, new(axes[0].Max - axes[0].Min, axes[1].Max - axes[1].Min, axes[2].Max - axes[2].Min));
        }

        /// <summary>Kierunki, w których punkty są rozrzucone najbardziej i najmniej. Metoda Jacobiego dla macierzy symetrycznej.</summary>
        private static Vector3[] FindAxes(double[,] matrix)
        {
            var axes = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (var step = 0; step < 24; step++)
                foreach (var (p, q) in new[] { (0, 1), (0, 2), (1, 2) })
                {
                    if (Math.Abs(matrix[p, q]) <= 1e-12 * (Math.Abs(matrix[p, p]) + Math.Abs(matrix[q, q])))
                        continue;
                    var angle = 0.5 * Math.Atan2(2 * matrix[p, q], matrix[q, q] - matrix[p, p]);
                    var (sin, cos) = Math.SinCos(angle);
                    for (var i = 0; i < 3; i++)
                        (matrix[i, p], matrix[i, q]) = (cos * matrix[i, p] - sin * matrix[i, q], sin * matrix[i, p] + cos * matrix[i, q]);
                    for (var i = 0; i < 3; i++)
                        (matrix[p, i], matrix[q, i]) = (cos * matrix[p, i] - sin * matrix[q, i], sin * matrix[p, i] + cos * matrix[q, i]);
                    for (var i = 0; i < 3; i++)
                        (axes[i, p], axes[i, q]) = (cos * axes[i, p] - sin * axes[i, q], sin * axes[i, p] + cos * axes[i, q]);
                }
            return [.. Enumerable.Range(0, 3).Select(column => Vector3.Normalize(new((float)axes[0, column], (float)axes[1, column], (float)axes[2, column])))];
        }
    }
}
