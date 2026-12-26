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
                    effect = effect with { Id = old.Id, Triangle = old.Triangle };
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

    public bool IsWholeEffect => ShownEffect is { Triangle: null };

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
                Player.Pause(); // Po ruszającym się modelu trudno trafić.
            Refresh();
        }
    }

    private void PickEffect(KitPiece piece, int triangle)
    {
        if (piece.Part != ShownPart!.Id || triangle >= piece.Numbers.Length)
            return;
        IsPickingEffect = false;
        SetEffect(effect => effect with { Triangle = piece.Numbers[triangle], X = 0, Y = 0, Z = 0 });
    }

    public void SpreadEffect() => SetEffect(effect => effect with { Triangle = null });

    private void SetEffect(Func<KitEffect, KitEffect> change)
    {
        if (ShownEffect is not { } effect)
            return;
        Edit(part => Put(part, change(effect)));
        Refresh();
    }

    private static KitPart Put(KitPart part, KitEffect effect) => part with { Effects = [.. part.Effects.Select(known => known.Id == effect.Id ? effect : known)] };

    /// <summary>Widać dokładne przesunięcie i obrót.</summary>
    public bool IsTuningEffect
    {
        get;
        set
        {
            field = value;
            Refresh();
        }
    }

    public IReadOnlyList<PlaceRow> EffectRows { get; }
    public IReadOnlyList<PlaceRow> SpotRows { get; }
    public IReadOnlyList<PlaceRow> TuneRows { get; }

    private (PlaceRow[] Effect, PlaceRow[] Spots, PlaceRow[] Tune) CreateEffectRows()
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
                Create("W bok", "%", -25, 25, 0.2, (-200, 200), effect => effect.X / Height * 100, (effect, value) => effect with { X = value / 100 * Height }),
                Create("W przód", "%", -25, 25, 0.2, (-200, 200), effect => -effect.Y / Height * 100, (effect, value) => effect with { Y = -value / 100 * Height }),
                Create("W górę", "%", -25, 25, 0.2, (-200, 200), effect => effect.Z / Height * 100, (effect, value) => effect with { Z = value / 100 * Height }),
                Create("Pochylenie do przodu", "°", -180, 180, 1, (-180, 180), effect => effect.TurnX, (effect, value) => effect with { TurnX = value }),
                Create("Przechylenie na bok", "°", -180, 180, 1, (-180, 180), effect => effect.TurnY, (effect, value) => effect with { TurnY = value }),
                Create("Obrót w poziomie", "°", -180, 180, 1, (-180, 180), effect => effect.TurnZ, (effect, value) => effect with { TurnZ = value }),
            ]
        );

        PlaceRow Create(string name, string unit, double least, double most, double step, (double, double) limit, Func<KitEffect, float> read, Func<KitEffect, float, KitEffect> write) =>
            new(name, null, unit, least, most, step, limit, () => ShownEffect is { } effect ? read(effect) : 0, value =>
            {
                if (ShownEffect is not { } effect || write(effect, (float)value) is var changed && changed == effect)
                    return;
                Adjust(Put(ShownPart!, changed));
                _placing.Stop();
                _placing.Start();
            });
    }

    public string EffectNote
    {
        get
        {
            if (ShownEffect is not { } effect || !_effectFacts.TryGetValue(effect.File, out var facts))
                return "";
            var emitters = ShownPart!.Effects.Sum(known => _effectFacts.TryGetValue(known.File, out var one) ? one.Emitters * (known.Triangle is null ? known.Spots : 1) : 0);
            return string.Join('\n', (string[])
            [
                .. facts.Problems,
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
        EffectRow[] rows = [.. effects.Select(effect => new EffectRow(effect.Id, effect.Name, effect.Triangle is not null ? "w jednym miejscu" : effect.Spots == 1 ? "na środku" : $"w {effect.Spots} miejscach"))];
        if (!Effects.SequenceEqual(rows))
            Fill(nameof(SelectedEffect), nameof(Effects), () => Effects = rows);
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
        foreach (var row in EffectRows.Concat(SpotRows).Concat(TuneRows))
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
