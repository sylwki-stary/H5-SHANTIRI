using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Animacja na liście. Pierwsza pozycja listy to brak animacji.</summary>
internal sealed record AnimationChoice(ModelAnimation? Animation)
{
    public string Name => Animation?.Name ?? "Bez animacji";
    public string Source => Animation?.Source ?? "Poza z siatki";
    public string? Path => Animation?.Field.Link?.Path;

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}, {Source}";
}

/// <summary>Tempo do wyboru.</summary>
internal sealed record SpeedChoice(float Value)
{
    public static SpeedChoice[] All { get; } = [new(0.1f), new(0.25f), new(0.5f), new(1), new(1.5f), new(2)];

    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => $"{Value:0.##}×";
}

/// <summary>Odtwarza animacje modelu: lista, zegar, bieżąca poza i dźwięk.</summary>
internal sealed class AnimationPlayer : INotifyPropertyChanged
{
    private static readonly AnimationChoice None = new((ModelAnimation?)null);

    private readonly CoreSession _session;
    private IResourceLibrary? _library;
    private ModelContent? _model;
    private AnimationContent? _content;
    private PlaybackClock _clock = new();
    private long _lastTick;
    private bool _isTicking;
    private int _load;
    private bool _keepsPlace, _isFilling;
    private ISoundVoice? _voice;

