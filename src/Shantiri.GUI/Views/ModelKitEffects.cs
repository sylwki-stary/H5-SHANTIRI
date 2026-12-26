using System.Numerics;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Efekty przypięte do części, na przykład ogień na ostrzu.</summary>
internal sealed partial class ModelKitModel
{
    /// <summary>Od tylu źródeł cząsteczek naraz program uprzedza, że bitwa może zwolnić.</summary>
    // Założenie: efekty z gry mają ich zwykle kilka, a oddział rysuje je dla każdej jednostki osobno.
    private const int ManyEmitters = 24;

    private readonly Dictionary<string, KitEffectFacts> _effectFacts = new(StringComparer.OrdinalIgnoreCase);
    private string? _effect; // Znacznik zaznaczonego efektu.
    private string? _triedEffect; // Efekt dodany z otwartej listy. Następny wybór z niej go zastępuje.
    private BlockRow? _triedBlock; // Jego wiersz na liście.
    private BlockRow? _wantedEffect;
    private bool _isPuttingEffect;
    private KitEffect? _effectStart; // Efekt w chwili złapania uchwytu.
    private (string? Effect, KitEffectSpot? Spot) _effectSpot; // Miejsce efektu na modelu, który teraz widać.
    private IResourceLibrary? _effectLibrary;

    public bool ShowsEffects => HasPartTabs && PartTab == 5 && _workshop!.CanMove && (IsOriginalShown || CanPlace);
    public string EffectsHint => !HasPartTabs || PartTab != 5 || ShowsEffects ? "" : _workshop!.CanMove ? "Załóż tę część, żeby dodać do niej efekt."
        : "Ten model nie ma w grze animacji, a gra przyczepia efekty właśnie do nich.";

    public IReadOnlyList<EffectRow> Effects { get; private set; } = [];
    public bool HasEffects => ShowsEffects && Effects.Count > 0;

    public EffectRow? SelectedEffect
    {
        get => _isFilling ? null : Effects.FirstOrDefault(row => row.Id == _effect);
        set
        {
            if (_isFilling || value is null || value.Id == _effect)
                return;
            EndPlacing();
            _effect = value.Id;
            Refresh();
        }
    }

    private KitEffect? ShownEffect => ShowsEffects ? ShownPart?.Effects.FirstOrDefault(effect => effect.Id == _effect) : null;
    public bool HasEffect => ShownEffect is not null;

    // Wybór efektu

    public BlockPalette EffectBlocks { get; } = CreateEffectBlocks();
    public IReadOnlyList<EffectWord> EffectWords => EffectWord.All;

    private static BlockPalette CreateEffectBlocks()
    {
        var blocks = new BlockPalette();
        blocks.Kind = blocks.Kinds.First(kind => Equals(kind.Value, "Effect"));
        return blocks;
    }

    /// <summary>Widać listę efektów z gry.</summary>
    public bool IsChoosingEffect
    {
        get => field && ShowsEffects;
        set
        {
            if (value == IsChoosingEffect)
                return;
            (field, _triedEffect, _triedBlock, _wantedEffect) = (value, null, null, null);
            if (value && _effectLibrary != _library)
                EffectBlocks.Show(_effectLibrary = _library);
            Refresh();
        }
    }

    /// <summary>Efekt wybrany z listy od razu widać na modelu, a następny go zastępuje.</summary>
    public BlockRow? WantedEffect
    {
        // Na innej części i po usunięciu efektu zaznaczenie znika, żeby ten sam efekt dało się kliknąć jeszcze raz.
        get => _wantedEffect ?? (ShownPart?.Effects.Any(effect => effect.Id == _triedEffect) == true ? _triedBlock : null);
        set
        {
            if (value is null || !IsChoosingEffect || value == WantedEffect)
                return;
            _wantedEffect = value;
            PutEffect();
        }
    }

    /// <summary>Najczęstsze efekty mają w plikach gry angielskie nazwy.</summary>
    public void UseWord(EffectWord word) => EffectBlocks.Text = EffectBlocks.Text == word.Text ? "" : word.Text;

