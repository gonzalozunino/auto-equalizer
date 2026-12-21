using AutoEqualizer.Core;
using Xunit;

public class PresetTests
{
    [Fact]
    public void EveryGenreHasAPresetWithTenBands()
    {
        foreach (var genre in Enum.GetValues<Genre>())
            Assert.Equal(EqBands.Count, DefaultPresets.For(genre).Gains.Count);
    }

    [Fact]
    public void GainsAreClamped()
    {
        var p = EqPreset.Create(Genre.Flat, 99, -99, 0, 0, 0, 0, 0, 0, 0, 0);
        Assert.Equal(EqPreset.MaxGain, p.Gains[0]);
        Assert.Equal(EqPreset.MinGain, p.Gains[1]);
    }

    [Fact]
    public void WrongBandCountThrows() =>
        Assert.Throws<ArgumentException>(() => EqPreset.Create(Genre.Flat, 1, 2, 3));

    [Fact]
    public void HeadroomIsLargestBoost() =>
        Assert.Equal(6, DefaultPresets.For(Genre.Metal).Headroom);
}
