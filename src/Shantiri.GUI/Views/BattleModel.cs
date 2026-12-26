using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using System.Windows.Media;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Cios do wyboru.</summary>
/// <param name="Move">Nazwa ruchu albo null, gdy losuje go gra.</param>
internal sealed record StrikeChoice(string Name, string? Move)
{
    public static StrikeChoice Random { get; } = new("Losowo, jak w grze", null);

    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Name;
}

/// <summary>Ruch z listy wszystkich ruchów jednostki.</summary>
internal sealed record BattleMoveChoice(string Move)
{
    public string Name => MoveRow.Describe(Move) is { Length: > 0 } info ? $"{Move} ({info})" : Move;

    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Name;
}

/// <summary>Stan widoku Pole bitwy: dwie jednostki, siatka, rozkazy i zegar. Pokazuje ruchy, a nie rozgrywkę, więc nie liczy tur ani obrażeń.</summary>
internal sealed class BattleModel : INotifyPropertyChanged
{
    private static readonly string[] StrikeNames = ["attack", "strike", "rangeattack", "specability", "cast"];

    private readonly CoreSession _session;
    private readonly BattleGround _ground;
    private readonly BattleTile[] _tiles = [new(4, 5), new(9, 5)];
    private readonly ISoundVoice?[] _voices = new ISoundVoice?[2]; // Ostatni dźwięk każdej strony.
    private readonly bool[] _loops = new bool[2];
    private IResourceLibrary? _library;
    private BattleStage? _stage;
    private BattleReach? _reach;
    private SceneRay? _ray;
    private BattleSide? _hovered;
    private long _lastTick;
    private float _started; // Początek ostatniego rozkazu.
    private bool _isTicking, _isBusy;

