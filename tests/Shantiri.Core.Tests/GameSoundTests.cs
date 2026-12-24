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
        Assert.Equal((0.75f, true), (session.SoundVolume, session.AnimationSounds));

        (session.SoundVolume, session.AnimationSounds) = (0.3f, false);

        session = new([], store);
        Assert.Equal((0.3f, false), (session.SoundVolume, session.AnimationSounds));
    }
}
