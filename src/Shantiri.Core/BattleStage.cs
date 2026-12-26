using System.Numerics;

namespace Shantiri.Core;

public enum BattleSide
{
    /// <summary>Atakujący, po lewej stronie pola.</summary>
    Left,
    Right,
}

/// <summary>Jednostka w jednej chwili bitwy.</summary>
/// <param name="Place">Miejsce i obrót modelu.</param>
/// <param name="Move">Ruch, który teraz gra, albo null, gdy jednostka go nie ma.</param>
/// <param name="Time">Czas klipu w sekundach.</param>
/// <param name="Passed">Czas klipu z wcześniejszych powtórzeń.</param>
public sealed record BattleActor(BattleUnit Unit, Matrix4x4 Place, AnimationContent? Move, float Time, float Passed)
{
    /// <summary>Poprzedni ruch, który jeszcze przechodzi w obecny, albo null.</summary>
    public AnimationContent? Last { get; init; }
    public float LastTime { get; init; }

    /// <summary>Udział obecnego ruchu, od 0 do 1.</summary>
    public float Weight { get; init; } = 1;
}

/// <summary>Ruch, który właśnie się zaczął.</summary>
/// <param name="Elapsed">Ile sekund temu.</param>
public sealed record BattleCue(BattleSide Side, string Name, AnimationContent Move, float Elapsed);

/// <summary>To, na co wskazuje mysz.</summary>
/// <param name="Side">Żywa jednostka albo null, gdy to puste pole.</param>
/// <param name="Point">Punkt na polu, a przy jednostce miejsce, w którym mysz jej dotyka.</param>
public sealed record BattlePointer(BattleSide? Side, Vector2 Point);

/// <summary>
/// Dwie jednostki na polu bitwy. Rozkaz układa plan ruchów na osi czasu, tak jak robi to gra, a potem wystarczy przesuwać czas. Nie ma tu tur ani
/// obrażeń: o tym, kto ginie, decyduje ten, kto wydaje rozkaz.
/// </summary>
// H5-Render: docs/pseudocode/combat-scene.md §4 i docs/pseudocode/combat-scene-code.md §1 i §2 (plan ruchów), docs/pseudocode/combat-strike.md §1-3 (kolejność ciosów)
public sealed class BattleStage
{
    private readonly Fighter[] _fighters;
    private readonly Random _random;
    private double _now;
    private int _end;

    /// <param name="random">Losuje cios i drobne ruchy.</param>
    public BattleStage(BattleUnit left, BattleTile leftTile, BattleUnit right, BattleTile rightTile, Random random)
    {
        _random = random;
        // Kierunek armii. H5-Render: docs/pseudocode/small-combat-code.md, VA 004DDF60
        _fighters = [new(left, leftTile, MathF.PI / 2, random), new(right, rightTile, -MathF.PI / 2, random)];
    }

    /// <summary>Czas w sekundach.</summary>
    public float Time => (float)(_now / 1000);

    /// <summary>Trwa ostatni rozkaz. Następny musi poczekać.</summary>
    public bool IsBusy => _now < _end;

    /// <summary>Która jednostka gra ruch śmierci albo po nim leży.</summary>
    public bool IsDead(BattleSide side) => Get(side).IsDead;
    public BattleTile GetTile(BattleSide side) => Get(side).Tile;
    public BattleUnit GetUnit(BattleSide side) => Get(side).Unit;

    public static BattleSide Opposite(BattleSide side) => side == BattleSide.Left ? BattleSide.Right : BattleSide.Left;

    /// <summary>Dokąd jednostka dojdzie w jednej turze. Ciało zabitego nikomu nie przeszkadza.</summary>
    public BattleReach FindReach(BattleSide side)
    {
        var (own, other) = (Get(side), Get(Opposite(side)));
        return BattleReach.Find(own.Tile, own.Unit.Size, own.Unit.Speed, own.Unit.Flies, other.IsDead ? null : (other.Tile, other.Unit.Size));
    }

