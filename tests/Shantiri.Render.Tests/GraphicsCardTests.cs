using Shantiri.Core;
using Shantiri.Render.Device;
using Xunit;

namespace Shantiri.Render.Tests;

public sealed class GraphicsCardTests
{
    private static readonly GraphicsCards.Entry Strong = new(new("strong", "Mocna", 12 * GraphicsCard.Gigabyte, true), 1);
    private static readonly GraphicsCards.Entry Middle = new(new("middle", "Średnia", 6 * GraphicsCard.Gigabyte, false), null);
    private static readonly GraphicsCards.Entry Weak = new(new("weak", "Wbudowana", GraphicsCard.Gigabyte / 8, true), 0);

    [Fact]
    public void Strongest_card_is_tried_first_unless_another_is_wanted()
    {
        Assert.Equal([1, 0], GraphicsCards.Order([Strong, Middle, Weak], null));
        Assert.Equal([0, 1], GraphicsCards.Order([Strong, Middle, Weak], "weak"));
        // Karta ukryta przez system i karta, której już nie ma, nie zatrzymują rysowania.
        Assert.Equal([1, 0], GraphicsCards.Order([Strong, Middle, Weak], "middle"));
        Assert.Equal([1, 0], GraphicsCards.Order([Strong, Middle, Weak], "removed"));
        Assert.Equal([0], GraphicsCards.Order([], null));
    }

    [Fact]
    public void System_learns_only_about_the_strongest_or_the_weakest_card()
    {
        Assert.Equal(2, GraphicsCards.FindPreference([Strong, Middle, Weak], "strong"));
        Assert.Equal(1, GraphicsCards.FindPreference([Strong, Middle, Weak], "weak"));
        Assert.Null(GraphicsCards.FindPreference([Strong, Middle, Weak], "middle"));
        Assert.Null(GraphicsCards.FindPreference([Strong], "strong"));
    }

    [Theory]
    [InlineData(null, 2, "GpuPreference=2;")]
    [InlineData("GpuPreference=1;", 2, "GpuPreference=2;")]
    [InlineData("SwapEffectUpgradeEnable=1;GpuPreference=2;", 1, "SwapEffectUpgradeEnable=1;GpuPreference=1;")]
    [InlineData("SwapEffectUpgradeEnable=1;GpuPreference=2;", null, "SwapEffectUpgradeEnable=1;")]
    [InlineData("GpuPreference=2;", null, null)]
    public void Other_graphics_settings_of_the_system_stay(string? saved, int? preference, string? expected) =>
        Assert.Equal(expected, GraphicsCards.ChangePreference(saved, preference));

    [Fact]
    public void Card_shows_its_own_memory()
    {
        Assert.Equal("Mocna, 12 GB", Strong.Card.ToString());
        Assert.Equal("Wbudowana, pamięć wspólna z komputerem", Weak.Card.ToString());
    }
}
