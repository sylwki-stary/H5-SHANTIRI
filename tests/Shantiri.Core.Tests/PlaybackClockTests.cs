using Shantiri.Core;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class PlaybackClockTests
{
    [Fact]
    public void Loop_starts_again_after_the_end()
    {
        var clock = new PlaybackClock { Duration = 2, Speed = 0.5f, IsLooped = true };

        Assert.True(clock.Advance(1));
        Assert.Equal(0.5f, clock.Time);
        Assert.Equal(0, clock.Repeats);
        Assert.True(clock.Advance(8));
        Assert.Equal(0.5f, clock.Time);
        Assert.Equal(2, clock.Repeats);
    }

    [Fact]
    public void Clip_without_a_loop_stops_at_the_end()
    {
        var clock = new PlaybackClock { Duration = 2 };

        Assert.True(clock.Advance(1.5f));
        Assert.False(clock.Advance(1));
        Assert.Equal(2, clock.Time);
    }

    [Fact]
    public void Time_stays_inside_the_clip()
    {
        var clock = new PlaybackClock { Duration = 2, Time = 5 };
        Assert.Equal(2, clock.Time);
        clock.Time = -1;
        Assert.Equal(0, clock.Time);
        Assert.False(new PlaybackClock { IsLooped = true }.Advance(1));
    }
}