    /// <summary>Miejsce, z którego jednostka uderzy, gdy mysz wskazuje przeciwnika z tej strony. Null, gdy nie dosięgnie go z żadnego.</summary>
    /// <param name="point">Punkt na polu, który wskazuje mysz.</param>
    // H5-Render: docs/pseudocode/combat-screen-code.md, VA 00547E50
    public BattleTile? FindStrikeTile(BattleSide side, Vector2 point)
    {
        var (own, other) = (Get(side), Get(Opposite(side)));
        var ring = BattleField.GetRing(other.Tile, other.Unit.Size, own.Unit.Size);
        var wanted = BattleField.FindSector(point - other.Center, ring.Count);
        var reach = FindReach(side);
        return Enumerable.Range(0, ring.Count).Where(i => reach.Contains(ring[i])).OrderBy(i => Math.Min(Math.Abs(wanted - i), ring.Count - Math.Abs(wanted - i)))
            .Select(i => (BattleTile?)ring[i]).FirstOrDefault();
    }

    /// <summary>Gra wskazuje jednostkę po pudełku wokół jej modelu, a gdy mysz je mija, po polu, na którym jednostka stoi.</summary>
    /// <returns>Null, gdy mysz jest nad horyzontem.</returns>
    // H5-Render: docs/pseudocode/combat-screen-code.md, VA 00544230 i 0054DCD0; docs/pseudocode/combat-units-functions.md, VA 00A70650
    public BattlePointer? Point(SceneRay ray)
    {
        if (ray.Direction.Z >= 0)
            return null;
        var ground = ray.GetPoint(-ray.Start.Z / ray.Direction.Z);
        var tile = BattleField.FindTile(new(ground.X, ground.Y));
        var alive = Enum.GetValues<BattleSide>().Where(side => !Get(side).IsDead).ToArray();
        foreach (var (side, distance) in alive.Select(side => (side, Get(side).FindDistance(ray, _now))).OrderBy(found => found.Item2))
            if (distance is { } known && ray.GetPoint(known) is var hit)
                return new(side, new(hit.X, hit.Y));
        return new(alive.Where(side => BattleField.GetCells(Get(side).Tile, Get(side).Unit.Size).Contains(tile)).Select(side => (BattleSide?)side).FirstOrDefault(), new(ground.X, ground.Y));
    }

    /// <summary>Stawia jednostkę od razu w innym miejscu. Fałsz, gdy stoi tam druga.</summary>
    public bool Put(BattleSide side, BattleTile tile)
    {
        var (own, other) = (Get(side), Get(Opposite(side)));
        tile = BattleField.Clamp(tile, own.Unit.Size);
        if (IsBusy || !other.IsDead && BattleField.Overlap(tile, own.Unit.Size, other.Tile, other.Unit.Size))
            return false;
        own.Reset(Now, tile);
        return true;
    }

    /// <summary>Podnosi zabitego i ustawia obie jednostki w stronę przeciwnika, na polach, na których teraz stoją.</summary>
    public void Revive()
    {
        foreach (var fighter in _fighters)
            fighter.Reset(Now, fighter.Tile);
        _end = Now;
    }

    /// <summary>Jednostka idzie na to pole. Po dojściu wraca twarzą w stronę wroga. Fałsz, gdy nie może tam dojść.</summary>
    public bool March(BattleSide side, BattleTile tile)
    {
        var own = Get(side);
        if (!CanAct(side) || tile == own.Tile || FindReach(side) is var reach && !reach.Contains(tile))
            return false;
        var time = Move(side, Now, reach.GetPath(tile), null);
        own.FaceHome(time);
        Close();
        return true;
    }

    /// <summary>Jednostka podchodzi na to pole i uderza, a przeciwnik oddaje.</summary>
    /// <param name="tile">Pole obok przeciwnika, na przykład z <see cref="FindStrikeTile"/>. Może to być to, na którym jednostka stoi.</param>
    /// <param name="strike">Nazwa ciosu albo null, gdy ma go wylosować gra.</param>
    /// <param name="kills">Cios zabija.</param>
    /// <param name="retaliates">Przeciwnik oddaje, o ile przeżyje.</param>
    // H5-Render: docs/pseudocode/combat-strike.md §1, VA 00A65260 (przebieg), §2, VA 00A64E90 (wymiana) i §3, VA 00A673C0 (chwile trafień)
    // Założenie: jednostka uderza raz, bez zdolności, które dokładają ciosy, i bez ciosów innych oddziałów.
    public bool Attack(BattleSide side, BattleTile tile, string? strike = null, bool kills = false, bool retaliates = true)
    {
        var (own, other) = (Get(side), Get(Opposite(side)));
        if (!CanAct(side) || other.IsDead || FindReach(side) is var reach && !reach.Contains(tile)
            || !BattleField.GetRing(other.Tile, other.Unit.Size, own.Unit.Size).Contains(tile))
            return false;
        var time = Now;
        if (tile != own.Tile)
            time = Move(side, time, reach.GetPath(tile), other);
        time = Math.Max(own.Face(time, other), other.Face(time, own));
        time = Strike(own, other, time, strike, kills);
        if (!kills && retaliates)
            time = Strike(other, own, Math.Max(time, other.Busy), null, false);
        time = Math.Max(time, own.Busy);
        own.FaceHome(time);
        if (!kills)
            other.FaceHome(time);
        Close();
        return true;
    }

