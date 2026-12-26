using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Dźwięki jednostki. Każdy należy do animacji, na przykład do ciosu, więc razem z nią należy do wariantu.</summary>
internal sealed partial class ModelKitModel
{
    private const string Silent = "bez dźwięku";

    private readonly Dictionary<(string Clip, KitLoan? Loan), KitSound?> _gameSounds = []; // Dźwięki, które animacje mają w grze.
    private (IModelWorkshop Workshop, IReadOnlyList<KitMove> Moves)? _askedSounds;
    private IResourceLibrary? _soundLibrary;
    private bool _isReadingRecording;

    /// <summary>Widać dźwięki animacji.</summary>
    public bool IsVoicing
    {
        get => field && HasMoves;
        set
        {
            if (value == IsVoicing)
                return;
            field = value;
            if (value && ShownMove is null && FindIdle()?.Animation is { } idle)
                Player.SelectKey(idle.Key);
            Refresh();
        }
    }

    public IReadOnlyList<SoundRow> Sounds { get; private set; } = [];

    /// <summary>Kliknięta animacja gra od początku, razem z dźwiękiem.</summary>
    public SoundRow? SelectedSound
    {
        get => _isFilling || ShownMove is not { } shown ? null : Sounds.FirstOrDefault(row => row.Clip == shown.Key);
        set
        {
            if (_isFilling || value is null || value.Clip == ShownMove?.Key)
                return;
            EndPlacing();
            Player.SelectKey(value.Clip);
            PlaySound();
        }
    }

    private KitSound? GameSound => ShownMove is { } animation ? _gameSounds.GetValueOrDefault((animation.Key, Retimed.Loan)) : null;
    private KitSound? ShownSound => Retimed.Sound ?? GameSound;

    public string SoundName => !HasMove ? "Wybierz animację z listy." : ShownSound is not { } sound || sound.IsSilent && sound == Retimed.Sound ? $"Animacja {ShownMove!.Name} jest cicha."
        : Retimed.Sound is { File.Length: > 0 } ? $"Animacja {ShownMove!.Name}, własne nagranie: {sound.Name}" : $"Animacja {ShownMove!.Name}, dźwięk {Describe(sound)}";

    /// <summary>Dźwięki różnych jednostek mają w grze te same nazwy, a rozróżnia je folder.</summary>
    private static string Describe(KitSound sound) => sound.Path.Length == 0 ? sound.Name : $"{sound.Name} ({Path.GetFileName(Path.GetDirectoryName(sound.Path))})";

    public bool HasSound => HasMove && ShownSound is { } sound && (!sound.IsSilent || Retimed.Sound is null);
    public bool CanSilence => HasSound;
    public bool CanReadRecording => HasMove && !_isReadingRecording;
    public bool CanResetSound => HasMove && Retimed.Sound is not null;
    public bool HasChangedSounds => HasMoves && _kit!.Look.Moves.Any(move => move.Sound is not null);
    public PlaceRow VolumeRow { get; }

    private PlaceRow CreateVolumeRow() => new("Głośność", null, "%", 0, 100, 1, (0, 100), () => (Retimed.Sound?.Volume ?? GameSound?.Volume ?? 1) * 100, value =>
    {
        // Dźwięk zapisany w samej animacji nie ma własnego pliku, więc nie ma czego skopiować z inną głośnością.
        if (!CanSetVolume)
            return;
        // Krok zmiany, która jeszcze trwa, tak samo jak przy położeniu części.
        _placeStart ??= KitWork.Read(_kit!);
        Change(_kit! with { Look = _kit.Look.WithMove(Retimed with { Sound = ShownSound! with { Volume = (float)value / 100 } }) });
        ShowView();
        ShowMove();
        _placing.Stop();
        _placing.Start();
    });

    public bool CanSetVolume => HasMove && ShownSound is { IsSilent: false };

    // Wybór z gry

    public BlockPalette SoundBlocks { get; } = new("Sound");

    /// <summary>Widać listę dźwięków z gry.</summary>
    public bool IsChoosingSound
    {
        get => field && IsVoicing && HasMove;
        set
        {
            if (value == IsChoosingSound)
                return;
            field = value;
            if (value && _soundLibrary != _library)
                SoundBlocks.Show(_soundLibrary = _library);
            Refresh();
        }
    }

