using System.Numerics;
using Shantiri.Core;
using Shantiri.Render.Models;

namespace Shantiri.Render.Sound;

/// <summary>Gra dźwięki sceny: tło, które zmienia się razem z miejscem kamery, muzykę i dźwięki obiektów, cichsze z odległością.</summary>
internal sealed class SceneVoice(ISoundPlayer player, SceneSounds sounds, Random random) : ISceneVoice
{
    // H5-Render: docs/pseudocode/sound.md §10, VA 00B6C590 (przejście) i 00B6C370 (pierwszy pojedynczy dźwięk)
    private const float FadeSeconds = 2;

    // H5-Render: docs/pseudocode/sound.md §2: gra ma 64 kanały. Badania nie mówią, co milknie, gdy ich brakuje. Tu zostaje to, co najgłośniejsze.
    private const int MaxObjects = 64;

    // Głośność w grze to liczba od 0 do 255, więc cichszych dźwięków nie słychać.
    private const float MinVolume = 1 / 255f;

    // Większy skok czasu to przewinięcie, a nie następna klatka.
    private const float MaxStep = 0.25f;

    // Kąty kamer w grze są zapisane dla takiego obrazu.
    private const float Aspect = 4 / 3f;

    private readonly List<Background> _backgrounds = [];
    private readonly List<ObjectVoice> _objects = [];
    private float? _last;
    private int _background = -1;

    // Czas muzyki i przerw liczy się tylko wtedy, gdy scena gra.
    private float _now;

    private SceneTrack? _track;
    private GameSound? _music;
    private Task<GameSound>? _reading;
    private ISoundVoice? _musicVoice;
    private float _musicPlace, _nextMusic;

    // Bez urządzenia nie gra nic, a bez pliku utworu tylko muzyka.
    private string? _failure, _musicProblem;

    public float Volume { get; set; } = 1;
    public float Speed { get; set; } = 1;
    public bool PlaysSounds { get; set; } = true;
    public bool PlaysMusic { get; set; } = true;
    public string? Problem => _failure ?? _musicProblem;

    public void Update(float seconds, SceneCamera camera)
    {
        var step = _last is { } last ? seconds - last : 0;
        _last = seconds;
        if (step is < 0 or > MaxStep)
        {
            StopObjects();
            step = 0;
        }
        _now += step;
        // Bez głośników każda próba kończy się tak samo, więc następna będzie dopiero po pauzie.
        if (PlaysSounds && _failure is null)
        {
            UpdateBackground(step, camera.Target);
            UpdateObjects(seconds, camera);
        }
        else
            StopSounds();
        if (PlaysMusic && _failure is null)
            UpdateMusic(camera.Target);
        else
            StopMusic();
    }

    public void Pause()
    {
        StopSounds();
        StopMusic();
        (_last, _failure) = (null, null);
    }

    private void StopSounds()
    {
        StopObjects();
        foreach (var background in _backgrounds)
            background.Pause();
    }

    private void StopObjects()
    {
        foreach (var item in _objects)
            item.Voice.Stop();
        _objects.Clear();
    }

    private void StopMusic()
    {
        if (_musicVoice is { } voice)
            (_musicPlace, _musicVoice) = (voice.Time, null);
        else
            return;
        voice.Stop();
    }

    private ISoundVoice Play(GameSound sound, float start, float volume, float speed)
    {
        var voice = player.Play(sound, start, volume * Volume, speed, sound.IsLooped);
        _failure ??= voice.Problem;
        return voice;
    }

    /// <summary>Tło, które ma teraz grać, przybiera, a poprzednie cichnie.</summary>
    private void UpdateBackground(float step, Vector3 center)
    {
        _background = sounds.BackgroundGrid?.FindMost(center, _background) ?? 0;
        var wanted = sounds.Backgrounds.ElementAtOrDefault(_background);
        if (wanted is not null && _backgrounds.All(item => item.Sounds != wanted))
            _backgrounds.Add(new(this, wanted, _now + FadeSeconds));
        for (var i = _backgrounds.Count - 1; i >= 0; i--)
            if (!_backgrounds[i].Update(step, _backgrounds[i].Sounds == wanted))
                _backgrounds.RemoveAt(i);
    }

