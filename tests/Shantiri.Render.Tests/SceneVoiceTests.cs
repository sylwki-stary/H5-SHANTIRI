using System.Numerics;
using Shantiri.Core;
using Shantiri.Render.Models;
using Shantiri.Render.Sound;
using Xunit;

namespace Shantiri.Render.Tests;

public class SceneVoiceTests
{
    // Kamera patrzy pionowo w dół z wysokości 10, a góra obrazu to oś Y.
    private static readonly SceneCamera Camera = new(default, 10, 0, -90, 90);

    private readonly FakePlayer _player = new();
    private readonly GameSound _first = Create("first", isLooped: true), _second = Create("second", isLooped: true), _bird = Create("bird");

    [Fact]
    public void Background_grows_and_gives_way_when_the_camera_moves()
    {
        var voice = Start(new([new(_first, [], 0, 0), new(_second, [], 0, 0)], [], [], []) { BackgroundGrid = new(8, 1, [1, 1, 1, 1, 2, 2, 2, 2]) });

        Run(voice, 0, 1);
        Assert.Equal((1, 0.5f), (_player.Voices.Count, MathF.Round(_player["first"].Volume, 3)));
        Run(voice, 1, 3);
        Assert.Equal(1, _player["first"].Volume);

        var moved = Camera with { Target = new(13, 0, 0) };
        Run(voice, 3, 4, moved);
        Assert.Equal((0.5f, 0.5f), (MathF.Round(_player["first"].Volume, 3), MathF.Round(_player["second"].Volume, 3)));
        Run(voice, 4, 6, moved);
        Assert.Equal((false, 1f), (_player["first"].IsPlaying, _player["second"].Volume));
        Assert.Equal(2, _player.Voices.Count);
    }

    [Fact]
    public void Single_sounds_come_after_the_fade_and_then_after_a_pause()
    {
        var voice = Start(new([new(null, [_bird], 3, 3)], [], [], []));

        Run(voice, 0, 1.9f);
        Assert.Empty(_player.Voices);
        Run(voice, 1.9f, 2.2f);
        Assert.Equal((1f, false), (_player["bird"].Volume, _player["bird"].IsLooped));

        _player["bird"].Stop();
        Run(voice, 2.2f, 5);
        Assert.Single(_player.Voices);
        Run(voice, 5, 5.5f);
        Assert.Equal(2, _player.Voices.Count);
    }

    [Fact]
    public void Objects_are_heard_by_distance_and_side()
    {
        var sound = _first with { IsPlaced = true, MinDistance = 20, MaxDistance = 80 };
        var view = ViewTransform.Create(Camera, default, 1, 1);

        Assert.Equal((1, 0), SceneVoice.Hear(sound, default, view));
        // W układzie ekranu x liczy się podwójnie: 2 · 30 w bok i 10 w głąb.
        var (volume, pan) = SceneVoice.Hear(sound, new(30, 0, 0), view);
        Assert.Equal(20 / MathF.Sqrt(3700), volume, 0.001f);
        Assert.Equal(60 / MathF.Sqrt(3700), pan, 0.001f);
        Assert.True(SceneVoice.Hear(sound, new(-30, 0, 0), view).Pan < 0);
        // Dalej niż MaxDistance dźwięk już nie cichnie.
        Assert.Equal(0.25f, SceneVoice.Hear(sound, new(5000, 0, 0), view).Volume);
        Assert.Equal(20 / 5000f, SceneVoice.Hear(sound with { MaxDistance = 0 }, new(0, 0, 10 - 5000), view).Volume, 0.0001f);
    }

    [Fact]
    public void Object_out_of_reach_falls_silent_and_returns_where_it_would_be()
    {
        var voice = Start(new([], [], [new(_first with { IsPlaced = true, MinDistance = 1 }, default), new(_second, default)], []));
        voice.Volume = 0.5f;

        Run(voice, 0, 0.5f);
        Assert.Equal((0.05f, 0.5f), (_player["first"].Volume, _player["second"].Volume));

        Run(voice, 0.5f, 1, Camera with { Distance = 1000 });
        Assert.False(_player["first"].IsPlaying);
        Assert.True(_player["second"].IsPlaying); // dźwięk bez miejsca słychać zawsze

        Run(voice, 1, 1.5f);
        Assert.Equal(3, _player.Voices.Count);
        Assert.Equal(1, _player["first"].Start, 0.11f);
    }

    [Fact]
    public void Animation_repeats_its_sound_and_rewinding_starts_it_in_the_middle()
    {
        var voice = Start(new([], [], [new(_bird, default) { Delay = 1, Period = 4 }], []));

        Run(voice, 0, 0.9f);
        Assert.Empty(_player.Voices);
        Run(voice, 0.9f, 4.9f);
        Assert.Single(_player.Voices);
        Run(voice, 4.9f, 5.2f);
        // Poprzedni gra do końca.
        Assert.Equal([true, true], _player.Voices.Select(item => item.IsPlaying));

        voice.Update(3, Camera);
        Assert.Equal([false, false, true], _player.Voices.Select(item => item.IsPlaying));
        Assert.Equal(2, _player["bird"].Start);
    }

