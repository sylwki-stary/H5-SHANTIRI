using Shantiri.Core;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class KitPaletteTests
{
    [Theory]
    [InlineData("_(Model)/Creatures/Haven/Peasant.(Model).xdb", "Przystań")]
    [InlineData("_(Model)/Creatures/Preserve/Druid.(Model).xdb", "Sylwan")]
    [InlineData("_(Model)/Creatures/Dwarves/Defender.(Model).xdb", "Forteca")]
    [InlineData("_(Model)/Creatures/orcs/Goblin.(Model).xdb", "Twierdza")]
    [InlineData("_(Model)/Creatures/Neutral/Haven.(Model).xdb", "Ogólne")]
    public void Palette_comes_from_the_folder_of_the_model(string model, string name) => Assert.Equal(name, KitPalette.Find(model).Name);

    [Fact]
    public void Every_palette_has_different_dark_colors()
    {
        Assert.Equal(9, KitPalette.All.Count);
        Assert.All(KitPalette.All, palette =>
        {
            Assert.True(palette.Colors.Count >= 12);
            Assert.Equal(palette.Colors.Count, palette.Colors.Select(color => color.Name).Distinct().Count());
            Assert.Equal(palette.Colors.Count, palette.Colors.Select(color => color.Color).Distinct().Count());
            // Światło w grze rozjaśnia teksturę mniej więcej 1,4 raza, a żaden kolor nie może wyjść przy tym poza biel.
            Assert.All(palette.Colors, color => Assert.InRange(KitDye.ToHsv(KitDye.Parse(color.Color)).Value, 0, 1 / 1.4f));
        });
    }

    [Theory]
    [InlineData("#1c5674", true)]
    [InlineData("1c5674", false)]
    [InlineData("#1c567", false)]
    [InlineData("# c5674", false)]
    [InlineData("", false)]
    public void Color_code_is_checked(string text, bool isColor) => Assert.Equal(isColor, KitDye.TryParse(text, out _));
}