    /// <summary>Gra jeden ruch w miejscu. Po śmierci jednostka leży, a po innych ruchach czeka dalej. Ruch, którego jednostka nie ma, nic nie robi.</summary>
    public bool Play(BattleSide side, string move)
    {
        var own = Get(side);
        if (!CanAct(side) || own.Unit.Find(move) is null)
            return false;
        if (move == BattleMoves.Death)
            own.Die(Now, own.Angle);
        else
            own.Play(Now, move, own.Angle);
        Close();
        return true;
    }

    /// <summary>Drobny ruch z czekania. Nie przerywa żadnego innego.</summary>
    // H5-Render: docs/pseudocode/combat-scene-code.md, VA 00A71010
    public void Fidget(BattleSide side)
    {
        var own = Get(side);
        string[] stirs = [.. BattleMoves.Stirs.Where(name => own.Unit.Find(name) is not null)];
        if (!IsBusy && !own.IsDead && stirs.Length > 0 && !own.IsMoving(Now))
            own.Play(Now, stirs[_random.Next(stirs.Length)], own.Angle);
    }

    /// <summary>Przesuwa czas i podaje ruchy, które się w tym czasie zaczęły.</summary>
    public IReadOnlyList<BattleCue> Advance(float seconds)
    {
        var before = _now;
        _now += Math.Max(0, seconds) * 1000;
        return
        [
            .. from side in Enum.GetValues<BattleSide>()
               from entry in Get(side).Plan
               let move = entry.Move
               where move is not null && entry.Start >= before && entry.Start < _now
               select new BattleCue(side, entry.Name, move, (float)(_now - entry.Start) / 1000),
        ];
    }

    /// <summary>Jednostki w bieżącej chwili, najpierw lewa.</summary>
    public IReadOnlyList<BattleActor> GetActors() => [.. _fighters.Select(fighter => fighter.Find(_now))];

    /// <summary>Najbliższa pełna milisekunda. Rozkaz nie może zacząć się wcześniej niż teraz, bo jego dźwięk by przepadł.</summary>
    private int Now => (int)Math.Ceiling(_now);

    private Fighter Get(BattleSide side) => _fighters[(int)side];

    private bool CanAct(BattleSide side) => !IsBusy && !Get(side).IsDead;

    /// <returns>Od kiedy może oddać uderzony.</returns>
    private int Strike(Fighter own, Fighter other, int time, string? strike, bool kills)
    {
        string[] known = [.. BattleMoves.Attacks.Where(name => own.Unit.Find(name) is not null)];
        var name = strike ?? (known.Length == 0 ? BattleMoves.Attacks[0] : known[_random.Next(known.Length)]);
        var hits = BattleMoves.FindHits(own.Unit.Find(name));
        own.Swing(time, name, own.FindAngle(other));
        // Obrażenia padają raz, przy ostatnim trafieniu. Wcześniejsze tylko widać.
        foreach (var hit in hits.SkipLast(1))
            other.Play(time + hit, BattleMoves.Hit, other.FindAngle(own));
        var last = time + hits[^1];
        if (kills)
        {
            other.Die(last, other.FindAngle(own));
            return last;
        }
        other.Play(last, BattleMoves.Hit, other.FindAngle(own));
        // Tyle gra czeka na oddziały, które mogłyby dołączyć do ciosu. H5-Render: docs/pseudocode/combat-strike.md §2, VA 00A64120
        return last + 1000;
    }

    /// <param name="target">Kogo jednostka zaraz uderzy albo null.</param>
    private int Move(BattleSide side, int time, IReadOnlyList<BattleTile> path, Fighter? target) =>
        Get(side) is { Unit.Jumps: true } own ? own.Jump(time, path[^1], target) : Get(side).Walk(time, GetWay(side, path));

