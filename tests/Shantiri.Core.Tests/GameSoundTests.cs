using Xunit;

namespace Shantiri.Core.Tests;

public class GameSoundTests
{
    [Theory]
    [InlineData(0.04f, false, 0f)]
    [InlineData(0.5f, false, 0.5f)]
    [InlineData(2.5f, false, null)]
    [InlineData(2.5f, true, 0.5f)]
    public void Late_sound_starts_where_the_animation_already_is(float seconds, bool isLooped, float? expected) =>
        Assert.Equal(expected, new GameSound("", new(1, 10, new short[20], ""), isLooped).FindPlace(seconds));

    [Fact]
    public void Volume_and_animation_sounds_are_remembered()
    {
        using var folder = new TemporaryFolder();
        var store = new SettingsStore(folder.Path);
        var session = new CoreSession([], store);
        Assert.Equal((0.75f, true, true), (session.SoundVolume, session.AnimationSounds, session.SceneMusic));

        (session.SoundVolume, session.AnimationSounds, session.SceneMusic) = (0.3f, false, false);

        session = new([], store);
        Assert.Equal((0.3f, false, false), (session.SoundVolume, session.AnimationSounds, session.SceneMusic));
    }

    [Fact]
    public void Ground_sound_is_the_one_with_most_tiles_around()
    {
        // Lewa kolumna milczy, środkowa ma pierwszy dźwięk, a prawa drugi.
        var grid = new SoundGrid(3, 3, [0, 1, 2, 0, 1, 2, 0, 1, 2]);

        Assert.Equal([-1, 0, 1], new[] { 1f, 3, 5 }.Select(x => grid.Find(new(x, 3, 0))));
        // Za brzegiem liczą się pola z brzegu, więc przy lewym brzegu cisza ma sześć głosów z dziewięciu.
        Assert.Equal((-1, 1, 1), (grid.FindMost(new(-50, 3, 0), 0), grid.FindMost(new(5, 3, 0), 0), grid.FindMost(new(500, 500, 0), 0)));
        // W środku każdy ma po trzy głosy i wygrywa ten, który już gra.
        Assert.Equal([-1, 0, 1], new[] { -1, 0, 1 }.Select(current => grid.FindMost(new(3, 3, 0), current)));
    }
}