    private async void PutEffect()
    {
        if (_isPuttingEffect)
            return;
        _isPuttingEffect = true;
        try
        {
            while (_wantedEffect is { } row && ShowsEffects && ShownKey is { } key)
            {
                _wantedEffect = null;
                EndPlacing();
                var kit = OpenShown(out var part);
                var (effect, facts) = await Task.Run(() => (key.Workshop.CreateEffect(kit, part.Id, row.File), key.Workshop.CheckEffect(row.Path)));
                if (ShownKey != key || !IsChoosingEffect)
                    return;
                _effectFacts[row.Path] = facts;
                var old = ShownPart?.Effects.FirstOrDefault(known => known.Id == _triedEffect);
                if (old is not null)
                    effect = effect with { Id = old.Id, Triangle = old.Triangle, Bone = old.Bone };
                Edit(known => known with { Effects = old is null ? [.. known.Effects, effect] : [.. known.Effects.Select(one => one.Id == old.Id ? effect : one)] });
                (_effect, _triedEffect, _triedBlock) = (effect.Id, effect.Id, row);
                PlayForEffect();
                Refresh();
            }
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie dodano efektu. {e.Message}");
        }
        finally
        {
            _isPuttingEffect = false;
        }
    }

    /// <summary>Efekt należy do animacji, więc bez niej go nie widać.</summary>
    private void PlayForEffect()
    {
        Spread = 0;
        if (Player.Selected?.Animation is null && FindIdle()?.Animation is { } idle)
            Player.SelectKey(idle.Key);
        else if (!Player.IsPlaying)
            Player.TogglePlaying();
    }

    public void RemoveEffect()
    {
        if (ShownEffect is not { } effect)
            return;
        Edit(part => part with { Effects = [.. part.Effects.Where(known => known.Id != effect.Id)] });
        (_effect, _triedEffect) = (ShownPart?.Effects.LastOrDefault()?.Id, null);
        Refresh();
    }

    // Miejsce i wygląd

    public bool IsWholeEffect => ShownEffect is { IsSpread: true };

    /// <summary>Następne kliknięcie na tej części wskaże miejsce efektu.</summary>
    public bool IsPickingEffect
    {
        get => field && HasEffect;
        set
        {
            if (value == IsPickingEffect)
                return;
            field = value;
            if (value)
            {
                IsPickingEffectBone = false;
                Player.Pause(); // Po ruszającym się modelu trudno trafić.
            }
            Refresh();
        }
    }

    private void PickEffect(KitPiece piece, int triangle)
    {
        if (piece.Part != ShownPart!.Id || triangle >= piece.Numbers.Length)
            return;
        IsPickingEffect = false;
        SetEffect(effect => effect.PutOn(piece.Numbers[triangle]));
    }

    public void SpreadEffect() => SetEffect(effect => effect.PutOn(null));

    // Efekt przy kości

    /// <summary>Kości do wyboru dla efektu. Pierwsza pozycja zostawia go na części.</summary>
    public IReadOnlyList<MotionBone> EffectBones { get; private set; } = [];

    public MotionBone? SelectedEffectBone
    {
        get => ShownEffect is { } effect ? EffectBones.FirstOrDefault(bone => bone.Id == (effect.Bone ?? "")) : null;
        set
        {
            if (value is null || ShownEffect is not { } effect || value.Id == (effect.Bone ?? ""))
                return;
            if (value.Id.Length == 0)
                SpreadEffect();
            else
                PinEffect(value.Id);
        }
    }

    /// <summary>Następne kliknięcie na modelu wskaże kość dla efektu.</summary>
    public bool IsPickingEffectBone
    {
        get => field && HasEffect;
        set
        {
            if (value == IsPickingEffectBone)
                return;
            field = value;
            if (value)
            {
                IsPickingEffect = false;
                Player.Pause();
            }
            Refresh();
        }
    }

    /// <summary>Efekt ląduje przy kości, a uchwyty czekają, żeby go od razu dopasować.</summary>
    private void PinEffect(string bone)
    {
        IsPickingEffectBone = false;
        SetEffect(effect => effect.PinTo(bone));
        IsTuningEffect = true;
    }

    private void SetEffect(Func<KitEffect, KitEffect> change)
    {
        if (ShownEffect is not { } effect)
            return;
        Edit(part => Put(part, change(effect)));
        Refresh();
    }

    private static KitPart Put(KitPart part, KitEffect effect) => part with { Effects = [.. part.Effects.Select(known => known.Id == effect.Id ? effect : known)] };

    /// <summary>Widać uchwyty i suwaki przesunięcia i obrotu.</summary>
    public bool IsTuningEffect
    {
        get;
        set
        {
            EndPlacing();
            field = value;
            if (value)
            {
                PlayForEffect(); // Bez animacji efektu nie widać, więc nie byłoby co ustawiać.
                Player.Pause();
            }
            Refresh();
        }
    }

