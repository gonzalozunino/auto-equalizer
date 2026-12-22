using AutoEqualizer.Core;
using Xunit;

public class CardScaleTests
{
    [Fact]
    public void ShippedPresetsUseTheNormalScale() =>
        Assert.Equal(CardScale.Normal, CardScale.HeightPerDb(DefaultPresets.All.Select(p => p.Gains)));

    [Theory]
    [InlineData(12)]
    [InlineData(-12)]
    public void OneExtremePresetShrinksTheScaleUntilItFits(double gain)
    {
        var scale = CardScale.HeightPerDb([DefaultPresets.For(Genre.Rock).Gains, [gain, 0, 0, 0, 0, 0, 0, 0, 0, 0]]);
        var y = CardScale.Zero - gain * scale;
        Assert.True(scale < CardScale.Normal);
        Assert.InRange(y, 0.05, 0.71);
    }
}
