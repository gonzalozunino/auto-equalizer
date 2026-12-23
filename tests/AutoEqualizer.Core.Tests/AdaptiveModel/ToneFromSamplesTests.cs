using AutoEqualizer.Core.AdaptiveModel;
using Xunit;

/// <summary>From samples to scores, with a small meter that follows the recipe in docs/adaptive-model.md.</summary>
public class ToneFromSamplesTests
{
    private static readonly TonePredictor Predictor = new();

    /// <summary>One frame per second of interleaved samples. Each channel has its own filters.</summary>
    private static SpectrumFrame[] Measure(float[] samples, int channels, int rate)
    {
        double lowStep = 1 - Math.Exp(-2 * Math.PI * 160 / rate), midStep = 1 - Math.Exp(-2 * Math.PI * 3500 / rate);
        double[] low = new double[channels], mid = new double[channels];
        var frames = new List<SpectrumFrame>();
        foreach (var second in samples.Chunk(rate * channels))
        {
            double total = 0, sumLow = 0, sumHigh = 0, peak = 0;
            for (var i = 0; i < second.Length; i++)
            {
                var c = i % channels;
                double x = second[i];
                low[c] += lowStep * (x - low[c]);
                mid[c] += midStep * (x - mid[c]);
                total += x * x;
                sumLow += low[c] * low[c];
                sumHigh += (x - mid[c]) * (x - mid[c]);
                peak = Math.Max(peak, Math.Abs(x));
            }
            frames.Add(new(10 * Math.Log10(total / second.Length), 20 * Math.Log10(peak), sumLow / total, sumHigh / total));
        }
        return [.. frames];
    }

    /// <summary>Eight seconds of three tones, in the lows, the mids and the highs. The right channel is optional.</summary>
    private static float[] Tones(int rate, double low, double mid, double high, double? right = null)
    {
        var samples = new List<float>();
        for (var i = 0; i < rate * 8; i++)
        {
            double Tone(double hz) => Math.Sin(2 * Math.PI * hz * i / rate);
            var x = 0.1 * (low * Tone(70) + mid * (Tone(500) + Tone(1230)) + high * Tone(7000));
            samples.Add((float)x);
            if (right != null)
                samples.Add((float)(x * right));
        }
        return [.. samples];
    }

    [Theory]
    [InlineData(44_100)]
    [InlineData(48_000)]
    [InlineData(96_000)]
    public void Tells_a_heavy_or_bright_mix_at_any_sample_rate(int rate)
    {
        var balanced = Predictor.Predict(Measure(Tones(rate, 1, 1, 0.35), 1, rate));
        var heavy = Predictor.Predict(Measure(Tones(rate, 4, 1, 0.35), 1, rate));
        var bright = Predictor.Predict(Measure(Tones(rate, 1, 1, 1.1), 1, rate));
        Assert.True(balanced.BassExcess is > 0 and < 0.5 && balanced.HighExcess is > 0 and < 0.5);
        Assert.True(heavy.BassExcess >= 0.5 && heavy.HighExcess < 0.5);
        Assert.True(bright.HighExcess >= 0.5 && bright.BassExcess < 0.5);
    }

    [Fact]
    public void Opposite_channels_do_not_cancel_out()
    {
        const int rate = 48_000;
        var same = Measure(Tones(rate, 4, 1, 0.35, right: 1), 2, rate);
        var opposite = Measure(Tones(rate, 4, 1, 0.35, right: -1), 2, rate);
        Assert.Equal(same, opposite); // Mixed down to mono, the second would be silence.
        Assert.True(Predictor.Predict(opposite).BassExcess >= 0.5);
    }

    [Fact]
    public void A_quieter_copy_scores_the_same()
    {
        const int rate = 48_000;
        var loud = Tones(rate, 4, 1, 0.35);
        var expected = Predictor.Predict(Measure(loud, 1, rate));
        var actual = Predictor.Predict(Measure([.. loud.Select(x => x * 0.05f)], 1, rate));
        Assert.Equal(expected.BassExcess, actual.BassExcess, 5);
        Assert.Equal(expected.HighExcess, actual.HighExcess, 5);
    }

    [Fact]
    public void Abstains_on_a_bare_tone_and_on_silence()
    {
        const int rate = 48_000;
        Assert.Equal(default, Predictor.Predict(Measure(Tones(rate, 1, 0, 0), 1, rate)));
        Assert.Equal(default, Predictor.Predict(Measure(new float[rate * 8], 1, rate)));
    }
}
