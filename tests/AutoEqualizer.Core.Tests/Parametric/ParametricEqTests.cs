using System.Globalization;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Parametric;
using Xunit;

public class ParametricEqTests
{
    private static readonly EqPreset Flat = DefaultPresets.For(Genre.Flat);

    // Overlapping bass boosts: neither one is above 4 dB, but together they pass 5.
    private static readonly ParametricEq Example = new(
    [
        new(FilterType.LowShelf, 105, 4, 0.7),
        new(FilterType.Peak, 70, 2.5, 1),
        new(FilterType.Peak, 250, -2, 1),
        new(FilterType.Peak, 3000, 1.5, 1.2),
        new(FilterType.Peak, 6500, -1.5, 2),
    ]);

    [Theory]
    [InlineData(FilterType.Peak, 1000, 6)]
    [InlineData(FilterType.Peak, 20, 0)]
    [InlineData(FilterType.LowShelf, 1, 6)]
    [InlineData(FilterType.LowShelf, 1000, 3)]
    [InlineData(FilterType.LowShelf, 23000, 0)]
    [InlineData(FilterType.HighShelf, 1, 0)]
    [InlineData(FilterType.HighShelf, 1000, 3)]
    [InlineData(FilterType.HighShelf, 23000, 6)]
    public void FiltersReachTheirGain(FilterType type, double hz, double expected) =>
        Assert.Equal(expected, new PeqFilter(type, 1000, 6, 0.71).ResponseDb(hz, 48000), 0.05);

    [Theory]
    [InlineData(FilterType.LowPass, 100, 0)]
    [InlineData(FilterType.LowPass, 1000, -3.01)]
    [InlineData(FilterType.HighPass, 1000, -3.01)]
    [InlineData(FilterType.HighPass, 100, -40)]
    public void PassesCutBeyondTheirFrequency(FilterType type, double hz, double expected) =>
        Assert.Equal(expected, new PeqFilter(type, 1000, 0, 0.71).ResponseDb(hz, 48000), 0.1);

    /// <summary>Levels captured on a real PC with Equalizer APO playing this filter, on two outputs.</summary>
    [Theory]
    [InlineData(48000)]
    [InlineData(44100)]
    public void MatchesWhatEqualizerApoPlayed(int rate)
    {
        var filter = new PeqFilter(FilterType.Peak, 1000, -6, 4);
        (int Hz, double Db)[] heard = [(62, 0), (125, 0), (250, 0), (500, -0.2), (1000, -6), (2000, -0.2), (4000, 0), (8000, 0)];
        foreach (var (hz, db) in heard) Assert.Equal(db, filter.ResponseDb(hz, rate), 0.1);
    }

    /// <summary>Runs audio through the filters, sample by sample, and compares with the curve.</summary>
    [Theory]
    [InlineData(63)]
    [InlineData(250)]
    [InlineData(3000)]
    [InlineData(6500)]
    [InlineData(12000)]
    public void CurveMatchesFilteredAudio(double hz)
    {
        var output = Play(Example, hz, amplitude: 1);
        // The last second holds whole cycles, long after the filters have settled.
        var rms = Math.Sqrt(output[^48000..].Average(x => x * x));
        Assert.Equal(Example.ResponseDb(hz), 20 * Math.Log10(rms * Math.Sqrt(2)), 0.01);
    }

    [Fact]
    public void PeakCountsOverlappingFilters()
    {
        Assert.Equal(4, Example.Filters.Max(f => f.GainDb));
        Assert.Equal(5.77, Example.PeakDb(Flat), 0.05);
    }

    [Fact]
    public void AFullScaleToneDoesNotClipAtThePeak()
    {
        var preamp = Math.Pow(10, Flat.PreampWith(Example) / 20);
        Assert.True(Play(Example, 63, preamp).Max(Math.Abs) < 1);
    }

    [Fact]
    public void PreampLeavesRoomForPresetAndFiltersTogether()
    {
        foreach (var preset in DefaultPresets.All)
        {
            var room = -preset.PreampWith(Example) - Example.PeakDb(preset);
            Assert.True(room >= EqPreset.SafetyMargin - 1e-9, $"{preset.Genre}: {room:0.00} dB");
        }
    }