    /// <summary>Jedno tło. W czasie przejścia grają dwa.</summary>
    private sealed class Background(SceneVoice scene, BackgroundSounds sounds, float nextSingle)
    {
        private ISoundVoice? _loop, _single;
        private float _gain, _loopPlace, _nextSingle = nextSingle;

        public BackgroundSounds Sounds => sounds;

        /// <returns>Fałsz, gdy tło już ucichło.</returns>
        public bool Update(float step, bool isWanted)
        {
            _gain = Math.Clamp(_gain + (isWanted ? step : -step) / FadeSeconds, 0, 1);
            if (_gain == 0 && !isWanted)
            {
                Pause();
                return false;
            }
            scene._failure ??= _loop?.Problem ?? _single?.Problem;
            if (_loop is { IsPlaying: false })
                (_loop, _loopPlace) = (null, 0);
            if (_loop is null && sounds.Loop is { } loop)
                _loop = scene.Play(loop, _loopPlace, _gain, 1);
            UpdateSingle();
            _loop?.Volume = _gain * scene.Volume;
            _single?.Volume = _gain * scene.Volume;
            return true;
        }

        private void UpdateSingle()
        {
            if (_single is { IsPlaying: false })
            {
                _single = null;
                _nextSingle = scene._now + sounds.MinPause + (sounds.MaxPause - sounds.MinPause) * scene.NextRandom();
            }
            // Założenie: pojedynczy dźwięk gra do końca także wtedy, gdy w pliku ma pętlę. Gra zgłasza wtedy błąd danych.
            if (_single is null && sounds.Singles.Count > 0 && _nextSingle < scene._now)
                _single = scene.Play(sounds.Singles[scene.NextRandom(sounds.Singles.Count)] with { IsLooped = false }, 0, _gain, 1);
        }

        public void Pause()
        {
            if (_loop is not null)
                _loopPlace = _loop.Time;
            _loop?.Stop();
            _single?.Stop();
            (_loop, _single) = (null, null);
            _nextSingle = Math.Max(_nextSingle, scene._now);
        }
    }

    private float NextRandom() => random.NextSingle();

    private int NextRandom(int count) => random.Next(count);

    // H5-Render: docs/pseudocode/sound.md §7 (głośność utworu) i §8, VA 00819C80 (następny utwór i przerwa)
    private void UpdateMusic(Vector3 center)
    {
        if (_musicProblem is not null || sounds.Tracks.Count == 0)
            return;
        if (_musicVoice is { IsPlaying: false } ended)
        {
            _failure ??= ended.Problem;
            _nextMusic = _now + (_track is { } played ? played.MinPause + Math.Max(0, played.MaxPause - played.MinPause) * NextRandom() : 0);
            (_track, _music, _musicVoice, _musicPlace) = (null, null, null, 0);
            return;
        }
        if (_track is null)
        {
            // Mapa bez utworu dla tego terenu czeka, aż kamera przejdzie na inny.
            if (_now < _nextMusic || sounds.Tracks.ElementAtOrDefault(sounds.TrackGrid?.Find(center) ?? 0) is not { } track)
                return;
            (_track, _reading) = (track, Task.Run(track.Read));
        }
        if (_reading is { IsCompleted: true } reading)
        {
            _reading = null;
            try
            {
                _music = reading.GetAwaiter().GetResult();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _musicProblem = $"Nie słychać muzyki. {e.Message}";
            }
        }
        if (_music is not { } music)
            return;
        var place = _musicVoice?.Time ?? _musicPlace;
        var gain = _track.FadeIn > 0 ? Math.Min(1, place / _track.FadeIn) : 1;
        if (_track.FadeOut > 0)
            gain = Math.Min(gain, Math.Max(0, music.Content.Duration - place) / _track.FadeOut);
        _musicVoice ??= Play(music, place, gain, 1);
        _musicVoice.Volume = gain * Volume;
    }

