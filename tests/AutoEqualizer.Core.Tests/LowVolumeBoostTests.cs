using AutoEqualizer.Core;
using Xunit;

public class LowVolumeBoostTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0.6, 0)]
    [InlineData(0.35, 0.5)]
    [InlineData(0.1, 1)]
    [InlineData(0, 1)]
    [InlineData(double.NaN, 0)]
    public void GrowsAsTheVolumeGoesDown(double volume, double amount) =>
        Assert.Equal(amount, LowVolumeBoost.AmountFor(volume), 3);

    [Fact]
    public void NothingChangesAtNormalVolume()
    {
        var gains = DefaultPresets.For(Genre.Rock).Gains;
        Assert.Equal(gains, LowVolumeBoost.Apply(gains, LowVolumeBoost.AmountFor(0.8)));
    }

    [Fact]
    public void RaisesBassMostAndLeavesVoicesAlone()
    {
        var boosted = LowVolumeBoost.Apply(new double[EqBands.Count], 1);
        Assert.Equal(boosted.Max(), boosted[1]);
        Assert.Equal(0, boosted[5]);
        Assert.InRange(boosted[8], 0.5, boosted[1]);
    }

    [Fact]
    public void NeverGoesPastTheMaximumOrClips()
    {
        var boosted = LowVolumeBoost.Apply(Enumerable.Repeat(EqPreset.MaxGain, EqBands.Count).ToArray(), 1);
        Assert.All(boosted, g => Assert.Equal(EqPreset.MaxGain, g));
        foreach (var preset in DefaultPresets.All)
        {
            var loud = EqPreset.Create(preset.Genre, LowVolumeBoost.Apply(preset.Gains, 1));
            Assert.True(loud.Preamp + loud.Headroom <= 0);
        }
    }
}
