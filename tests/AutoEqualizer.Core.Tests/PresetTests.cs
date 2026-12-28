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
        Assert.Equal(5, DefaultPresets.For(Genre.Metal).Headroom);

    [Fact]
    public void EveryGenrePlaysAtTheSameLoudness()
    {
        foreach (var preset in DefaultPresets.All)
            Assert.Equal(EqPreset.TargetLoudness, preset.LoudnessChange + preset.Preamp, 3);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(-12)]
    public void PreampAlwaysLeavesRoomForTheBiggestBoost(double gain)
    {
        for (var band = 0; band < EqBands.Count; band++)
        {
            var gains = new double[EqBands.Count];
            gains[band] = gain;
            var preset = EqPreset.Create(Genre.Flat, gains);
            Assert.True(preset.Preamp + preset.Headroom <= (preset.Headroom > 0 ? -EqPreset.SafetyMargin : 0));
        }
        // Everything cut: may give back the lost volume, but never boosts past the original.
        Assert.True(EqPreset.Create(Genre.Flat, Enumerable.Repeat(gain, EqBands.Count).ToArray()).Preamp <= 0);
    }

    [Fact]
    public void NoTwoGenresSoundAlmostTheSame()
    {
        var presets = DefaultPresets.All.Where(p => p.Genre != Genre.Flat).ToList();
        foreach (var a in presets)
            foreach (var b in presets.Where(b => b.Genre > a.Genre))
            {
                // Compare the shapes only: a plain volume difference doesn't count.
                var diff = a.Gains.Zip(b.Gains, (x, y) => x - y).ToList();
                var spread = Math.Sqrt(diff.Average(d => Math.Pow(d - diff.Average(), 2)));
                Assert.True(spread >= 0.8, $"{a.Genre} and {b.Genre} differ by only {spread:0.00} dB");
            }
    }
}

public class ApoConfigTests
{
    [Fact]
    public void RendersPreampAndGraphicEq()
    {
        var text = ApoConfig.RenderPreset(DefaultPresets.For(Genre.Rock));
        Assert.Contains("Preamp: -6.8 dB", text);
        Assert.Contains("GraphicEQ: 31 3.0; 62 4.0; 125 3.0; 250 1.0; 500 -1.0; 1000 0.0; 2000 2.0; 4000 3.0; 8000 3.0; 16000 2.0", text);
    }

    [Fact]
    public void FlatIsLoweredToMatchTheOtherPresets() =>
        Assert.Contains("Preamp: -5.0 dB", ApoConfig.RenderPreset(DefaultPresets.For(Genre.Flat)));

    [Fact]
    public void RendersBypassWithZeroPreampAndFlatBands()
    {
        var bypass = ApoConfig.RenderBypass("Bypass (0 dB)", 0);
        Assert.Contains("Preset: Bypass (0 dB).", bypass);
        Assert.Contains("Preamp: 0.0 dB", bypass);
        Assert.DoesNotContain("Preamp: -0.0 dB", bypass);
        Assert.Contains("GraphicEQ: 31 0.0; 62 0.0; 125 0.0; 250 0.0; 500 0.0; 1000 0.0; 2000 0.0; 4000 0.0; 8000 0.0; 16000 0.0", bypass);

        var ducked = ApoConfig.RenderBypass("Bypass (0 dB)", 20);
        Assert.Contains("Preset: Bypass (0 dB).", ducked);
        Assert.Contains("Preamp: -20.0 dB", ducked);

        Assert.Throws<ArgumentException>(() => ApoConfig.RenderBypass("   "));
        Assert.Throws<ArgumentOutOfRangeException>(() => ApoConfig.RenderBypass("Bypass (0 dB)", -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ApoConfig.RenderBypass("Bypass (0 dB)", double.NaN));
    }

    [Fact]
    public void UsesDotDecimalsWhateverTheCulture()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("es-AR");
            var preset = EqPreset.Create(Genre.Flat, 1.5, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Assert.Contains("31 1.5;", ApoConfig.RenderPreset(preset));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = old;
        }
    }

    [Fact]
    public void DetectsInstall()
    {
        Assert.True(ApoConfig.IsInstalled(ApoConfig.RenderMainConfig()));
        Assert.False(ApoConfig.IsInstalled("Preamp: -6 dB\r\nInclude: example.txt\r\n"));
    }
}
