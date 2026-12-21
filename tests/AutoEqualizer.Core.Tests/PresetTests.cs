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

public class ApoConfigTests
{
    [Fact]
    public void RendersPreampAndGraphicEq()
    {
        var text = ApoConfig.RenderPreset(DefaultPresets.For(Genre.Rock));
        Assert.Contains("Preamp: -5.0 dB", text);
        Assert.Contains("GraphicEQ: 31 5.0; 62 4.0; 125 3.0; 250 1.0; 500 -1.0; 1000 -1.0; 2000 1.0; 4000 3.0; 8000 4.0; 16000 5.0", text);
    }

    [Fact]
    public void FlatHasNoPreampCut() =>
        Assert.Contains("Preamp: 0.0 dB", ApoConfig.RenderPreset(DefaultPresets.For(Genre.Flat)));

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
