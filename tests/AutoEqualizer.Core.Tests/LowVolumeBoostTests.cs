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
    public void EveryGenreStaysEquallyLoudAndKeepsTheMargin()
    {
        for (var amount = 0.0; amount <= 1; amount += 0.1)
            foreach (var preset in DefaultPresets.All)
            {
                var boosted = EqPreset.Create(preset.Genre, LowVolumeBoost.Apply(preset.Gains, amount));
                Assert.Equal(EqPreset.TargetLoudness, boosted.LoudnessChange + boosted.Preamp, 3);
                if (boosted.Headroom > 0) Assert.True(-boosted.Preamp - boosted.Headroom >= EqPreset.SafetyMargin - 0.001);
            }
    }

    [Fact]
    public void EveryGenreStillGetsMoreBass()
    {
        foreach (var preset in DefaultPresets.All)
        {
            var boosted = LowVolumeBoost.Apply(preset.Gains, 1);
            Assert.True(boosted[1] - preset.Gains[1] > 1, $"{preset.Genre} at 62 Hz");
            Assert.True(boosted[2] - preset.Gains[2] > 1, $"{preset.Genre} at 125 Hz");
        }
    }

    [Fact]
    public void NeverLowersABandOrGoesPastTheMaximum()
    {
        double[] gains = [12, 11, 0, 0, -12, 0, 0, 0, 12, 0];
        var boosted = LowVolumeBoost.Apply(gains, 1);
        for (var i = 0; i < gains.Length; i++) Assert.InRange(boosted[i], gains[i], EqPreset.MaxGain);
    }
}

public class VolumeMemoryTests
{
    [Fact]
    public void NewOutputDoesNotInheritBoostWhileWindowsReconnects()
    {
        var volume = new VolumeMemory();
        Assert.Equal(1, LowVolumeBoost.AmountFor(volume.Update(0.1)));
        Assert.Equal(1, LowVolumeBoost.AmountFor(volume.Update(null)));
        volume.Reset();
        Assert.Equal(0, LowVolumeBoost.AmountFor(volume.Update(null)));
        Assert.Equal(0.5, LowVolumeBoost.AmountFor(volume.Update(0.35)));
        Assert.Equal(0.5, LowVolumeBoost.AmountFor(volume.Update(null)));
    }

    [Fact]
    public void AFailedReadKeepsTheLastVolume()
    {
        var volume = new VolumeMemory();
        Assert.Equal(0.2, volume.Update(0.2));
        for (var i = 1; i < VolumeMemory.MaxFailures; i++) Assert.Equal(0.2, volume.Update(null));
        Assert.Equal(1, volume.Update(null)); // Unknown for too long.
        Assert.Equal(0.3, volume.Update(0.3));
        Assert.Equal(0.3, volume.Update(null)); // The count starts over after a good read.
    }

    [Fact]
    public void NoBoostUntilTheFirstRead() => Assert.Equal(1, new VolumeMemory().Update(null));
}