    /// <summary>Punkty drogi. Lecąca jednostka wznosi się nad przeciwnika, który stoi na prostej.</summary>
    // H5-Render: docs/pseudocode/combat-creature.md, VA 008A58D0, i combat-field.md §7, VA 00B3F610
    private Vector3[] GetWay(BattleSide side, IReadOnlyList<BattleTile> path)
    {
        var (own, other) = (Get(side), Get(Opposite(side)));
        Vector3[] points = [.. path.Select(tile => new Vector3(BattleField.FindCenter(tile, own.Unit.Size), 0))];
        if (!own.Unit.Flies || other.IsDead || points.Length != 2 || !IsBetween(path[0], path[1], other))
            return points;
        var height = Vector3.UnitZ * (other.Unit.Model.Max.Z - other.Unit.Model.Min.Z);
        var ahead = Vector3.Normalize(points[1] - points[0]) * 2;
        var (rise, fall) = (points[0] + height + ahead, points[1] + height - ahead);
        const int pieces = 5;
        return [points[0], .. Enumerable.Range(0, pieces + 1).Select(i => Vector3.Lerp(rise, fall, i / (float)pieces)), points[1]];

        bool IsBetween(BattleTile from, BattleTile to, Fighter middle) =>
            BattleField.GetLine(from, to, own.Unit.Size).Overlaps(BattleField.GetCells(middle.Tile, middle.Unit.Size));
    }

    private void Close() => _end = Math.Max(Now, _fighters.Max(fighter => fighter.End));

    /// <param name="Start">Chwila w milisekundach.</param>
    /// <param name="Phase">Od którego miejsca klipu zaczyna, w milisekundach.</param>
    /// <param name="Position">Miejsce, a przy marszu jego koniec.</param>
    private sealed record Entry(int Start, string Name, AnimationContent? Move, int Phase, bool IsLooped, Vector3 Position, float Angle)
    {
        /// <summary>Kierunek, od którego zaczyna się obrót, albo null.</summary>
        public float? FromAngle { get; init; }

        /// <summary>Ile trwa obrót albo marsz.</summary>
        public int Length { get; init; }
        public Vector3[]? Way { get; init; }
    }

    /// <summary>Jedna strona bitwy i jej plan.</summary>
    /// <param name="home">Kierunek armii.</param>
    private sealed class Fighter
    {
        private readonly List<Entry> _plan = [];
        private readonly float _home;
        private readonly Random _random;

        public Fighter(BattleUnit unit, BattleTile tile, float home, Random random)
        {
            (Unit, _home, _random) = (unit, home, random);
            Reset(0, tile);
        }

        public BattleUnit Unit { get; }
        public IReadOnlyList<Entry> Plan => _plan;
        public BattleTile Tile { get; private set; }
        public Vector2 Center => BattleField.FindCenter(Tile, Unit.Size);
        public float Angle { get; private set; }

        /// <summary>Do kiedy jednostka jest zajęta. Reakcja na trafienie jej nie zajmuje.</summary>
        public int Busy { get; private set; }

        /// <summary>Koniec wszystkich ruchów.</summary>
        public int End { get; private set; }
        public bool IsDead { get; private set; }

        /// <summary>Obrót modelu, który patrzy na tamtą jednostkę. Bez obrotu model patrzy w stronę ujemnych Y.</summary>
        // H5-Render: docs/pseudocode/combat-summon-code.md, VA 004B45E0
        public float FindAngle(Fighter other) => FindHeading(other.Center - Center);

        public bool IsMoving(int time) => time < End;

        public void Reset(int time, BattleTile tile)
        {
            _plan.Clear();
            (Tile, Angle, Busy, End, IsDead) = (tile, _home, time, time, false);
            Wait(time);
        }

        public int Face(int time, Fighter other) => Turn(time, FindAngle(other));

        /// <summary>Wraca w stronę przeciwnej armii, gdy jednostka skończy to, co robi.</summary>
        public void FaceHome(int time) => Turn(Math.Max(time, Busy), _home);

        // H5-Render: docs/pseudocode/combat-scene-code.md §1, VA 008B88B0 (TURN) i 00A44030 (czas)
        private int Turn(int time, float angle)
        {
            var from = _plan[^1].Angle;
            var length = (int)(MathF.Abs(MathF.IEEERemainder(angle - from, MathF.Tau)) / MathF.PI / BattleMoves.FindSpeed(Unit.Find(BattleMoves.Move)));
            Add(new(time, BattleMoves.Idle, Unit.Find(BattleMoves.Idle), 0, true, Position, angle) { FromAngle = from, Length = length });
            return Occupy(time + length, angle);
        }

