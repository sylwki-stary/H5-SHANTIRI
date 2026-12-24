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

/// <summary>Odtwarza animacje modelu: lista, zegar i bieżąca poza.</summary>
internal sealed class AnimationPlayer(IAnimator? animator) : INotifyPropertyChanged
{
    private static readonly AnimationChoice None = new((ModelAnimation?)null);

    private IResourceLibrary? _library;
    private ModelContent? _model;
    private AnimationContent? _content;
    private PlaybackClock _clock = new();
    private long _lastTick;
    private bool _isTicking;
    private int _load;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Podaje klocki, które mają grać zamiast efektu z gry. Null, gdy gra efekt z gry.</summary>
    public Func<ModelAnimation, IReadOnlyList<EffectPart>>? FindParts { get; init; }

    public IReadOnlyList<AnimationChoice> Choices { get; private set; } = [];
    public bool HasChoices => Choices.Count > 0;

    /// <summary>Czy da się tu dodać efekt. Gra czyta go z animacji postaci, a z ruchu modelu w efekcie nie. Scen projektant nie składa.</summary>
    // H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B766D0
    public bool TakesEffects => _model?.Scene is null && Choices.Any(choice => choice.Animation is { Effect: null, IsEffect: false });

    /// <summary>Dlaczego lista jest pusta.</summary>
    public string EmptyText { get; private set; } = "";

    public AnimationChoice? Selected
    {
        get;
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

    /// <summary>Koniec paska przewijania. Bez animacji pasek też musi mieć długość, żeby stał na początku.</summary>
    public float Duration => CanPlay ? _clock.Duration : 1;
    public string TimeText => CanPlay ? $"{_clock.Time:0.00} z {_clock.Duration:0.00} s" : "";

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
        }
    }

    /// <summary>Użytkownik trzyma pasek przewijania, więc zegar czeka.</summary>
    public bool IsHeld { get; set; }

    /// <summary>Zmienia model i listę jego animacji.</summary>
    /// <param name="wanted">Animacja, która ma zagrać od razu, o ile jest na liście.</param>
    public void Show(IResourceLibrary? library, ModelContent? model, IReadOnlyList<ModelAnimation> animations, AnimationChoice? wanted)
    {
        (_library, _model) = (library, model);
        Choices = animations.Count == 0 ? [] : 
        [
            .. model is { Parts.Count: 0 } ? [] : (AnimationChoice[])[None], // Efekt otwarty osobno poza swoim przebiegiem nie ma czego pokazać.
            .. animations.Select(animation => new AnimationChoice(animation)),
        ];
        EmptyText = model is null ? "" : library is { HasLinks: false }
            ? "Nie znaleziono animacji tego obiektu. Gdy skończy się odczyt powiązań, program poszuka ich też w postaciach i efektach, które używają tego modelu."
            : "Nie znaleziono animacji tego obiektu ani postaci lub efektu, które go poruszają.";
        Selected = Choices.FirstOrDefault(choice => wanted is not null && (choice.Name, choice.Source) == (wanted.Name, wanted.Source)) ?? Choices.FirstOrDefault() ?? None;
        Load(Selected);
        // Pole wyboru, które dostało nową listę, zgubiło zaznaczenie.
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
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
    }

    private async void Load(AnimationChoice choice, bool keepsPlace = false)
    {
        var load = ++_load;
        if (!keepsPlace)
        {
            (_content, _clock, Pose, Facts, Problem) = (null, new(), null, "", "");
            SetPlaying(false);
            PropertyChanged?.Invoke(this, new(null));
        }
        if (choice.Animation is not { } animation || _library is not { } library || _model is not { } model)
            return;

        AnimationContent? content = null;
        var problem = "";
        var parts = FindParts?.Invoke(animation);
        try
        {
            content = await Task.Run(() => library.ReadAnimation(animation, parts));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = $"Nie da się odtworzyć animacji {choice.Name}. {e.Message}";
        }
        if (load != _load)
            return; // W tym czasie wybrano co innego albo znowu zmieniono klocki.

        _content = content;
        if (content is not null)
        {
            if (!keepsPlace)
                _clock = new() { Duration = content.Clip.Duration, IsLooped = IsLooped };
            SetClockSpeed();
            Facts = string.Join('\n',
            [
                .. content.MovementSpeed == 0 ? [] : (string[])[$"Model idzie w miejscu. W grze przesuwa się o {content.MovementSpeed * content.SpeedFactor:0.##} na sekundę."],
                .. content.Clip.Markers.Count == 0 ? [] : (string[])["Znaczniki: "
                    + string.Join(", ", content.Clip.Markers.Select(marker => $"{marker.Text} {marker.Time:0.00} s"))],
            ]);
            problem = string.Join('\n', content.Problems.Concat(FindProblems(model, content.Clip)));
        }
        Problem = problem;
        ShowTime();
        if (!keepsPlace || content is null)
            SetPlaying(content is not null);
        PropertyChanged?.Invoke(this, new(null));
    }

    private static IEnumerable<string> FindProblems(ModelContent model, ClipContent clip)
    {
        if (model.Parts.Count == 0)
            yield break;
        if (model.Skeleton is not { } skeleton)
            yield return "Model nie ma szkieletu, więc animacja go nie porusza.";
        else if (model.Parts.All(part => part.Mesh.Skin.Length == 0))
            yield return "Siatka modelu nie jest połączona z kośćmi, więc animacja jej nie porusza.";
        else if (!clip.Tracks.Select(track => track.Bone).Intersect(skeleton.Bones.Select(bone => bone.Name)).Any())
            yield return "Klip nie ma ruchu dla żadnej kości tego modelu.";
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
        if (!_clock.Advance((float)elapsed.TotalSeconds))
            SetPlaying(false);
        ShowTime();
    }

    private void ShowTime()
    {
        Pose = _content is { } content && _model is { } model ? animator?.GetPose(model, content, _clock.Time, _clock.Repeats * _clock.Duration) : null;
        PropertyChanged?.Invoke(this, new(nameof(Pose)));
        PropertyChanged?.Invoke(this, new(nameof(Time)));
        PropertyChanged?.Invoke(this, new(nameof(TimeText)));
    }
}
