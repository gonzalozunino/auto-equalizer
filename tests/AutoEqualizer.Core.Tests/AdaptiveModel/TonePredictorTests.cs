using AutoEqualizer.Core.AdaptiveModel;
using Xunit;

public class TonePredictorTests
{
    private static readonly TonePredictor Predictor = new();
    private static readonly SpectrumFrame Balanced = new(-20, -8, 0.4, 0.04);
    private static readonly SpectrumFrame Boomy = new(-20, -8, 0.8, 0.02);
    private static readonly SpectrumFrame Bright = new(-20, -8, 0.2, 0.2);

    private static SpectrumFrame[] Steady(SpectrumFrame frame, int seconds = 8) => [.. Enumerable.Repeat(frame, seconds)];

    /// <summary>Eight boomy seconds, which score, with one of them replaced.</summary>
    private static SpectrumFrame[] With(int index, SpectrumFrame frame)
    {
        var history = Steady(Boomy);
        history[index] = frame;
        return history;
    }

    [Fact]
    public void Knows_clear_examples()
    {
        var boomy = Predictor.Predict(Steady(Boomy));
        Assert.True(boomy.BassExcess >= 0.5 && boomy.HighExcess < 0.5 && boomy.Confidence > 0);

        var bright = Predictor.Predict(Steady(Bright));
        Assert.True(bright.HighExcess >= 0.5 && bright.BassExcess < 0.5 && bright.Confidence > 0);

        var balanced = Predictor.Predict(Steady(Balanced));
        Assert.True(balanced.BassExcess < 0.5 && balanced.HighExcess < 0.5);
    }

