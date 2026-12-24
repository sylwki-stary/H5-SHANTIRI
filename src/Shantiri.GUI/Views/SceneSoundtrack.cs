using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Dźwięki sceny w podglądzie: czyta je w tle, a potem gra razem z zegarem animacji i kamerą.</summary>
internal sealed class SceneSoundtrack(CoreSession session) : INotifyPropertyChanged
{
    private SceneContent? _scene;
    private SceneSounds? _sounds;
    private ISceneVoice? _voice;
    private string? _shownProblem;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Podaje kamerę podglądu. Bez niej sceny nie słychać.</summary>
    public Func<SceneCamera>? FindCamera { get; set; }

    public bool HasSounds => _sounds is { HasSounds: true };
    public bool HasMusic => _sounds is { Tracks.Count: > 0 };
    public string Problem => string.Join('\n', [.. _sounds?.Problems ?? [], .. _shownProblem is { } problem ? [problem] : (string[])[]]);

    /// <summary>Zmienia scenę. Dźwięki dochodzą po chwili, gdy scenę już widać.</summary>
    public async void Show(IResourceLibrary? library, SceneContent? scene)
    {
        if (ReferenceEquals(scene, _scene))
            return;
        Pause();
        (_scene, _sounds, _voice, _shownProblem) = (scene, null, null, null);
        PropertyChanged?.Invoke(this, new(null));
        if (library is null || scene is null || FindCamera is null || session.Sounds is not { } player)
            return;
        var sounds = await Task.Run(() => library.ReadSceneSounds(scene));
        if (!ReferenceEquals(scene, _scene))
            return; // W tym czasie otwarto co innego.
        (_sounds, _voice) = (sounds, player.Play(sounds));
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <param name="seconds">Sekundy od początku sceny.</param>
    public void Update(float seconds, float speed)
    {
        if (_voice is not { } voice || FindCamera is not { } findCamera)
            return;
        (voice.Volume, voice.Speed, voice.PlaysSounds, voice.PlaysMusic) = (session.SoundVolume, speed, session.AnimationSounds, session.SceneMusic);
        voice.Update(seconds, findCamera());
        if (voice.Problem == _shownProblem)
            return;
        _shownProblem = voice.Problem;
        PropertyChanged?.Invoke(this, new(nameof(Problem)));
    }

    public void Pause() => _voice?.Pause();
}
