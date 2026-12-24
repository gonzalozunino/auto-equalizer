using AutoEqualizer.Core;
using AutoEqualizer.Core.Adaptive;
using Xunit;

public class AdaptiveEqTests
{
    private static readonly PlaybackAnalysis Bass = new(-15, -8, 0.85, 0.01);
    private static readonly PlaybackAnalysis Bright = new(-15, -8, 0.04, 0.38);
    private static readonly PlaybackAnalysis Quiet = new(-80, -65, 0.95, 0);

    [Theory]
    [InlineData(44100, 1, 62)]
    [InlineData(48000, 2, 1000)]
    [InlineData(96000, 2, 12000)]
    [InlineData(48000, 6, 62)]
    public void AnalyzeInChunksAcrossSampleRatesAndOppositeStereo(int rate, int channels, int hz)
    {
        var analyzer = new PlaybackAnalyzer(rate, channels);
        var frames = new List<PlaybackAnalysis>();
        var audio = new float[rate * channels];
        for (int n = 0; n < rate; n++)
            for (int channel = 0; channel < channels; channel++)
                audio[n * channels + channel] = (float)((channel % 2 == 0 ? 0.5 : -0.5) * Math.Sin(2 * Math.PI * n * hz / rate));
        for (int offset = 0; offset < audio.Length; offset += 513 * channels)
            analyzer.Push(audio.AsSpan(offset, Math.Min(513 * channels, audio.Length - offset)), frames.Add);
        var first = Assert.Single(frames);
        Assert.InRange(first.RmsDb, -9.04, -9.02);
        Assert.InRange(first.PeakDb, -6.04, -6.01);
        var eq = new AdaptiveEq();
        AdaptiveCorrection result = default;
        for (int i = 0; i < 12; i++) result = eq.Observe(first);
        Assert.Equal(hz < 100 ? -2 : 0, result.BassDb);
        Assert.Equal(hz > 8000 ? -2 : 0, result.HighDb);
    }

    [Fact]
    public void NoChangesForShortTransientsOrInvalidSamples()
    {
        var eq = new AdaptiveEq();
        for (int i = 0; i < 100; i++)
            Assert.Equal(default, eq.Observe(i % 2 == 0 ? Bass : Bright));
        for (int i = 0; i < 30; i++)
            Assert.Equal(default, eq.Observe(i % 3 == 0 ? Quiet : Bass));
        var samples = Enumerable.Repeat(float.NaN, 48000).ToArray();
        samples[15] = float.PositiveInfinity;
        var analyzer = new PlaybackAnalyzer(48000, 1);
        var reports = new List<PlaybackAnalysis>();
        analyzer.Push(samples, reports.Add);
        var report = Assert.Single(reports);
        Assert.True(double.IsFinite(report.RmsDb));
        Assert.Equal(default, eq.Observe(report));
    }

    [Fact]
    public void SlowRampAndHysteresisDoNotChaseTheCorrection()
    {
        var eq = new AdaptiveEq();
        foreach (var cut in new[] { 0, 0, -0.5, -1, -1.5, -2 })
            Assert.Equal(cut, eq.Observe(Bass).BassDb);
        for (int i = 0; i < 300; i++) Assert.Equal(-2, eq.Observe(Bass with { BassShare = 0.54 }).BassDb);
        foreach (var cut in new[] { -2, -2, -1.5, -1, -0.5, 0 })
            Assert.Equal(cut, eq.Observe(Bright).BassDb);
        Assert.Equal(-2, eq.Observe(Quiet).HighDb);
        Assert.Equal(-2, eq.Observe(Quiet).HighDb);
        Assert.Equal(default, eq.Observe(Quiet));
        Assert.Equal(default, eq.Observe(Bright));
    }

    [Fact]
    public void AllCombinationsOnlyAttenuateAndKeepHeadroom()
    {
        foreach (var preset in DefaultPresets.All.Append(EqPreset.Create(Genre.Flat, [-12,-12,-12,12,12,0,0,0,12,12])))
        foreach (var low in new[] { 0, -0.5, -1, -1.5, -2 })
        foreach (var high in new[] { 0, -0.5, -1, -1.5, -2 })
        {
            var corrected = new AdaptiveCorrection(low, high).Apply(preset);
            var preamp = Math.Min(preset.Preamp, corrected.Preamp);
            Assert.True(preamp + corrected.Headroom <= -1 + 1e-9);
            for (var i = 0; i < EqBands.Count; i++)
                Assert.InRange(corrected.Gains[i], Math.Max(EqPreset.MinGain, preset.Gains[i] - 2), preset.Gains[i]);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => new AdaptiveCorrection(1, 0).Apply(DefaultPresets.For(Genre.Flat)));
    }
}