    public BattleModel(CoreSession session, Func<BattleColor, Vector3> findColor)
    {
        _session = session;
        _ground = new(findColor);
        Left = new(session, BattleSide.Left, "Moja jednostka");
        Right = new(session, BattleSide.Right, "Przeciwnik");
        Edited = Left;
        Scene = _ground.CreateScene();
        foreach (var choice in new[] { Left, Right })
            choice.Changed += () => Place(choice);
        session.PropertyChanged += (_, _) =>
        {
            PropertyChanged?.Invoke(this, new(nameof(SharpTextures)));
            PropertyChanged?.Invoke(this, new(nameof(PlaysSound)));
            if (_library != _session.Library)
                FollowLibrary();
        };
        FollowLibrary();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public BattleChoice Left { get; }
    public BattleChoice Right { get; }

    /// <summary>Strona, dla której lista zmienia jednostkę.</summary>
    public BattleChoice Edited { get; private set; }

    public bool EditsLeft
    {
        get => Edited == Left;
        set => Edit(value ? Left : Right);
    }

    public bool EditsRight
    {
        get => Edited == Right;
        set => Edit(value ? Right : Left);
    }

    // Podgląd

    public SceneLighting Lighting { get; } = new();
    public IModelRenderer? Renderer => _session.Renderer;
    public PreviewOptions Preview => _session.Preview;
    public bool SharpTextures => _session.SharpTextures;

    /// <summary>Sama ziemia z kamerą. Jednostki i znaki na polach są w pozie.</summary>
    public ModelContent Scene { get; }
    public ModelContent? Shown => _stage is null ? null : Scene;
    public ModelPose? Pose { get; private set; }
    public bool IsReady => _stage is not null;
    public string EmptyText => IsReady ? "" : _library is null ? "Model pojawi się po odczytaniu plików gry."
        : !Left.HasUnit ? "Wybierz z listy jednostkę, którą chcesz sprawdzić." : Left.IsLoading || Right.IsLoading ? "Czytam jednostki…" : "";
    public string Problem => string.Join('\n', new[] { Left.Problem, Right.Problem, Lighting.Problem }.Where(text => text.Length > 0));

    // Zegar

    public SpeedChoice Pace
    {
        get;
        set
        {
            if (value is null)
                return;
            field = value;
            foreach (var voice in _voices)
                voice?.Speed = value.Value;
        }
    } = SpeedChoice.All.First(speed => speed.Value == 1);

    public bool IsPaused { get; private set; }
    public string PauseText => IsPaused ? "Dalej" : "Pauza";

    public bool PlaysSound
    {
        get => _session.AnimationSounds;
        set
        {
            _session.AnimationSounds = value;
            if (!value)
                StopSounds();
        }
    }

    /// <summary>Czy widok jest na ekranie. Poza nim bitwa czeka.</summary>
    public bool IsVisible
    {
        get;
        set
        {
            if (value && !field)
            {
                Left.Refresh();
                Right.Refresh();
            }
            field = value;
            UpdateTicking();
        }
    }

    public void TogglePause()
    {
        IsPaused = !IsPaused;
        UpdateTicking();
        PropertyChanged?.Invoke(this, new(nameof(PauseText)));
    }

    // Rozkazy

    /// <summary>Stawia na polu wskazaną jednostkę jako własną.</summary>
    /// <param name="project">Projekt ruchów, z którego ma być, albo null.</param>
    public void Open(string path, string? project)
    {
        Edit(Left);
        Left.Choose(path, project);
        Activate(BattleSide.Left);
    }

    private BattleSide Active { get; set; } = BattleSide.Left;

    public bool IsLeftActive
    {
        get => Active == BattleSide.Left;
        set => Activate(value ? BattleSide.Left : BattleSide.Right);
    }

    public bool IsRightActive
    {
        get => Active == BattleSide.Right;
        set => Activate(value ? BattleSide.Right : BattleSide.Left);
    }

    /// <summary>Kliknięcie od razu stawia jednostkę na polu, bez marszu.</summary>
    public bool IsPlacing
    {
        get;
        set
        {
            field = value;
            Show();
            PropertyChanged?.Invoke(this, new(nameof(HintText)));
        }
    }

    public bool Kills { get; set; }
    public bool Retaliates { get; set; } = true;
    public IReadOnlyList<StrikeChoice> Strikes { get; private set; } = [StrikeChoice.Random];
    public StrikeChoice? Strike { get; set => field = value ?? field; } = StrikeChoice.Random;
    public IReadOnlyList<BattleMoveChoice> Moves { get; private set; } = [];
    public BattleMoveChoice? Move { get; set => field = value ?? field; }

    /// <summary>Jednostka, która ma ruch, może dostać rozkaz.</summary>
    public bool CanOrder => _stage is { IsBusy: false } stage && !stage.IsDead(Active);
    public bool CanAttack => CanOrder && !_stage!.IsDead(BattleStage.Opposite(Active));
    public bool CanDie => CanPlay(BattleMoves.Death);
    public bool CanCheer => CanPlay("happy");
    public bool CanGrieve => CanPlay("sorrow");
    public bool CanWin => CanPlay("victory");
    public bool CanStir => BattleMoves.Stirs.Any(CanPlay);

    /// <summary>Co się stanie po kliknięciu.</summary>
    public string HintText { get; private set; } = "";

    /// <summary>Ruchy z ostatniego rozkazu, z czasem od jego początku.</summary>
    public string Log { get; private set; } = "";

    /// <summary>Rozkaz, którego nie dało się wykonać.</summary>
    public string Refusal { get; private set; } = "";

    public void Point(SceneRay? ray)
    {
        _ray = ray;
        Show();
    }

    /// <summary>Kliknięcie: marsz, atak albo postawienie jednostki.</summary>
    public void Click(SceneRay ray)
    {
        _ray = ray;
        if (_stage is not { IsBusy: false } stage || FindGoal() is not { } goal)
            return;
        if (IsPlacing)
        {
            if (stage.Put(Active, goal.Tile))
                _tiles[(int)Active] = stage.GetTile(Active);
            Start(true, "");
        }
        else if (goal.IsAttack)
            Start(stage.Attack(Active, goal.Tile, Strike?.Move, Kills, Retaliates), "");
        else
            Start(stage.March(Active, goal.Tile), "");
    }

    /// <summary>Atakuje z tej strony przeciwnika, od której stoi jednostka.</summary>
    public void Attack()
    {
        if (_stage is not { } stage || !CanAttack)
            return;
        var from = BattleField.FindCenter(stage.GetTile(Active), stage.GetUnit(Active).Size);
        Start(stage.FindStrikeTile(Active, from) is { } tile && stage.Attack(Active, tile, Strike?.Move, Kills, Retaliates),
            "Jednostka nie dojdzie do przeciwnika w jednej turze. Podejdź bliżej albo zwiększ szybkość.");
    }

    public void Play(string move) => Start(_stage?.Play(Active, move) == true, $"Ta jednostka nie ma ruchu {move}.");

    public void PlayChosen()
    {
        if (Move is { } move)
            Play(move.Move);
    }

    public void Stir()
    {
        if (CanOrder)
            _stage!.Fidget(Active);
        Start(true, "");
    }

    /// <summary>Podnosi zabitych i stawia obie jednostki na polach, z których zaczynały.</summary>
    public void Restart()
    {
        CreateStage();
        Show();
        PropertyChanged?.Invoke(this, new(null));
    }

    private bool CanPlay(string move) => CanOrder && _stage!.GetUnit(Active).Find(move) is not null;

    private void Start(bool isAccepted, string refusal)
    {
        Refusal = isAccepted ? "" : refusal;
        if (isAccepted && _stage is { } stage)
        {
            Log = "";
            _started = stage.Time;
            // Rozkaz ma ruszyć także po pauzie.
            if (IsPaused)
                TogglePause();
        }
        FollowOrders();
        Show();
    }

    private void Edit(BattleChoice choice)
    {
        Edited = choice;
        PropertyChanged?.Invoke(this, new(null));
    }

    private void Activate(BattleSide side)
    {
        if (side == Active)
            return;
        Active = side;
        FillMoves();
        FollowOrders();
        Show();
    }

    private void FollowLibrary()
    {
        _library = _session.Library;
        Lighting.Find(_library);
        Left.Follow(_library);
        Right.Follow(_library);
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Jednostka jednej ze stron jest już inna.</summary>
    private void Place(BattleChoice changed)
    {
        // Sam na polu nikt się nie bije, więc pierwszy przeciwnik to ta sama jednostka.
        if (changed == Left && Left is { Unit: not null, Path: { } path } && !Right.HasUnit)
            Right.Choose(path);
        CreateStage();
        FillMoves();
        Show();
        PropertyChanged?.Invoke(this, new(null));
    }

    private void CreateStage()
    {
        StopSounds();
        (_stage, _isBusy, _hovered, _started, Log, Refusal) = (null, false, null, 0, "", "");
        if (Left.Unit is not { } left || Right.Unit is not { } right)
            return;
        // Większa jednostka mogłaby wyjść poza pole albo wejść na drugą.
        var tiles = new[] { BattleField.Clamp(_tiles[0], left.Size), BattleField.Clamp(_tiles[1], right.Size) };
        if (BattleField.Overlap(tiles[0], left.Size, tiles[1], right.Size))
            tiles = [BattleField.Clamp(new(4, 5), left.Size), BattleField.Clamp(new(9, 5), right.Size)];
        tiles.CopyTo(_tiles, 0);
        _stage = new(left, tiles[0], right, tiles[1], Random.Shared);
        FollowOrders();
    }

    private void FillMoves()
    {
        string[] names = _stage?.GetUnit(Active) is { } unit ? [.. unit.Moves.Keys.Order(StringComparer.Ordinal)] : [];
        Strikes = [StrikeChoice.Random, .. names.Where(name => StrikeNames.Any(known => name.StartsWith(known, StringComparison.OrdinalIgnoreCase))).Select(name => new StrikeChoice(new BattleMoveChoice(name).Name, name))];
        Moves = [.. names.Select(name => new BattleMoveChoice(name))];
        PropertyChanged?.Invoke(this, new(nameof(Strikes)));
        PropertyChanged?.Invoke(this, new(nameof(Moves)));
        Strike = Strikes.Contains(Strike!) ? Strike : Strikes[0];
        Move = Move is { } move && Moves.Contains(move) ? move : Moves.FirstOrDefault(choice => choice.Move == "attack00") ?? Moves.FirstOrDefault();
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Rozkaz się zaczął albo skończył.</summary>
    private void FollowOrders()
    {
        _isBusy = _stage?.IsBusy == true;
        _reach = CanOrder ? _stage!.FindReach(Active) : null;
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Miejsce, w którym jednostka stanie po kliknięciu w to, na co wskazuje mysz.</summary>
    private (BattleTile Tile, bool IsAttack)? FindGoal()
    {
        if (_stage is not { } stage || _reach is not { } reach || _ray is not { } ray || stage.Point(ray) is not { } pointer)
            return null;
        var size = stage.GetUnit(Active).Size;
        var tile = BattleField.Clamp(BattleField.FindTile(pointer.Point), size);
        if (IsPlacing)
            return (tile, false);
        if (pointer.Side == BattleStage.Opposite(Active))
            return stage.FindStrikeTile(Active, pointer.Point) is { } place ? (place, true) : null;
        return tile != stage.GetTile(Active) && reach.Contains(tile) ? (tile, false) : null;
    }

    private void Show()
    {
        if (_stage is not { } stage || _session.Animator is not { } animator)
        {
            Pose = null;
            PropertyChanged?.Invoke(this, new(nameof(Pose)));
            return;
        }
        var pointer = _ray is { } ray ? stage.Point(ray) : null;
        var goal = FindGoal();
        // Gra rusza tak własną jednostkę, gdy mysz na nią wejdzie. H5-Render: docs/pseudocode/combat-screen-code.md, VA 00540EF0
        if (pointer?.Side != _hovered && (_hovered = pointer?.Side) == Active && !IsPaused)
            stage.Fidget(Active);
        ShowHint(stage, pointer, goal);
        var pose = animator.GetPose(stage.GetActors(), stage.Time);
        Pose = pose with { Models = [_ground.CreateMarks([.. FindMarks(stage, pointer, goal)]), .. pose.Models] };
        PropertyChanged?.Invoke(this, new(nameof(Pose)));
    }

    private void ShowHint(BattleStage stage, BattlePointer? pointer, (BattleTile Tile, bool IsAttack)? goal)
    {
        var text = stage.IsBusy ? "" : stage.IsDead(Active) ? "Ta jednostka nie żyje. „Od nowa” ją podniesie."
            : IsPlacing ? "Kliknij pole, na którym jednostka ma stanąć."
            : goal is { IsAttack: true } ? "Kliknij, żeby zaatakować. Strona, z której wskazujesz przeciwnika, wybiera pole do ciosu."
            : goal is not null ? "Kliknij, żeby tam dojść."
            : pointer?.Side == BattleStage.Opposite(Active) ? "Przeciwnik jest za daleko na atak w tej turze."
            : "Kliknij niebieskie pole, żeby tam dojść, albo przeciwnika, żeby go zaatakować.";
        if (text == HintText)
            return;
        HintText = text;
        PropertyChanged?.Invoke(this, new(nameof(HintText)));
    }

    private IEnumerable<BattleMark> FindMarks(BattleStage stage, BattlePointer? pointer, (BattleTile Tile, bool IsAttack)? goal)
    {
        if (stage.IsBusy || stage.IsDead(Active))
            yield break;
        var size = stage.GetUnit(Active).Size;
        // Przy dużej jednostce świeci każde pole, które zajmie jej ciało. H5-Render: docs/pseudocode/combat-screen-parts-code.md §6
        if (!IsPlacing)
            foreach (var tile in _reach!.Tiles.SelectMany(tile => BattleField.GetCells(tile, size)).Distinct())
                yield return new(BattleColor.Reach, tile, 1);
        yield return new(BattleColor.Active, stage.GetTile(Active), size);
        if (goal is { } found)
            yield return new(BattleColor.Goal, found.Tile, size);
        if (pointer?.Side is { } side && side != Active)
            yield return new(BattleColor.Target, stage.GetTile(side), stage.GetUnit(side).Size);
    }

    private void UpdateTicking()
    {
        var ticks = IsVisible && !IsPaused;
        if (ticks == _isTicking)
            return;
        _isTicking = ticks;
        _lastTick = Stopwatch.GetTimestamp();
        if (ticks)
            CompositionTarget.Rendering += Tick;
        else
        {
            CompositionTarget.Rendering -= Tick;
            StopSounds();
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_lastTick, now);
        _lastTick = now;
        if (_stage is not { } stage)
            return;
        // Po zatrzymaniu programu, na przykład przy dużym odczycie, bitwa nie przeskakuje ciosu.
        foreach (var cue in stage.Advance((float)Math.Min(0.25, elapsed.TotalSeconds) * Pace.Value))
        {
            StartSound(cue);
            if (cue.Name != BattleMoves.Idle)
                AddToLog(cue, stage);
        }
        if (_isBusy != stage.IsBusy)
            FollowOrders();
        Show();
    }

    private void AddToLog(BattleCue cue, BattleStage stage)
    {
        var info = MoveRow.Describe(cue.Name);
        Log += $"{(Log.Length > 0 ? "\n" : "")}{Math.Max(0, stage.Time - cue.Elapsed - _started):0.00} s, {(cue.Side == BattleSide.Left ? "moja" : "przeciwnik")}: {cue.Name}{(info.Length > 0 ? $" ({info})" : "")}";
        PropertyChanged?.Invoke(this, new(nameof(Log)));
    }

    /// <summary>Dźwięk zaczyna się z ruchem i gra do końca, a zapętlony cichnie, gdy ta sama jednostka zaczyna następny ruch.</summary>
    // H5-Render: docs/pseudocode/animation.md „Wymiana animacji na scenie”, VA 00B1A260
    private void StartSound(BattleCue cue)
    {
        ref var voice = ref _voices[(int)cue.Side];
        if (_loops[(int)cue.Side])
            voice?.Stop();
        if (!PlaysSound || cue.Move.Sound is not { } sound || sound.FindPlace(cue.Elapsed) is not { } place)
            return;
        voice = _session.Sounds?.Play(sound, place, _session.SoundVolume, Pace.Value, sound.IsLooped);
        _loops[(int)cue.Side] = sound.IsLooped;
    }

    private void StopSounds()
    {
        foreach (var voice in _voices)
            voice?.Stop();
        Array.Clear(_voices);
        Array.Clear(_loops);
    }
}