    [Fact]
    public void Music_fades_waits_and_goes_on_after_a_pause()
    {
        var song = Create("song");
        var voice = Start(new([], [new(() => song) { FadeIn = 2, FadeOut = 5, MinPause = 1, MaxPause = 1 }], [], []));
        WaitForMusic(voice);
        Assert.Equal(0, _player["song"].Volume);

        _player["song"].Time = 1;
        voice.Update(0, Camera);
        Assert.Equal(0.5f, _player["song"].Volume);
        _player["song"].Time = 9;
        voice.Update(0, Camera);
        Assert.Equal(0.2f, _player["song"].Volume, 0.001f);

        voice.Pause();
        Assert.False(_player["song"].IsPlaying);
        voice.Update(0, Camera);
        Assert.Equal((2, 9f), (_player.Voices.Count, _player["song"].Start));

        _player["song"].Stop();
        Run(voice, 0, 0.9f);
        Assert.Equal(2, _player.Voices.Count);
        Run(voice, 0.9f, 1.2f);
        WaitForMusic(voice, 3, 1.2f);
        Assert.Equal(0, _player["song"].Start);
    }

    [Fact]
    public void Broken_music_leaves_the_sounds_and_switches_work_separately()
    {
        var voice = Start(new([new(_first, [], 0, 0)], [new(() => throw new InvalidDataException("Brak pliku."))], [], []));
        for (var i = 0; i < 500 && voice.Problem is null; i++)
        {
            voice.Update(0, Camera);
            Thread.Sleep(10);
        }

        Assert.Equal("Nie słychać muzyki. Brak pliku.", voice.Problem);
        Assert.True(_player["first"].IsPlaying);
        voice.PlaysSounds = false;
        voice.Update(0.1f, Camera);
        Assert.False(_player["first"].IsPlaying);
    }

    [Fact]
    public void Missing_device_is_reported_once_and_tried_again_after_a_pause()
    {
        _player.Problem = "Brak głośników.";
        var voice = Start(new([new(_first, [], 0, 0)], [], [new(_second, default)], []));

        Run(voice, 0, 2);
        Assert.Equal("Brak głośników.", voice.Problem);
        Assert.InRange(_player.Voices.Count, 1, 2);

        _player.Problem = null;
        voice.Pause();
        Run(voice, 2, 2.5f);
        Assert.Null(voice.Problem);
        Assert.True(_player["first"].IsPlaying);
    }

    private SceneVoice Start(SceneSounds sounds) => new(_player, sounds, new Random(1));

    private static void Run(SceneVoice voice, float from, float to, SceneCamera? camera = null)
    {
        for (var i = 0; i <= (int)MathF.Round((to - from) * 10); i++)
            voice.Update(from + i / 10f, camera ?? Camera);
    }

    /// <summary>Utwór czyta się w tle.</summary>
    private void WaitForMusic(SceneVoice voice, int count = 1, float seconds = 0)
    {
        for (var i = 0; i < 500 && _player.Voices.Count < count; i++)
        {
            voice.Update(seconds, Camera);
            Thread.Sleep(10);
        }
        Assert.Equal(count, _player.Voices.Count);
    }

    // Każdy trwa 10 sekund.
    private static GameSound Create(string name, bool isLooped = false) => new(name, new(1, 10, new short[100], ""), isLooped);

    private sealed class FakePlayer : ISoundPlayer
    {
        public List<FakeVoice> Voices { get; } = [];
        public string? Problem { get; set; }

        /// <summary>Ostatnio zaczęty dźwięk o tej nazwie.</summary>
        public FakeVoice this[string name] => Voices.Last(voice => voice.Name == name);

        public ISoundVoice Play(GameSound sound, float start, float volume, float speed, bool isLooped)
        {
            Voices.Add(new(sound.Path, start) { Time = start, Volume = volume, Speed = speed, IsLooped = isLooped, Problem = Problem, IsPlaying = Problem is null });
            return Voices[^1];
        }

        public ISceneVoice Play(SceneSounds sounds) => throw new NotSupportedException();
    }

    private sealed class FakeVoice(string name, float start) : ISoundVoice
    {
        public string Name => name;
        public float Start => start;
        public bool IsPlaying { get; set; }
        public string? Problem { get; init; }
        public float Time { get; set; }
        public float Volume { get; set; }
        public float Speed { get; set; }
        public bool IsLooped { get; set; }
        public float Pan { get; set; }

        public void Stop() => IsPlaying = false;
    }
}