    private bool IsTuning => IsTuningEffect && HasEffect;

    // Wielkość efektu ma zawsze własny suwak, więc uchwyty tylko go przesuwają i obracają.
    public bool IsTurningEffect { get => Tool == PlaceTool.Turn; set => Choose(value, PlaceTool.Turn); }
    public bool IsMovingEffect { get => !IsTurningEffect; set => Choose(value, PlaceTool.Move); }
    public IReadOnlyList<PlaceRow> ToolTuneRows => IsTurningEffect ? TurnEffectRows : MoveEffectRows;

    private PlaceTarget? FindEffectTarget(int[] parts) => _effectSpot is { Spot: { } spot } known && known.Effect == _effect
        ? new(IsTurningEffect ? PlaceTool.Turn : PlaceTool.Move, spot.Center, Matrix4x4.Identity, parts) { Bone = spot.Bone, Frame = spot.Frame, IsStraight = HasStraightHandles } : null;

    private void DragEffect(PlaceDrag drag)
    {
        _placing.Stop();
        if (_effectStart is null)
        {
            EndPlacing(); // Wcześniejszy ruch suwaka to osobna zmiana.
            _effectStart = ShownEffect!;
        }
        var effect = drag.Tool == PlaceTool.Move ? _effectStart.WithMove(_effectStart.Move + drag.Move)
            : _effectStart.WithTurn(drag.Around, drag.Amount);
        if (effect != ShownEffect)
            Adjust(Put(ShownPart!, effect));
    }

    public IReadOnlyList<PlaceRow> EffectRows { get; }
    public IReadOnlyList<PlaceRow> SpotRows { get; }
    private IReadOnlyList<PlaceRow> MoveEffectRows { get; }
    private IReadOnlyList<PlaceRow> TurnEffectRows { get; }

    private (PlaceRow[] Effect, PlaceRow[] Spots, PlaceRow[] Moves, PlaceRow[] Turns) CreateEffectRows()
    {
        return
        (
            [
                Create("Wielkość", "%", 25, 300, 1, (KitEffect.LeastSize * 100, KitEffect.MostSize * 100), effect => effect.Size * 100, (effect, value) => effect with { Size = value / 100 }),
                Create("Tempo efektu", "%", 25, 300, 1, (KitEffect.LeastSpeed * 100, KitEffect.MostSpeed * 100), effect => effect.Speed * 100, (effect, value) => effect with { Speed = value / 100 }),
            ],
            [
                Create("W ilu miejscach", "", 1, KitEffect.MostSpots, 1, (1, KitEffect.MostSpots), effect => effect.Spots, (effect, value) => effect with { Spots = (int)MathF.Round(value) }),
                Create("Od", "%", 0, 100, 1, (0, 100), effect => effect.From * 100, (effect, value) => effect with { From = value / 100 }),
                Create("Do", "%", 0, 100, 1, (0, 100), effect => effect.To * 100, (effect, value) => effect with { To = value / 100 }),
            ],
            [
                Create("W bok", "%", -25, 25, 0.2, (-200, 200), effect => effect.X / Height * 100, (effect, value) => effect with { X = value / 100 * Height }, "AxisX"),
                Create("W przód", "%", -25, 25, 0.2, (-200, 200), effect => -effect.Y / Height * 100, (effect, value) => effect with { Y = -value / 100 * Height }, "AxisY"),
                Create("W górę", "%", -25, 25, 0.2, (-200, 200), effect => effect.Z / Height * 100, (effect, value) => effect with { Z = value / 100 * Height }, "AxisZ"),
            ],
            [
                Create("Pochylenie do przodu", "°", -180, 180, 1, (-180, 180), effect => effect.TurnX, (effect, value) => effect with { TurnX = value }, "AxisX"),
                Create("Przechylenie na bok", "°", -180, 180, 1, (-180, 180), effect => effect.TurnY, (effect, value) => effect with { TurnY = value }, "AxisY"),
                Create("Obrót w poziomie", "°", -180, 180, 1, (-180, 180), effect => effect.TurnZ, (effect, value) => effect with { TurnZ = value }, "AxisZ"),
            ]
        );

        PlaceRow Create(string name, string unit, double least, double most, double step, (double, double) limit, Func<KitEffect, float> read, Func<KitEffect, float, KitEffect> write, string? color = null) =>
            new(name, color, unit, least, most, step, limit, () => ShownEffect is { } effect ? read(effect) : 0, value =>
            {
                if (ShownEffect is not { } effect || write(effect, (float)value) is var changed && changed == effect)
                    return;
                Adjust(Put(ShownPart!, changed));
                _placing.Stop();
                _placing.Start();
            }) { HasOtherAxes = () => HasStraightHandles };
    }