        // H5-Render: docs/pseudocode/combat-scene-code.md §1, VA 008B8A70
        public int Walk(int time, Vector3[] way)
        {
            var last = way[^1] - way[^2];
            var first = way.Skip(1).Select(point => point - way[0]).First(step => step.X != 0 || step.Y != 0);
            time = Turn(time, FindHeading(new(first.X, first.Y)));
            var move = Unit.Find(BattleMoves.Move);
            var length = (int)(way.Zip(way.Skip(1), Vector3.Distance).Sum() / BattleMoves.FindSpeed(move));
            var angle = last.X == 0 && last.Y == 0 ? Angle : FindHeading(new(last.X, last.Y));
            Tile = BattleField.FindTile(new Vector2(way[^1].X, way[^1].Y) + new Vector2((Unit.Size - 1) * BattleField.TileSide / 2 + 0.01f));
            Add(new(time, BattleMoves.Move, move, 0, true, Position, angle) { Way = way, Length = length });
            time += length;
            Wait(time, angle);
            return Occupy(time, angle);
        }

        /// <summary>Znika i pojawia się na tym polu. Efektów, które gra wtedy pokazuje, makieta nie rysuje.</summary>
        // H5-Render: docs/pseudocode/combat-scene-code.md §3, VA 008A8C50
        public int Jump(int time, BattleTile tile, Fighter? target)
        {
            var step = BattleField.FindCenter(tile, Unit.Size) - Center;
            Play(time, BattleMoves.Vanish, FindHeading(step));
            // Następny ruch zaczyna się w chwili „action”, a nie po końcu klipu.
            time += BattleMoves.FindHits(Unit.Find(BattleMoves.Vanish))[0];
            Tile = tile;
            Play(time, BattleMoves.Appear, target is null ? Angle : FindAngle(target));
            time += BattleMoves.FindHits(Unit.Find(BattleMoves.Appear))[0];
            return Occupy(time, _plan[^1].Angle);
        }

        /// <summary>Cios. Jednostka jest zajęta do jego końca.</summary>
        // H5-Render: docs/pseudocode/combat-scene-code.md §2, VA 00A6C1D0
        public void Swing(int time, string name, float angle)
        {
            Play(time, name, angle);
            Busy = Math.Max(Busy, time + BattleMoves.FindLength(Unit.Find(name)));
        }

        /// <summary>Jeden ruch, a po nim czekanie.</summary>
        // H5-Render: docs/pseudocode/combat-scene-code.md §2, VA 00A6C990 (trafienie) i 00A72220 (nastrój)
        public void Play(int time, string name, float angle)
        {
            var move = Unit.Find(name);
            Add(new(time, name, move, 0, false, Position, angle));
            time += BattleMoves.FindLength(move);
            Wait(time, angle);
            End = Math.Max(End, time);
        }

        /// <summary>Po śmierci ciało zostaje w ostatniej klatce.</summary>
        // H5-Render: docs/pseudocode/combat-scene-code.md §2, VA 00A6FA50
        public void Die(int time, float angle)
        {
            var move = Unit.Find(BattleMoves.Death);
            Add(new(time, BattleMoves.Death, move, 0, false, Position, angle));
            (Angle, IsDead, End) = (angle, true, Math.Max(End, time + BattleMoves.FindLength(move)));
            Busy = Math.Max(Busy, time);
        }

        public BattleActor Find(double now)
        {
            var index = Math.Max(0, _plan.FindLastIndex(entry => entry.Start <= now));
            var entry = _plan[index];
            var (time, passed) = FindTime(entry, now);
            var actor = new BattleActor(Unit, FindPlace(entry, now), entry.Move, time, passed);
            if (index == 0 || _plan[index - 1] is not { Move: not null } last || entry.Move is null
                || BattleMoves.FindBlend(last.Name, entry.Name) is var blend && now - entry.Start >= blend)
                return actor;
            // Gra łagodzi początek i koniec przejścia: 3u² - 2u³. H5-Render: docs/pseudocode/animation.md, VA 00892FC0
            var part = (float)(now - entry.Start) / blend;
            return actor with { Last = last.Move, LastTime = FindTime(last, now).Time, Weight = part * part * (3 - 2 * part) };
        }

