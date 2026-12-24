using System.ComponentModel;
using System.Windows.Media;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Odsłuch jednego dźwięku: odtwarzanie, miejsce, pętla i głośność. Pokazuje go <see cref="SoundPanel"/>.</summary>
internal sealed class SoundPreview : INotifyPropertyChanged
{
    private const int PeakCount = 400;

    private readonly CoreSession _session;
    private GameSound? _sound;
    private ISoundVoice? _voice;
    private float _time;
    private bool _isTicking;

    public SoundPreview(CoreSession session)
    {
        _session = session;
        PropertyChangedEventManager.AddHandler(session, FollowVolume, nameof(CoreSession.SoundVolume)); // Zamknięta karta nie może zostać w pamięci.
    }

    private void FollowVolume(object? sender, PropertyChangedEventArgs e)
    {
        if (_voice is { } voice)
            voice.Volume = _session.SoundVolume;
        PropertyChanged?.Invoke(this, new(nameof(Volume)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool HasSound => _sound is not null;
    public bool IsPlaying => _voice is not null;
    public string PlayText => IsPlaying ? "Pauza" : "Odtwórz";
    public float Duration => _sound?.Content.Duration ?? 1;
    public string TimeText => HasSound ? $"{FormatTime(_time)} z {FormatTime(Duration)}" : "";
    public string Problem { get; private set; } = "";

    /// <summary>Największe wychylenie w kolejnych odcinkach dźwięku, od 0 do 1.</summary>
    public IReadOnlyList<float> Peaks { get; private set; } = [];

    /// <summary>Miejsce w sekundach. Ustawia je pasek przewijania.</summary>
    public float Time
    {
        get => _time;
        set
        {
            if (value == _time)
                return;
            _time = value;
            // Przy przeciąganiu paska dźwięk idzie za ręką.
            if (IsPlaying)
                Start();
            NotifyTime();
        }
    }

    public bool IsLooped
    {
        get;
        set
        {
            field = value;
            if (_voice is { } voice)
                voice.IsLooped = value;
            PropertyChanged?.Invoke(this, new(nameof(IsLooped)));
        }
    }

    public float Volume
    {
        get => _session.SoundVolume;
        set => _session.SoundVolume = value;
    }

    /// <summary>Zmienia dźwięk. Ten sam obiekt gra dalej.</summary>
    public void Show(GameSound? sound)
    {
        if (ReferenceEquals(sound, _sound))
            return;
        Stop();
        (_sound, _time, Problem, IsLooped) = (sound, 0, "", sound is { IsLooped: true });
        Peaks = sound is null ? [] : FindPeaks(sound.Content);
        PropertyChanged?.Invoke(this, new(null));
    }

    public void TogglePlaying()
    {
        if (IsPlaying)
            Stop();
        else if (_sound is not null)
        {
            if (_time >= Duration)
                _time = 0;
            Start();
        }
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Stop()
    {
        _voice?.Stop();
        _voice = null;
        UpdateTicking();
        NotifyPlaying();
    }

    public static string FormatTime(float seconds) => seconds < 60 ? $"{seconds:0.00} s" : $"{(int)seconds / 60}:{(int)seconds % 60:00}";

    private void Start()
    {
        _voice?.Stop();
        Problem = "";
        _voice = _sound is { } sound ? _session.Sounds?.Play(sound, _time, Volume, 1, IsLooped) : null;
        UpdateTicking();
        NotifyPlaying();
    }

    private void UpdateTicking()
    {
        if (IsPlaying == _isTicking)
            return;
        _isTicking = IsPlaying;
        if (_isTicking)
            CompositionTarget.Rendering += Tick;
        else
            CompositionTarget.Rendering -= Tick;
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_voice is not { } voice)
            return;
        if (voice.IsPlaying)
            _time = Math.Min(voice.Time, Duration);
        else
        {
            // Po dojściu do końca pasek zostaje na końcu, a po błędzie w miejscu startu.
            (_time, Problem) = (voice.Problem is null ? Duration : _time, voice.Problem ?? "");
            Stop();
            PropertyChanged?.Invoke(this, new(nameof(Problem)));
        }
        NotifyTime();
    }

    private void NotifyPlaying()
    {
        PropertyChanged?.Invoke(this, new(nameof(IsPlaying)));
        PropertyChanged?.Invoke(this, new(nameof(PlayText)));
    }

    private void NotifyTime()
    {
        PropertyChanged?.Invoke(this, new(nameof(Time)));
        PropertyChanged?.Invoke(this, new(nameof(TimeText)));
    }

    private static float[] FindPeaks(SoundContent content)
    {
        var samples = content.Samples;
        var peaks = new float[Math.Min(PeakCount, content.Length)];
        for (var i = 0; i < peaks.Length; i++)
        {
            var (from, to) = ((int)((long)samples.Length * i / peaks.Length), (int)((long)samples.Length * (i + 1) / peaks.Length));
            var highest = 0;
            for (var at = from; at < to; at++)
                highest = Math.Max(highest, Math.Abs((int)samples[at]));
            peaks[i] = highest / 32768f;
        }
        return peaks;
    }
}