    private readonly record struct ObjectVoice(PlacedSound Item, int Cycle, ISoundVoice Voice);

    private void UpdateObjects(float seconds, SceneCamera camera)
    {
        if (sounds.Objects.Count == 0)
            return;
        var heard = FindHeard(seconds, camera);
        for (var i = _objects.Count - 1; i >= 0; i--)
        {
            var (item, cycle, voice) = _objects[i];
            _failure ??= voice.Problem;
            var isHeard = heard.TryGetValue(item, out var now);
            // Dźwięk bez pętli gra do końca także wtedy, gdy jego animacja zaczęła się już od nowa.
            if (!isHeard && item.Sound.IsLooped || !voice.IsPlaying && now.Cycle != cycle)
            {
                voice.Stop();
                _objects.RemoveAt(i);
                continue;
            }
            (voice.Volume, voice.Pan, voice.Speed) = (now.Volume * Volume, now.Pan, Speed);
            if (now.Cycle == cycle)
                heard.Remove(item);
        }
        foreach (var (item, (volume, pan, cycle, start)) in heard)
        {
            if (item.Sound.FindPlace(start) is not { } place)
                continue;
            var voice = Play(item.Sound, place, volume, Speed);
            voice.Pan = pan;
            _objects.Add(new(item, cycle, voice));
        }
    }

    private Dictionary<PlacedSound, (float Volume, float Pan, int Cycle, float Start)> FindHeard(float seconds, SceneCamera camera)
    {
        var view = ViewTransform.Create(camera, camera.Target, 1, Aspect);
        var found = new List<(PlacedSound Item, float Volume, float Pan, int Cycle, float Start)>();
        foreach (var item in sounds.Objects)
        {
            var start = seconds - item.Delay;
            if (start < 0)
                continue;
            var (volume, pan) = item.Sound.IsPlaced ? Hear(item.Sound, item.Place + (item.Route?.Find(seconds) ?? default), view) : (1, 0);
            if (volume * item.Sound.Volume < MinVolume)
                continue;
            var repeats = item is { Sound.IsLooped: false, Period: > 0 };
            found.Add((item, volume, pan, repeats ? (int)(start / item.Period) : 0, repeats ? start % item.Period : start));
        }
        return found.OrderByDescending(item => item.Volume * item.Item.Sound.Volume).Take(MaxObjects)
            .ToDictionary(item => item.Item, item => (item.Volume, item.Pan, item.Cycle, item.Start), (IEqualityComparer<PlacedSound>)ReferenceEqualityComparer.Instance);
    }

    /// <summary>Jak głośno i z której strony słychać dźwięk z tego miejsca.</summary>
    // Odległość liczy się w układzie ekranu, więc dźwięk przy krawędzi obrazu jest dalej niż ten na środku.
    // H5-Render: docs/pseudocode/sound-code.md §5 (układ ekranu); §11 rada 2
    // Założenie: tak jak w opisie biblioteki FMOD, głośność maleje odwrotnie do odległości i przestaje maleć przy MaxDistance.
    // Granicę równą zeru program pomija, a bez MinDistance liczy od jednej jednostki, czyli od wartości początkowej FMOD.
    internal static (float Volume, float Pan) Hear(GameSound sound, Vector3 place, ViewTransform view)
    {
        var point = new Vector4(place, 1);
        var heard = new Vector3(2 * Vector4.Dot(view.Rows[0], point), 2 * Vector4.Dot(view.Rows[1], point), Vector4.Dot(view.Rows[3], point));
        var distance = heard.Length();
        var least = sound.MinDistance > 0 ? sound.MinDistance : 1;
        var most = sound.MaxDistance > 0 ? Math.Max(least, sound.MaxDistance) : float.MaxValue;
        // Tuż przy kamerze nie widać, z której strony jest dźwięk, więc słychać go ze środka.
        return (least / Math.Clamp(distance, least, most), heard.X / Math.Max(distance, least));
    }
}