    [Fact]
    public void Finds_both_at_once()
    {
        var both = Predictor.Predict(Steady(new(-20, -8, 0.7, 0.05)));
        Assert.True(both.BassExcess >= 0.5 && both.HighExcess >= 0.5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Abstains_with_little_history(int seconds) => Assert.Equal(default, Predictor.Predict(Steady(Boomy, seconds)));

    [Fact]
    public void Is_more_confident_with_more_history()
    {
        var confidences = Enumerable.Range(3, 6).Select(n => Predictor.Predict(Steady(Boomy, n)).Confidence).ToArray();
        Assert.True(confidences[0] > 0);
        Assert.Equal(confidences.Order(), confidences);
        Assert.True(confidences[^1] > confidences[0]);
    }

    public static TheoryData<double, double, double, double> Malformed()
    {
        var data = new TheoryData<double, double, double, double>
        {
            { -20, -21, 0.8, 0.02 }, // The peak is under the mean.
            { 13, 14, 0.8, 0.02 }, { -20, 13, 0.8, 0.02 }, { -201, -8, 0.8, 0.02 },
            { -20, -8, -0.01, 0.02 }, { -20, -8, 1.01, 0 }, { -20, -8, 0.8, -0.01 }, { -20, -8, 0, 1.01 },
        };
        foreach (var bad in (double[])[double.NaN, double.PositiveInfinity, double.NegativeInfinity])
        {
            data.Add(bad, -8, 0.8, 0.02);
            data.Add(-20, bad, 0.8, 0.02);
            data.Add(-20, -8, bad, 0.02);
            data.Add(-20, -8, 0.8, bad);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Abstains_while_a_malformed_frame_is_in_the_window(double rms, double peak, double bass, double high)
    {
        var bad = new SpectrumFrame(rms, peak, bass, high);
        for (var i = 0; i < 8; i++)
            Assert.Equal(default, Predictor.Predict(With(i, bad)));

        // One second later it is out of the window.
        SpectrumFrame[] later = [.. With(0, bad), Boomy];
        Assert.Equal(Predictor.Predict(Steady(Boomy)), Predictor.Predict(later));
    }

    [Theory]
    [InlineData(-20, -17, 0.8, 0.02)] // Peak only 3 dB over the mean: a bare tone or a square wave.
    [InlineData(-20, -8, 0.7, 0.4)] // More energy in the two bands than there is.
    [InlineData(-20, -8, 0.999, 0.0001)] // Nothing but bass, and
    [InlineData(-20, -8, 0.5, 0.000001)] // no highs at all: neither was in the training data.
    [InlineData(-20, -8, 0.1, 0.6)]
    [InlineData(-55, -40, 0.8, 0.02)] // Silence, by the gate.
    [InlineData(-200, -200, 0, 0)]
    public void Abstains_on_sound_it_can_not_judge(double rms, double peak, double bass, double high) =>
        Assert.Equal(default, Predictor.Predict(Steady(new(rms, peak, bass, high))));

    [Fact]
    public void Silence_starts_the_count_again()
    {
        var silence = new SpectrumFrame(-80, -70, 0.5, 0.1);
        Assert.Equal(default, Predictor.Predict([.. Steady(Boomy, 5), silence, Boomy, Boomy]));
        Assert.Equal(default, Predictor.Predict([.. Steady(Boomy, 7), silence]));
        Assert.Equal(Predictor.Predict(Steady(Boomy, 3)), Predictor.Predict([.. Steady(Bright, 4), silence, .. Steady(Boomy, 3)]));
    }

    [Fact]
    public void Abstains_on_alternating_extremes()
    {
        SpectrumFrame dull = new(-20, -8, 0.8, 0.005), thin = new(-20, -8, 0.05, 0.3);
        Assert.Equal(default, Predictor.Predict([dull, thin, dull, thin, dull, thin, dull, thin]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Ignores_short_peaks(int seconds)
    {
        foreach (var peak in (SpectrumFrame[])[Boomy, Bright])
            for (var after = 0; after + seconds <= 8; after++)
            {
                SpectrumFrame[] history = [.. Steady(Balanced, 8 - after - seconds), .. Steady(peak, seconds), .. Steady(Balanced, after)];
                var prediction = Predictor.Predict(history);
                Assert.True(prediction.BassExcess < 0.5 && prediction.HighExcess < 0.5);
            }
    }

    [Fact]
    public void Notices_a_lasting_change()
    {
        var history = Steady(Balanced);
        var seconds = 0;
        while (Predictor.Predict(history).BassExcess < 0.5)
        {
            history = [.. history, Boomy];
            Assert.InRange(++seconds, 1, 8);
        }
        Assert.InRange(seconds, 3, 8);
    }

    [Fact]
    public void Uses_only_the_newest_eight_frames() =>
        Assert.Equal(Predictor.Predict(Steady(Boomy)), Predictor.Predict([.. Steady(Bright, 20), .. Steady(Boomy)]));

    [Theory]
    [InlineData(-54)]
    [InlineData(-30)]
    [InlineData(-6)]
    public void Loudness_and_peaks_do_not_change_the_scores(double rms)
    {
        foreach (var frame in (SpectrumFrame[])[Balanced, Boomy, Bright])
            foreach (var crest in (double[])[4, 12, 17])
                Assert.Equal(Predictor.Predict(Steady(frame)), Predictor.Predict(Steady(frame with { RmsDb = rms, PeakDb = rms + crest })));
    }

    [Fact]
    public void More_of_a_band_never_lowers_its_score()
    {
        double bassBefore = 0, highBefore = 0;
        for (var share = 0.1; share < 0.8; share += 0.01)
        {
            var bass = Predictor.Predict(Steady(new(-20, -8, share, 0.04)));
            Assert.True(bass.BassExcess > bassBefore);
            bassBefore = bass.BassExcess;
        }
        for (var share = 0.01; share < 0.25; share += 0.01)
        {
            var high = Predictor.Predict(Steady(new(-20, -8, 0.4, share)));
            Assert.True(high.HighExcess > highBefore);
            highBefore = high.HighExcess;
        }
    }

    [Fact]
    public void Always_returns_scores_from_0_to_1()
    {
        var random = new Random(5);
        double[] odd = [double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.Epsilon, -0.0, 0, 1, -1];
        double Pick(double min, double max) => random.Next(200) == 0 ? odd[random.Next(odd.Length)] : min + (max - min) * random.NextDouble();
        var scored = 0;
        for (var round = 0; round < 50_000; round++)
        {
            double bass = random.NextDouble(), high = random.NextDouble() * 0.4;
            var history = new SpectrumFrame[random.Next(12)];
            for (var i = 0; i < history.Length; i++)
                history[i] = new(Pick(-40, -15), Pick(-12, 0), bass * Pick(0.8, 1), high * Pick(0.8, 1));
            var (b, h, c) = Predictor.Predict(history);
            Assert.True(b is >= 0 and <= 1 && h is >= 0 and <= 1 && c is >= 0 and <= 1, $"{b} {h} {c}");
            if (c > 0)
                scored++;
        }
        Assert.InRange(scored, 1_000, 49_000); // The test would mean little if nearly all abstained, or none.
    }

    [Fact]
    public void Repeats_itself_on_any_thread()
    {
        SpectrumFrame[][] histories = [Steady(Balanced), Steady(Boomy), Steady(Bright), With(3, Balanced), With(7, Bright)];
        var expected = histories.Select(h => new TonePredictor().Predict(h)).ToArray();
        Parallel.For(0, 10_000, i => Assert.Equal(expected[i % expected.Length], Predictor.Predict(histories[i % histories.Length])));
    }

    [Fact]
    public void Allocates_nothing_after_the_first_calls()
    {
        SpectrumFrame[][] histories = [Steady(Balanced), Steady(Boomy), With(3, new(double.NaN, 0, 0, 0))];
        long Run()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 3_000; i++)
                Predictor.Predict(histories[i % histories.Length]);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Run();
        Assert.Equal(0, Run());
    }

    [Fact]
    public void The_learned_numbers_make_sense()
    {
        foreach (var head in (ToneHead[])[ToneModel.Bass, ToneModel.High])
        {
            Assert.True(head.Weight > 0);
            Assert.InRange(head.No, 0.001, ToneModel.Yes);
        }
    }
}