    /// <summary>Dźwięk wybrany z listy od razu gra razem z animacją.</summary>
    public BlockRow? WantedSound
    {
        get => ShownSound is { Path.Length: > 0 } sound ? SoundBlocks.Rows.FirstOrDefault(row => row.Path == sound.Path) : null;
        set
        {
            if (value is not null && IsChoosingSound && value.Path != ShownSound?.Path)
                SetSound(value.Path == GameSound?.Path ? null : new(value.Name, value.Path));
        }
    }

    /// <summary>Daje animacji nagranie z dysku.</summary>
    public async void ReadRecording(string path)
    {
        if (!CanReadRecording || _workshop is not { } workshop || ShownMove is not { } animation)
            return;
        (_isReadingRecording, Result) = (true, "");
        Refresh();
        try
        {
            var content = await Task.Run(() =>
            {
                var read = File.ReadAllBytes(path);
                workshop.CheckRecording(read);
                return read;
            });
            if (_workshop == workshop && ShownMove == animation)
                SetSound(_session.Kits.AddSound(_kit!, Path.GetFileNameWithoutExtension(path), content));
        }
        catch (Exception e) when (IsDiskProblem(e))
        {
            Fail($"Nie wczytano nagrania. {e.Message}");
        }
        _isReadingRecording = false;
        Refresh();
    }

    public void Silence()
    {
        if (CanSilence)
            SetSound(GameSound is null ? null : new(Silent));
    }

    public void ResetSound()
    {
        if (CanResetSound)
            SetSound(null);
    }

    public void ResetSounds()
    {
        if (HasChangedSounds)
            SetLook(_kit!.Look with { Moves = [.. _kit.Look.Moves.Select(move => move with { Sound = null }).Where(move => !move.IsOriginal)] });
    }

    private void SetSound(KitSound? sound)
    {
        SetLook(_kit!.Look.WithMove(Retimed with { Sound = sound }));
        if (sound is not { IsSilent: true })
            PlaySound();
    }

    private void PlaySound()
    {
        Player.Time = 0;
        if (!Player.IsPlaying)
            Player.TogglePlaying();
    }

    /// <summary>Czyta w tle, jakie dźwięki mają animacje w grze.</summary>
    private async void FindSounds()
    {
        if (!IsVoicing || _workshop is not { } workshop || _askedSounds == (workshop, _kit!.Look.Moves))
            return;
        if (_askedSounds?.Workshop != workshop)
            _gameSounds.Clear();
        _askedSounds = (workshop, _kit.Look.Moves);
        var asked = _askedSounds;
        var look = _kit.Look;
        ModelAnimation[] animations = [.. _animations.Where(animation => animation is { IsEffect: false, Effect: null })];
        var known = _gameSounds.Keys.ToHashSet();
        var found = await Task.Run(() => animations.Select(animation => (animation, look.FindMove(animation.Key).Loan)).Distinct().Where(item => !known.Contains((item.animation.Key, item.Loan)))
            .Select(item => (Key: (item.animation.Key, item.Loan), Sound: workshop.FindSound(item.animation, item.Loan))).ToArray());
        if (_askedSounds != asked)
            return;
        foreach (var (key, sound) in found)
            _gameSounds[key] = sound;
        ShowSounds();
    }

    private void ShowSounds()
    {
        SoundRow[] rows = !IsVoicing ? [] : [.. _animations.Where(animation => animation is { IsEffect: false, Effect: null }).DistinctBy(animation => animation.Key).Select(animation =>
        {
            var move = _kit!.Look.FindMove(animation.Key);
            var sound = move.Sound ?? _gameSounds.GetValueOrDefault((animation.Key, move.Loan));
            return new SoundRow(animation.Key, animation.Name, $"{(sound is null ? Silent : Describe(sound))}{(move.Sound is null ? "" : ", zmieniony")}");
        })];
        if (!Sounds.SequenceEqual(rows))
            Fill(nameof(SelectedSound), nameof(Sounds), () => Sounds = rows);
        VolumeRow.Refresh();
        foreach (var name in new[] { nameof(SelectedSound), nameof(SoundName), nameof(HasSound), nameof(CanSilence), nameof(CanReadRecording), nameof(CanResetSound), nameof(HasChangedSounds), nameof(CanSetVolume), nameof(WantedSound) })
            PropertyChanged?.Invoke(this, new(name));
    }
}

/// <summary>Animacja i jej dźwięk.</summary>
internal sealed record SoundRow(string Clip, string Name, string Info)
{
    public override string ToString() => $"{Name}, {Info}";
}
