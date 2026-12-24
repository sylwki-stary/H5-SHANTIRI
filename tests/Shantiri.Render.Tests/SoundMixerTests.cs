using Shantiri.Core;
using Shantiri.Render.Sound;
using Xunit;

namespace Shantiri.Render.Tests;

public class SoundMixerTests
{
    private const int Rate = 1000;

    private readonly SoundMixer _mixer = new(Rate);

    [Fact]
    public void Mono_is_heard_on_both_sides_and_then_ends()
    {
        var voice = _mixer.Add(Create(1, 100, 200, 300), 0, 1, 1, isLooped: false);

        Assert.Equal([100, 100, 200, 200, 300, 300, 0, 0], Mix(4));
        Assert.False(voice.IsPlaying);
        Assert.Null(voice.Problem);
        Assert.True(_mixer.IsEmpty);
    }

    [Fact]
    public void Volume_from_the_game_and_from_the_user_multiply()
    {
        _mixer.Add(Create(2, 1000, -1000) with { Volume = 0.5f }, 0, 0.5f, 1, isLooped: false);

        Assert.Equal([250, -250], Mix(1));
    }

    [Fact]
    public void Several_sounds_add_up_without_wrapping_around()
    {
        _mixer.Add(Create(1, 30000, 100), 0, 1, 1, isLooped: false);
        _mixer.Add(Create(1, 30000, 20), 0, 1, 1, isLooped: false);

        Assert.Equal([short.MaxValue, short.MaxValue, 120, 120], Mix(2));
    }

    [Fact]
    public void Sound_from_the_side_is_quieter_on_the_other_one()
    {
        _mixer.Add(Create(1, 1000), 0, 1, 1, isLooped: false).Pan = 0.75f;

        Assert.Equal([250, 1000], Mix(1));
    }

    [Fact]
    public void New_volume_comes_gradually()
    {
        var voice = _mixer.Add(Create(1, [.. Enumerable.Repeat((short)1000, 100)]), 0, 1, 1, isLooped: false);
        Assert.Equal([1000, 1000], Left(Mix(2)));

        voice.Volume = 0;
        Assert.Equal([750, 500, 250, 0], Left(Mix(4)));
        Assert.Equal([0, 0], Left(Mix(2)));
    }

    [Fact]
    public void Loop_plays_the_beginning_once_and_repeats_its_range()
    {
        _mixer.Add(Create(1, 1, 2, 3, 4, 5) with { LoopStart = 1, LoopEnd = 3 }, 0, 1, 1, isLooped: true);

        Assert.Equal([1, 2, 3, 2, 3, 2], Left(Mix(6)));
    }

    [Fact]
    public void Sound_without_its_loop_plays_to_the_very_end()
    {
        _mixer.Add(Create(1, 1, 2, 3, 4) with { LoopStart = 1, LoopEnd = 3 }, 0, 1, 1, isLooped: false);

        Assert.Equal([1, 2, 3, 4, 0], Left(Mix(5)));
    }

    [Fact]
    public void Different_rate_and_speed_change_the_step()
    {
        _mixer.Add(new("", new SoundContent(1, Rate / 2, [0, 100, 200, 300], "")), 0, 1, 1, isLooped: false);
        Assert.Equal([0, 50, 100, 150], Left(Mix(4)));

        _mixer.Fail(null);
        _mixer.Add(Create(1, 0, 100, 200, 300), 0, 1, 2, isLooped: false);
        Assert.Equal([0, 200, 0], Left(Mix(3)));
    }

    [Fact]
    public void Stopping_and_starting_inside_fade_instead_of_clicking()
    {
        var voice = _mixer.Add(Create(1, [.. Enumerable.Repeat((short)1000, 100)]), 0.05f, 1, 1, isLooped: false);
        Assert.Equal([200, 400, 600, 800, 1000, 1000], Left(Mix(6)));
        Assert.Equal(0.056f, voice.Time, 0.0001f);

        voice.Stop();
        Assert.False(voice.IsPlaying);
        Assert.Equal([800, 600, 400, 200, 0, 0], Left(Mix(6)));
        Assert.True(_mixer.IsEmpty);
    }

    [Fact]
    public void Broken_device_ends_every_sound_with_a_reason()
    {
        var voice = _mixer.Add(Create(1, 1, 2), 0, 1, 1, isLooped: true);
        _mixer.Fail("Brak głośników.");

        Assert.Equal((false, "Brak głośników."), (voice.IsPlaying, voice.Problem));
        Assert.True(_mixer.IsEmpty);
    }

    [Fact]
    public void Empty_sound_with_a_loop_ends_at_once()
    {
        _mixer.Add(Create(1), 0, 1, 1, isLooped: true);
        Mix(2);

        Assert.True(_mixer.IsEmpty);
    }

    private static GameSound Create(int channels, params short[] samples) => new("", new(channels, Rate, samples, ""));

    private short[] Mix(int frames)
    {
        var output = new short[frames * 2];
        _mixer.Mix(output);
        return output;
    }

    private static IEnumerable<short> Left(short[] output) => output.Where((_, i) => i % 2 == 0);
}