    public string EffectNote
    {
        get
        {
            if (ShownEffect is not { } effect || !_effectFacts.TryGetValue(effect.File, out var facts))
                return "";
            var emitters = ShownPart!.Effects.Sum(known => _effectFacts.TryGetValue(known.File, out var one) ? one.Emitters * (known.IsSpread ? known.Spots : 1) : 0);
            return string.Join('\n', (string[])
            [
                .. facts.Problems,
                .. effect.Bone is null || Bones.Any(bone => bone.Id == effect.Bone) ? [] : (string[])[$"Ta jednostka nie ma kości {effect.Bone}, więc efektu nie będzie. Wybierz inną."],
                .. facts.Lights == 0 ? [] : (string[])[facts.Emitters == 0 ? "Ten efekt to samo światło, a gra nie przyczepia świateł do części. Wybierz inny."
                    : "Ten efekt ma w grze także światło. Gra nie przyczepia świateł do części, więc zostają same cząsteczki."],
                .. emitters <= ManyEmitters ? [] : (string[])[$"Ta część ma {emitters} źródeł cząsteczek, a gra rysuje je dla każdej jednostki osobno. Gdy bitwa zwolni, zmniejsz liczbę miejsc."],
            ]);
        }
    }

    public string EffectAbout => IsOriginalShown ? CopyNote : "Efekt widać w każdej animacji. Jest wspólny dla wszystkich wariantów, które używają tej części.";

    /// <summary>Odświeża listę efektów i w tle sprawdza te, których jeszcze nie zna.</summary>
    private async void FindEffects()
    {
        if (!ShowsEffects)
            return;
        var effects = ShownPart?.Effects ?? [];
        if (effects.All(effect => effect.Id != _effect))
            _effect = effects.FirstOrDefault()?.Id;
        EffectRow[] rows = [.. effects.Select(effect => new EffectRow(effect.Id, effect.Name, effect.Bone is not null ? $"przy kości: {Bones.FirstOrDefault(bone => bone.Id == effect.Bone)?.Name ?? effect.Bone}" : effect.Triangle is not null ? "w jednym miejscu" : effect.Spots == 1 ? "na środku" : $"w {effect.Spots} miejscach"))];
        if (!Effects.SequenceEqual(rows))
            Fill(nameof(SelectedEffect), nameof(Effects), () => Effects = rows);
        if (IsTuning && _effectSpot.Effect != _effect)
            ShowView(); // Uchwyty potrzebują miejsca efektu na modelu.
        string[] unknown = [.. effects.Select(effect => effect.File).Where(file => !_effectFacts.ContainsKey(file)).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (unknown.Length == 0 || _workshop is not { } workshop)
            return;
        foreach (var file in unknown)
            _effectFacts[file] = new(0, 0, []); // Drugie odświeżenie nie pyta o to samo.
        try
        {
            var found = await Task.Run(() => unknown.Select(file => (file, workshop.CheckEffect(file))).ToArray());
            foreach (var (file, facts) in found)
                _effectFacts[file] = facts;
            PropertyChanged?.Invoke(this, new(nameof(EffectNote)));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            // Brak efektu zgłosi animacja w podglądzie.
        }
    }

    private void ShowEffect()
    {
        foreach (var row in EffectRows.Concat(SpotRows).Concat(ToolTuneRows))
            row.Refresh();
        PropertyChanged?.Invoke(this, new(nameof(EffectNote)));
    }
}

/// <summary>Efekt części na liście.</summary>
internal sealed record EffectRow(string Id, string Name, string Info)
{
    public override string ToString() => $"{Name}, {Info}";
}

/// <summary>Szybkie szukanie efektu.</summary>
/// <param name="Text">Słowo z angielskich nazw w plikach gry.</param>
internal sealed record EffectWord(string Name, string Text)
{
    public static IReadOnlyList<EffectWord> All { get; } =
        [new("Ogień", "fire"), new("Lód", "ice"), new("Blask", "glow"), new("Dym", "smoke"), new("Błyskawica", "light"), new("Krew", "blood"), new("Magia", "magic")];
}