    public AnimationPlayer(CoreSession session)
    {
        _session = session;
        Scene = new(session);
        Scene.PropertyChanged += (_, _) =>
        {
            PropertyChanged?.Invoke(this, new(nameof(HasSound)));
            PropertyChanged?.Invoke(this, new(nameof(HasMusic)));
            PropertyChanged?.Invoke(this, new(nameof(HasVolume)));
        };
        PropertyChangedEventManager.AddHandler(session, FollowSession, ""); // Zamknięta karta nie może zostać w pamięci.
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Podaje klocki, które mają grać zamiast efektu z gry. Null, gdy gra efekt z gry.</summary>
    public Func<ModelAnimation, IReadOnlyList<EffectPart>>? FindParts { get; init; }

    /// <summary>Czyta animację inaczej niż prosto z gry, na przykład z efektami części. Null z tej funkcji oznacza zwykły odczyt.</summary>
    public Func<ModelAnimation, Func<AnimationContent>?>? FindReader { get; init; }

    public IReadOnlyList<AnimationChoice> Choices { get; private set; } = [];
    public bool HasChoices => Choices.Count > 0;

    /// <summary>Czy da się tu dodać efekt. Gra czyta go z animacji postaci, a z ruchu modelu w efekcie nie. Scen projektant nie składa.</summary>
    // H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B766D0
    public bool TakesEffects => _model?.Scene is null && Choices.Any(choice => choice.Animation is { Effect: null, IsEffect: false });

    /// <summary>Dlaczego lista jest pusta.</summary>
    public string EmptyText { get; private set; } = "";

    public AnimationChoice? Selected
    {
        get => _isFilling ? null : field;
        set
        {
            // Przy wymianie listy pole wyboru zgłasza na chwilę brak wyboru.
            if (value is null || value == field)
                return;
            field = value;
            Load(value);
        }
    }

    /// <summary>Poza w bieżącej chwili albo null, gdy model stoi tak, jak w siatce.</summary>
    public ModelPose? Pose { get; private set; }
    public bool CanPlay => _content is not null;
    public bool IsPlaying { get; private set; }
    public string PlayText => IsPlaying ? "Pauza" : "Odtwórz";

    /// <summary>Efekt, w którym gra wybrany model, albo null.</summary>
    public string? Effect => Selected?.Animation?.Effect?.Path;
    public bool HasEffect => Effect is not null;

    /// <summary>Czy scena ma kamerę nagraną w grze.</summary>
    public bool HasFlight => _content?.Flight is not null;

    /// <summary>Tło, muzyka i dźwięki obiektów, gdy modelem jest scena.</summary>
    public SceneSoundtrack Scene { get; }

    /// <summary>Czy wybrana animacja albo scena ma dźwięk.</summary>
    public bool HasSound => _content?.Sound is not null || CanPlay && Scene.HasSounds;
    public bool HasMusic => CanPlay && Scene.HasMusic;
    public bool HasVolume => HasSound || HasMusic;

    public bool PlaysMusic
    {
        get => _session.SceneMusic;
        set => _session.SceneMusic = value;
    }

    public bool PlaysSound
    {
        get => _session.AnimationSounds;
        set => _session.AnimationSounds = value;
    }

    public float Volume
    {
        get => _session.SoundVolume;
        set => _session.SoundVolume = value;
    }

    /// <summary>Koniec paska przewijania. Bez animacji pasek też musi mieć długość, żeby stał na początku.</summary>
    public float Duration => CanPlay ? _clock.Duration : 1;
    public string TimeText => CanPlay ? $"{_clock.Time:0.00} z {_clock.Duration:0.00} s" : "";

    /// <summary>Ile sekund gra już animacja, licząc zwykłym zegarem, a nie czasem klipu.</summary>
    public float Elapsed => (_clock.Repeats * _clock.Duration + _clock.Time) / (_content is { SpeedFactor: > 0 and var speed } ? speed : 1);

    /// <summary>Znaczniki zapisane w klipie, na przykład chwila trafienia, i prędkość ruchu.</summary>
    public string Facts { get; private set; } = "";
    public string Problem { get; private set; } = "";

    /// <summary>Miejsce w klipie w sekundach. Ustawia je pasek przewijania.</summary>
    public float Time
    {
        get => _clock.Time;
        set
        {
            if (value == _clock.Time)
                return;
            _clock.Time = value;
            ShowTime();
            StartSound();
        }
    }

    public bool IsLooped
    {
        get;
        set
        {
            field = value;
            _clock.IsLooped = value;
        }
    } = true;

    public SpeedChoice Speed
    {
        get;
        set
        {
            if (value is null)
                return;
            field = value;
            SetClockSpeed();
            if (_voice is { } voice)
                voice.Speed = value.Value;
        }
    } = SpeedChoice.All.First(speed => speed.Value == 1);

    /// <summary>Czy podgląd jest na ekranie. Poza nim animacja czeka.</summary>
    public bool IsVisible
    {
        get;
        set
        {
            field = value;
            UpdateTicking();
            StartSound();
        }
    }

    /// <summary>Użytkownik trzyma pasek przewijania, więc zegar czeka.</summary>
    public bool IsHeld
    {
        get;
        set
        {
            field = value;
            StartSound();
        }
    }

    /// <summary>Zmienia model i listę jego animacji.</summary>
    /// <param name="wanted">Animacja, która ma zagrać od razu, o ile jest na liście.</param>
    /// <param name="isSame">To ten sam model po zmianach, więc jego animacja idzie dalej od tego samego miejsca.</param>
    public void Show(IResourceLibrary? library, ModelContent? model, IReadOnlyList<ModelAnimation> animations, AnimationChoice? wanted, bool isSame = false)
    {
        _keepsPlace = isSame && _content is not null && wanted is not null && Selected is { } shown && (shown.Name, shown.Source) == (wanted.Name, wanted.Source);
        (_library, _model) = (library, model);
        Scene.Show(library, model?.Scene);
        // Pole wyboru gubi na stałe zaznaczenie, które dostało, zanim ma jego pozycję. Dlatego najpierw je oddaje, a dostaje na końcu.
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
        Choices = animations.Count == 0 ? [] : 
        [
            .. model is { Parts.Count: 0 } ? [] : (AnimationChoice[])[None], // Efekt otwarty osobno poza swoim przebiegiem nie ma czego pokazać.
            .. animations.Select(animation => new AnimationChoice(animation)),
        ];
        PropertyChanged?.Invoke(this, new(nameof(Choices)));
        _isFilling = false;
        EmptyText = model is null ? "" : library is { HasLinks: false }
            ? "Nie znaleziono animacji tego obiektu. Gdy skończy się odczyt powiązań, program poszuka ich też w postaciach i efektach, które używają tego modelu."
            : "Nie znaleziono animacji tego obiektu ani postaci lub efektu, które go poruszają.";
        Selected = Choices.FirstOrDefault(choice => wanted is not null && (choice.Name, choice.Source) == (wanted.Name, wanted.Source)) ?? Choices.FirstOrDefault() ?? None;
        Load(Selected);
        _keepsPlace = false;
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
    }

    /// <summary>Podmienia model na inny z tym samym szkieletem. Animacja gra dalej bez czytania jej od nowa.</summary>
    /// <param name="content">Wybrana animacja po zmianach albo null, gdy zostaje ta sama.</param>
    public void Swap(ModelContent model, AnimationContent? content = null)
    {
        _model = model;
        if (content is null || Selected?.Animation is not { } animation)
        {
            ShowTime();
            return;
        }
        _load++; // Odczyt, który jeszcze trwa, dotyczy poprzedniego stanu.
        var isFirst = _content is null;
        var hasOtherSound = _content?.Sound != content.Sound;
        Put(content, animation, "", keepsPlace: !isFirst);
        if (isFirst)
            SetPlaying(true);
        if (isFirst || hasOtherSound)
            StartSound();
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Zaznacza animację z tego pliku, jeśli jest na liście.</summary>
    public void SelectFile(string path) =>
        Selected = Choices.FirstOrDefault(choice => string.Equals(choice.Path, path, StringComparison.OrdinalIgnoreCase)) ?? Selected;

    /// <summary>Zaznacza animację o tym kluczu, jeśli jest na liście.</summary>
    public void SelectKey(string key) =>
        Selected = Choices.FirstOrDefault(choice => string.Equals(choice.Animation?.Key, key, StringComparison.OrdinalIgnoreCase)) ?? Selected;

    /// <summary>Czyta wybraną animację jeszcze raz, bo zmieniły się jej klocki. Odtwarzanie idzie dalej od tego samego miejsca.</summary>
    public void Refresh()
    {
        if (Selected is { } choice)
            Load(choice, keepsPlace: _content is not null);
    }

    public void TogglePlaying()
    {
        // Po dojściu do końca bez pętli odtwarzanie zaczyna się od nowa.
        if (!IsPlaying && !IsLooped && _clock.Time >= _clock.Duration)
            Time = 0;
        SetPlaying(!IsPlaying && CanPlay);
        StartSound();
    }

    public void Pause()
    {
        SetPlaying(false);
        StartSound();
    }

    private async void Load(AnimationChoice choice, bool keepsPlace = false)
    {
        var load = ++_load;
        keepsPlace |= _keepsPlace;
        if (!keepsPlace)
        {
            (_content, _clock, Pose, Facts, Problem) = (null, new(), null, "", "");
            SetPlaying(false);
            StartSound();
            PropertyChanged?.Invoke(this, new(null));
        }
        if (choice.Animation is not { } animation || _library is not { } library || _model is null)
            return;

        AnimationContent? content = null;
        var problem = "";
        var parts = FindParts?.Invoke(animation);
        var read = FindReader?.Invoke(animation) ?? (() => library.ReadAnimation(animation, parts));
        try
        {
            content = await Task.Run(read);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = $"Nie da się odtworzyć animacji {choice.Name}. {e.Message}";
        }
        if (load != _load)
            return; // W tym czasie wybrano co innego albo znowu zmieniono klocki.

        Put(content, animation, problem, keepsPlace);
        if (!keepsPlace || content is null)
            SetPlaying(content is not null);
        StartSound();
        PropertyChanged?.Invoke(this, new(null));
    }

    private void Put(AnimationContent? content, ModelAnimation animation, string problem, bool keepsPlace)
    {
        _content = content;
        if (content is not null)
        {
            if (!keepsPlace || _clock.Duration != content.Clip.Duration)
                _clock = new() { Duration = content.Clip.Duration, IsLooped = IsLooped, Time = keepsPlace ? _clock.Time : 0 };
            SetClockSpeed();
            Facts = string.Join('\n',
            [
                .. content.MovementSpeed == 0 ? [] : (string[])[$"Model idzie w miejscu. W grze przesuwa się o {content.MovementSpeed * content.SpeedFactor:0.##} na sekundę."],
                .. content.Clip.Markers.Count == 0 ? [] : (string[])["Znaczniki: "
                    + string.Join(", ", content.Clip.Markers.Select(marker => $"{marker.Text} {marker.Time:0.00} s"))],
                .. content.Sound is not { } sound ? [] : (string[])[$"Dźwięk: {sound.Content.Duration:0.00} s{(sound.IsLooped ? ", w pętli" : "")}"],
            ]);
            problem = string.Join('\n', content.Problems.Concat(content.FindMismatch(_model!, animation)));
        }
        Problem = problem;
        ShowTime();
    }

    /// <summary>
    /// Zaczyna dźwięk od miejsca, w którym jest animacja, a gdy ma być cisza, tylko zatrzymuje poprzedni. Dźwięk idzie zwykłym zegarem,
    /// także wtedy, gdy gra przyspiesza sam klip. Tempo wybrane w podglądzie zwalnia oba.
    /// </summary>
    // H5-Render: docs/pseudocode/sound.md §11, VA 00B1A260
    private void StartSound()
    {
        _voice?.Stop();
        _voice = null;
        if (!IsPlaying || !IsVisible || IsHeld)
            Scene.Pause();
        if (IsPlaying && IsVisible && !IsHeld && PlaysSound && _content is { Sound: { } sound } content
            && sound.FindPlace(content.SpeedFactor > 0 ? _clock.Time / content.SpeedFactor : 0) is { } place)
            _voice = _session.Sounds?.Play(sound, place, Volume, Speed.Value, sound.IsLooped);
    }

    private void FollowSession(object? sender, PropertyChangedEventArgs e)
    {
        // Oba widoki z animacją mają wspólne ustawienia dźwięku.
        if (e.PropertyName is not (nameof(CoreSession.AnimationSounds) or nameof(CoreSession.SoundVolume) or nameof(CoreSession.SceneMusic)))
            return;
        PropertyChanged?.Invoke(this, new(nameof(PlaysMusic)));
        PropertyChanged?.Invoke(this, new(nameof(PlaysSound)));
        PropertyChanged?.Invoke(this, new(nameof(Volume)));
        if (e.PropertyName == nameof(CoreSession.AnimationSounds))
            StartSound();
        else if (_voice is { } voice)
            voice.Volume = _session.SoundVolume;
    }

    private void SetClockSpeed() => _clock.Speed = Speed.Value * (_content?.SpeedFactor ?? 1);

    private void SetPlaying(bool playing)
    {
        IsPlaying = playing;
        UpdateTicking();
        PropertyChanged?.Invoke(this, new(nameof(IsPlaying)));
        PropertyChanged?.Invoke(this, new(nameof(PlayText)));
    }

    private void UpdateTicking()
    {
        var ticks = IsPlaying && IsVisible;
        if (ticks == _isTicking)
            return;
        _isTicking = ticks;
        _lastTick = Stopwatch.GetTimestamp();
        if (ticks)
            CompositionTarget.Rendering += Tick;
        else
            CompositionTarget.Rendering -= Tick;
    }

    private void Tick(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_lastTick, now);
        _lastTick = now;
        if (IsHeld)
            return;
        var repeats = _clock.Repeats;
        if (!_clock.Advance((float)elapsed.TotalSeconds))
        {
            SetPlaying(false);
            Scene.Pause();
            // Zapętlony dźwięk kończy się z animacją, a zwykły gra do swojego końca.
            if (_content?.Sound is { IsLooped: true })
                StartSound();
        }
        else if (repeats != _clock.Repeats && _content?.Sound is { IsLooped: false })
            StartSound(); // Założenie: każde powtórzenie w podglądzie to dla dźwięku nowa animacja.
        ShowTime();
    }

    private void ShowTime()
    {
        if (IsPlaying && IsVisible && !IsHeld)
            Scene.Update(_clock.Repeats * _clock.Duration + _clock.Time, Speed.Value);
        Pose = _content is { } content && _model is { } model ? _session.Animator?.GetPose(model, content, _clock.Time, _clock.Repeats * _clock.Duration) : null;
        PropertyChanged?.Invoke(this, new(nameof(Pose)));
        PropertyChanged?.Invoke(this, new(nameof(Time)));
        PropertyChanged?.Invoke(this, new(nameof(TimeText)));
    }
}
