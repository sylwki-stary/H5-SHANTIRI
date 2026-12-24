namespace Shantiri.Core;

/// <summary>Odczytany plik dźwięku.</summary>
/// <param name="Rate">Próbek na sekundę w każdym kanale.</param>
/// <param name="Samples">Kanały na zmianę: lewy, prawy, lewy…</param>
/// <param name="Format">Nazwa formatu dla użytkownika.</param>
public sealed record SoundContent(int Channels, int Rate, short[] Samples, string Format) : ResourceContent
{
    /// <summary>Liczba próbek w jednym kanale.</summary>
    public int Length => Samples.Length / Channels;

    /// <summary>Czas trwania w sekundach.</summary>
    public float Duration => (float)Length / Rate;
}

/// <summary>Dźwięk razem z ustawieniami z jego obiektu.</summary>
/// <param name="Path">Plik z próbkami: ścieżka w grze, a dla muzyki na dysku.</param>
/// <param name="Volume">Głośność zapisana w grze, od 0 do 1.</param>
public sealed record GameSound(string Path, SoundContent Content, bool IsLooped = false, float Volume = 1)
{
    /// <summary>Po dojściu do <see cref="LoopEnd"/> pętla wraca do tej próbki.</summary>
    public int LoopStart { get; init; }

    /// <summary>Zero, gdy pętla obejmuje cały dźwięk.</summary>
    public int LoopEnd { get; init; }

    /// <summary>Czy dźwięk cichnie z odległością od kamery.</summary>
    public bool IsPlaced { get; init; }

    /// <summary>Do tej odległości dźwięk ma pełną głośność.</summary>
    public float MinDistance { get; init; }

    /// <summary>Od tej odległości dźwięk już bardziej nie cichnie. Zero, gdy takiej granicy nie ma.</summary>
    public float MaxDistance { get; init; }

    /// <summary>Miejsce w dźwięku, gdy animacja, do której należy, jest w podanej chwili. Null, gdy dźwięk już się skończył.</summary>
    /// <param name="seconds">Czas od początku animacji, zwykłym zegarem.</param>
    // H5-Render: docs/pseudocode/sound.md §5, VA 00D04A20: spóźnienie poniżej 50 ms się nie liczy.
    public float? FindPlace(float seconds)
    {
        const float unnoticed = 0.05f;
        return seconds < unnoticed ? 0
            : seconds < Content.Duration ? seconds
            : IsLooped && Content.Length > 0 ? seconds % Content.Duration : null;
    }
}

/// <summary>Odtwarza dźwięki. Implementuje go moduł Render.</summary>
public interface ISoundPlayer
{
    /// <summary>Zaczyna odtwarzanie i od razu wraca. Kilka dźwięków może grać naraz.</summary>
    /// <param name="start">Od której sekundy.</param>
    /// <param name="isLooped">Zastępuje ustawienie z gry.</param>
    ISoundVoice Play(GameSound sound, float start, float volume, float speed, bool isLooped);

    /// <summary>Przygotowuje dźwięki sceny. Słychać je dopiero po <see cref="ISceneVoice.Update"/>.</summary>
    ISceneVoice Play(SceneSounds sounds);
}

/// <summary>Jeden grający dźwięk.</summary>
public interface ISoundVoice
{
    bool IsPlaying { get; }

    /// <summary>Dlaczego nic nie słychać, na przykład brak głośników, albo null.</summary>
    string? Problem { get; }

    /// <summary>Miejsce w dźwięku w sekundach.</summary>
    float Time { get; }

    /// <summary>Od 0 do 1. Mnoży głośność zapisaną w grze.</summary>
    float Volume { get; set; }

    /// <summary>Tempo. Razem z nim zmienia się wysokość dźwięku, jak na taśmie.</summary>
    float Speed { get; set; }
    bool IsLooped { get; set; }

    /// <summary>Z której strony słychać dźwięk: -1 z lewej, 0 ze środka, 1 z prawej.</summary>
    float Pan { get; set; }

    void Stop();
}

/// <summary>Grające dźwięki sceny: tło, muzyka i dźwięki obiektów. Wołaj z jednego wątku.</summary>
public interface ISceneVoice
{
    /// <summary>Od 0 do 1.</summary>
    float Volume { get; set; }

    /// <summary>Tempo dźwięków obiektów, takie samo jak tempo ich animacji.</summary>
    float Speed { get; set; }
    bool PlaysSounds { get; set; }
    bool PlaysMusic { get; set; }

    /// <summary>Dlaczego czegoś nie słychać, albo null.</summary>
    string? Problem { get; }

    /// <summary>Dopasowuje dźwięki do chwili i do miejsca kamery. Wołaj w każdej klatce, dopóki scena gra.</summary>
    /// <param name="seconds">Sekundy od początku sceny.</param>
    void Update(float seconds, SceneCamera camera);

    /// <summary>Ucisza wszystko. Następne <see cref="Update"/> gra dalej od tego samego miejsca.</summary>
    void Pause();
}