    /// <summary>On a flat curve every point ties with its neighbors, and looking for the top of each would be very slow.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, -4)] // They cancel out, except for rounding.
    public void AFlatCurveIsAsFastAsAnyOther(double gain, double opposite)
    {
        static ParametricEq Chain(double a, double b) =>
            new(Enumerable.Range(0, 20).Select(i => new PeqFilter(FilterType.Peak, 100 * (i / 2 + 1), i % 2 == 0 ? a : b, 1)));
        static TimeSpan Fastest(ParametricEq eq) => Enumerable.Range(0, 8).Min(_ =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            eq.PeakDb(Flat);
            return clock.Elapsed;
        });
        var usual = Fastest(Chain(4, 4));
        Assert.Equal(0, Chain(gain, opposite).PeakDb(Flat), 6);
        var flat = Fastest(Chain(gain, opposite));
        Assert.True(flat < usual * 6, $"{flat.TotalMilliseconds:0.0} ms, against {usual.TotalMilliseconds:0.0} ms.");
    }

    [Fact]
    public void PeakFindsANarrowFilterBetweenGridSteps() =>
        Assert.Equal(6, new ParametricEq([new(FilterType.Peak, 1013.7, 6, 10)]).PeakDb(Flat), 0.01);

    /// <summary>
    /// Peaks between the steps of a plain grid, below 20 Hz and above 20 kHz. A full-scale tone there must not clip
    /// with the pre-amp that ends up in the file.
    /// </summary>
    [Theory]
    [InlineData(FilterType.HighShelf, 18810, 10, 44100, 19745)]
    [InlineData(FilterType.LowShelf, 20, 0.71, 48000, 10)]
    [InlineData(FilterType.HighShelf, 20000, 0.71, 44100, 21500)]
    [InlineData(FilterType.HighShelf, 20000, 0.71, 192000, 60000)]
    public void TheRenderedPreampProtectsAFullScaleTone(FilterType type, double fc, double q, int rate, double hz)
    {
        var eq = new ParametricEq([new(type, fc, 12, q)]);
        var line = ApoConfig.RenderPreset(Flat, filters: eq).Split('\n').Single(x => x.StartsWith("Preamp: "));
        var preamp = double.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);
        var peak = Play(eq, hz, Math.Pow(10, preamp / 20), rate).Max(Math.Abs);
        Assert.True(peak <= 1, $"{hz} Hz at {rate} Hz reached {20 * Math.Log10(peak):0.00} dBFS with {line.Trim()}");
    }

    /// <summary>Compares with a scan of the whole digital spectrum that is far too slow for the app.</summary>
    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    [InlineData(192000)]
    public void NothingIsAboveThePeak(int rate)
    {
        var random = new Random(rate);
        for (var round = 0; round < 40; round++)
        {
            var eq = new ParametricEq(Enumerable.Range(0, random.Next(1, 8)).Select(_ =>
            {
                var type = (FilterType)random.Next(5);
                var gain = type is FilterType.LowPass or FilterType.HighPass ? 0 : random.NextDouble() * 40 - 20;
                return new PeqFilter(type, 10 * Math.Pow(2000, random.NextDouble()), gain, 0.1 * Math.Pow(100, random.NextDouble()));
            }));
            var preset = DefaultPresets.All.ElementAt(random.Next(DefaultPresets.All.Count));
            var top = 0.0;
            for (var hz = 1.0; hz < rate / 2.0; hz *= 1.0005)
                top = Math.Max(top, eq.ResponseDb(hz, rate) + ParametricEq.BandsDb(preset, hz));
            for (var hz = rate / 2.0 - 0.5; hz > rate * 0.4; hz -= rate / 100000.0)
                top = Math.Max(top, eq.ResponseDb(hz, rate) + ParametricEq.BandsDb(preset, hz));
            Assert.True(eq.PeakDb(preset) >= top - 0.01,
                $"Round {round}: {top:0.00} dB, found {eq.PeakDb(preset):0.00}. {string.Join("; ", eq.Filters)}");
        }
    }

    /// <summary>Five narrow cuts at the band centers barely change how loud music is, so the pre-amp still has to act.</summary>
    [Fact]
    public void NarrowFiltersCountOnlyForWhatTheyTakeAway()
    {
        var narrow = new ParametricEq(new[] { 125, 250, 500, 1000, 2000 }.Select(hz => new PeqFilter(FilterType.Peak, hz, -12, 10)));
        Assert.InRange(EqPreset.TargetLoudness - Flat.PreampWith(narrow), -2, -1);
        // The same cuts away from the centers are worth about the same.
        var moved = new ParametricEq(new[] { 150, 300, 600, 1200, 2400 }.Select(hz => new PeqFilter(FilterType.Peak, hz, -12, 10)));
        Assert.Equal(Flat.PreampWith(narrow), Flat.PreampWith(moved), 0.3);
    }

    /// <summary>A filter that does almost nothing must not move the pre-amp of any preset.</summary>
    [Fact]
    public void AVerySmallFilterBarelyMovesThePreamp()
    {
        var tiny = new ParametricEq([new(FilterType.Peak, 1000, -0.1, 1)]);
        foreach (var preset in DefaultPresets.All) Assert.Equal(preset.Preamp, preset.PreampWith(tiny), 0.1);
    }

    [Fact]
    public void NoFiltersChangesNothing()
    {
        var none = new ParametricEq([]);
        foreach (var preset in DefaultPresets.All)
        {
            Assert.Equal(preset.Preamp, preset.PreampWith(none));
            Assert.Equal(ApoConfig.RenderPreset(preset), ApoConfig.RenderPreset(preset, filters: none));
            Assert.Equal(preset.Headroom, none.PeakDb(preset), 9);
        }
    }

    [Fact]
    public void ComparisonCutStillApplies()
    {
        var quiet = EqPreset.Create(Genre.Flat, 12, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Assert.True(Flat.MatchCut(quiet) > 0);
        Assert.Equal(Flat.PreampWith(Example) - Flat.MatchCut(quiet, Example), Flat.MatchTo(quiet).PreampWith(Example), 9);
    }

    [Fact]
    public void RendersEqualizerApoFilters()
    {
        var filters = new ParametricEq(
        [
            new(FilterType.LowShelf, 105, 4, 0.7), new(FilterType.HighShelf, 10000, -1.25, 0.7),
            new(FilterType.Peak, 1000, -6, 4), new(FilterType.HighPass, 20, 0, 0.71), new(FilterType.LowPass, 18000, 0, 0.71),
        ]);
        var lines = ApoConfig.RenderPreset(Flat, filters: filters).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Preamp: -", lines[1]);
        Assert.StartsWith("GraphicEQ: ", lines[2]);
        Assert.Equal(
        [
            "Filter: ON LSC Fc 105.0 Hz Gain 4.0 dB Q 0.70",
            "Filter: ON HSC Fc 10000.0 Hz Gain -1.2 dB Q 0.70",
            "Filter: ON PK Fc 1000.0 Hz Gain -6.0 dB Q 4.00",
            "Filter: ON HPQ Fc 20.0 Hz Q 0.71",
            "Filter: ON LPQ Fc 18000.0 Hz Q 0.71",
        ], lines[3..]);
    }

    [Theory]
    [InlineData(FilterType.Peak, 5, 0, 1)]
    [InlineData(FilterType.Peak, 21000, 0, 1)]
    [InlineData(FilterType.Peak, double.NaN, 0, 1)]
    [InlineData(FilterType.Peak, 1000, 21, 1)]
    [InlineData(FilterType.Peak, 1000, double.NaN, 1)]
    [InlineData(FilterType.Peak, 1000, 0, 0)]
    [InlineData(FilterType.Peak, 1000, 0, double.NaN)]
    [InlineData(FilterType.LowPass, 1000, 3, 1)]
    [InlineData((FilterType)99, 1000, 0, 1)]
    public void RejectsImpossibleFilters(FilterType type, double fc, double gain, double q) =>
        Assert.ThrowsAny<ArgumentException>(() => new PeqFilter(type, fc, gain, q));

    [Fact]
    public void RejectsTooManyFilters() => Assert.Throws<ArgumentException>(() =>
        new ParametricEq(Enumerable.Repeat(new PeqFilter(FilterType.Peak, 1000, 1, 1), ParametricEq.MaxFilters + 1)));

    /// <summary>Two seconds of a tone through the chain.</summary>
    private static double[] Play(ParametricEq eq, double hz, double amplitude, int rate = 48000)
    {
        var x = Enumerable.Range(0, 2 * rate).Select(n => amplitude * Math.Sin(2 * Math.PI * hz * n / rate)).ToArray();
        foreach (var filter in eq.Filters)
        {
            var (b0, b1, b2, a0, a1, a2) = filter.Coefficients(rate);
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (var n = 0; n < x.Length; n++)
            {
                var y = (b0 * x[n] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0;
                (x2, x1, y2, y1) = (x1, x[n], y1, y);
                x[n] = y;
            }
        }
        return x;
    }
}