        /// <summary>Jak daleko na promieniu jest pudełko wokół modelu albo null, gdy promień je mija.</summary>
        public float? FindDistance(SceneRay ray, double now)
        {
            var place = FindPlace(_plan[Math.Max(0, _plan.FindLastIndex(entry => entry.Start <= now))], now);
            return Matrix4x4.Invert(place, out var inverse) ? ray.Transform(inverse).FindBox(Unit.Model.Min, Unit.Model.Max) : null;
        }

        private Vector3 Position => new(Center, 0);

        // Każde czekanie zaczyna w innym miejscu klipu, żeby oddziały nie ruszały się równo. H5-Render: docs/pseudocode/combat-scene-code.md §1, VA 008B8710
        private void Wait(int time, float? angle = null)
        {
            var move = Unit.Find(BattleMoves.Idle);
            var phase = _random.Next(Math.Max(1, Math.Min(BattleMoves.FindLength(move), 10000)));
            Add(new(time, BattleMoves.Idle, move, phase, true, Position, angle ?? Angle));
        }

        /// <summary>Nowszy ruch zastępuje te, które miały się zacząć później.</summary>
        // H5-Render: docs/pseudocode/combat-scene.md §4, VA 008B9AB0
        private void Add(Entry entry)
        {
            _plan.RemoveAll(known => known.Start >= entry.Start);
            _plan.Add(entry);
        }

        private int Occupy(int time, float angle)
        {
            (Angle, Busy, End) = (angle, Math.Max(Busy, time), Math.Max(End, time));
            return time;
        }

        private static (float Time, float Passed) FindTime(Entry entry, double now)
        {
            if (entry.Move is not { Clip.Duration: > 0 and var duration } move)
                return default;
            var time = (float)(Math.Max(0, now - entry.Start + entry.Phase) / 1000) * BattleMoves.FindPace(move);
            return entry.IsLooped ? (time % duration, time - time % duration) : (Math.Min(time, duration), 0);
        }

        private static Matrix4x4 FindPlace(Entry entry, double now)
        {
            var passed = (float)(now - entry.Start);
            if (entry.Way is { } way)
                return FindPlaceOnWay(way, entry.Length > 0 ? Math.Clamp(passed / entry.Length, 0, 1) : 1, entry.Angle);
            var angle = entry.Angle;
            if (entry.FromAngle is { } from && passed < entry.Length)
                angle = from + MathF.IEEERemainder(angle - from, MathF.Tau) * passed / entry.Length;
            return Matrix4x4.CreateRotationZ(angle) * Matrix4x4.CreateTranslation(entry.Position);
        }

        /// <summary>Gładka krzywa przez środki pól. Model patrzy wzdłuż niej, więc na zakręcie skręca płynnie.</summary>
        // H5-Render: docs/engine/07b-animation-code.md, VA 00A44150 i 00A44870. Droga liczy się po prostych odcinkach, a nie po krzywej.
        private static Matrix4x4 FindPlaceOnWay(Vector3[] way, float part, float lastAngle)
        {
            var left = part * way.Zip(way.Skip(1), Vector3.Distance).Sum();
            for (var i = 0; i < way.Length - 1; i++)
            {
                var length = Vector3.Distance(way[i], way[i + 1]);
                if (left >= length)
                {
                    left -= length;
                    continue;
                }
                var (from, to) = (way[i], way[i + 1]);
                var start = (to - way[Math.Max(0, i - 1)]) / 2;
                var end = (way[Math.Min(way.Length - 1, i + 2)] - from) / 2;
                var a = to - from - start;
                var c = end - start - 2 * a;
                var b = a - c;
                var t = left / length;
                var tangent = (3 * c * t + 2 * b) * t + start;
                return FindPlace(((c * t + b) * t + start) * t + from, tangent);
            }
            return Matrix4x4.CreateRotationZ(lastAngle) * Matrix4x4.CreateTranslation(way[^1]);

            Matrix4x4 FindPlace(Vector3 position, Vector3 tangent) =>
                Matrix4x4.CreateRotationZ(tangent.X == 0 && tangent.Y == 0 ? lastAngle : FindHeading(new(tangent.X, tangent.Y))) * Matrix4x4.CreateTranslation(position);
        }

        private static float FindHeading(Vector2 direction) => direction == default ? 0 : MathF.Atan2(direction.Y, direction.X) + MathF.PI / 2;
    }
}
