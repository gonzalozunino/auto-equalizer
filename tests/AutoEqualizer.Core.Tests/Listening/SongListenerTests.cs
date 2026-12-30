using System.Diagnostics;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using Xunit;

namespace AutoEqualizer.Core.Tests.Listening;

public class SongListenerTests
{
    private const int Rate = SongListener.Rate;

    /// <summary>Stereo noise with the spectrum of typical music, changed by <paramref name="change"/> dB at each frequency.</summary>
    private static float[] Music(double seconds, Func<double, double>? change = null, double gain = 0.05, int seed = 1)
    {
        // Sums many sines at random phases, evenly spread in pitch: exact levels, unlike filtered noise.
        var random = new Random(seed);
        var frames = 2 * Rate; // Repeated until it's long enough.
        var x = new float[frames * 2];
        const int perOctave = 16;
        for (var note = 21.0; note < 19800; note *= Math.Pow(2, 1.0 / perOctave))
        {
            var f = Math.Round(note * 2) / 2; // Whole turns in 2 s, so the repeats join without a click.
            var db = SongListener.TypicalDb(f) + 10 * Math.Log10(f / 1000) + (change?.Invoke(f) ?? 0);
            var a = gain * Math.Pow(10, db / 20);
            for (var ch = 0; ch < 2; ch++)
            {
                var phase = random.NextDouble() * 2 * Math.PI;
                var step = 2 * Math.PI * f / Rate;
                for (var n = 0; n < frames; n++) x[n * 2 + ch] += (float)(a * Math.Sin(phase + step * n));
            }
        }
        var all = new float[(int)(seconds * Rate) * 2];
        for (var i = 0; i < all.Length; i++) all[i] = x[i % x.Length];
        return all;
    }

    private static SongListener Hear(float[] x)
    {
        var listener = new SongListener();
        for (var i = 0; i < x.Length; i += 960) listener.Push(x.AsSpan(i, Math.Min(960, x.Length - i)));
        return listener;
    }

    /// <summary>The two versions of each of My Sound's first rounds, the strongest contrasts in the app.</summary>
    public static TheoryData<double[], double> FirstRounds()
    {
        var data = new TheoryData<double[], double>();
        foreach (var probe in new double[][] { [5.4, 6, 6, 3, 0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 2, 4, 6, 4, 2, 0], [0, 0, 0, 0, 0, 0, 0, 3, 6, 5.1] })
            foreach (var tilt in new[] { -9.0, 0, 9 }) data.Add(probe, tilt);
        return data;
    }

    [Theory]
    [MemberData(nameof(FirstRounds))]
    public void Tells_how_loud_a_change_is_in_the_last_four_seconds(double[] probe, double tilt)
    {
        // Bass-heavy, typical and bright music, with the equalizer applied to the sound itself and measured as BS.1770 says.
        double Song(double hz) => -tilt * Math.Log2(Math.Clamp(hz, 60, 8000) / 700) / 3.5;
        EqPreset more = EqPreset.Create(Genre.Flat, probe), less = EqPreset.Create(Genre.Flat, [.. probe.Select(p => -p)]);
        double Real(EqPreset preset) => Hear(Music(5, f => Song(f) + ParametricEq.BandsDb(preset, f), gain: 0.02)).Loudness();
        var recent = Hear(Music(5, Song, gain: 0.02)).Recent()!;
        Assert.Equal(Real(more) - Real(less), more.LoudnessWith(null, recent) - less.LoudnessWith(null, recent), 0.5);
    }

    [Fact]
    public void Remembers_only_the_last_four_seconds()
    {
        var bassy = Music(4.2, f => f < 200 ? 12 : 0);
        var listener = Hear(Music(3.8));
        Assert.Null(listener.Recent());
        for (var i = 0; i < 2; i++) listener.Push(bassy);
        var expected = Hear(bassy).Recent()!;
        Assert.All(listener.Recent()!.Zip(expected), pair => Assert.Equal(pair.First, pair.Second, 0.2));
        listener.Break();
        Assert.Null(listener.Recent());
        Assert.True(listener.Seconds > 11); // The totals stay.
        listener.Push(new float[SongListener.Rate * 2 * 5]);
        Assert.Null(listener.Recent()); // Silence has no tone.
    }

    [Fact]
    public void Typical_music_reads_as_balanced()
    {
        var reading = Hear(Music(21)).Read()!;
        Assert.All(reading.Zones, z => Assert.InRange(z, -1, 1));
        Assert.All(reading.Bands, b => Assert.InRange(b, -1.5, 1.5));
        Assert.Equal("Balanced", reading.Headline);
    }

    [Theory]
    [InlineData(45)] [InlineData(90)] [InlineData(180)] [InlineData(350)] [InlineData(3400)] [InlineData(8000)]
    public void Finds_where_a_zone_has_the_most(double hz)
    {
        var reading = Hear(Music(21, f => 6 * Math.Exp(-Math.Pow(Math.Log2(f / hz) / 0.35, 2)))).Read()!;
        Assert.InRange(reading.Strongest(hz / 1.8, hz * 1.8) / hz, 0.84, 1.19); // Within a quarter of an octave.
        var typical = Hear(Music(21)).Read()!;
        Assert.All(typical.Detail!.Skip(2).SkipLast(1), d => Assert.InRange(d, -3, 3));
    }

    [Theory]
    [InlineData(0, 3)] [InlineData(1, 3)] [InlineData(2, 3)] [InlineData(3, 3)] [InlineData(4, 3)] [InlineData(5, 3)]
    [InlineData(0, -3)] [InlineData(1, -3)] [InlineData(2, -3)] [InlineData(3, -3)] [InlineData(4, -3)] [InlineData(5, -3)]
    public void Finds_a_3_dB_change_in_its_zone_and_only_there(int zone, double db)
    {
        var z = SongZone.All[zone];
        var plain = Hear(Music(21)).Read()!;
        var changed = Hear(Music(21, f => f >= z.From && f < z.To ? db : 0)).Read()!;
        for (var i = 0; i < 6; i++)
            Assert.InRange(changed.Zones[i] - plain.Zones[i], (i == zone ? db : 0) - 0.5, (i == zone ? db : 0) + 0.5);
    }

    [Fact]
    public void The_players_volume_changes_nothing()
    {
        var loud = Hear(Music(21, gain: 0.05)).Read()!;
        var quiet = Hear(Music(21, gain: 0.0005)).Read()!;
        for (var i = 0; i < 6; i++) Assert.Equal(loud.Zones[i], quiet.Zones[i], 0.01);
        Assert.Equal(loud.PeakOverLoudness, quiet.PeakOverLoudness, 0.01);
    }

    [Fact]
    public void Comparison_does_not_mistake_the_slope_inside_an_octave_for_extra_processing()
    {
        const double hz = 1350;
        var preset = EqPreset.Create(Genre.Flat, [0, 0, 0, 0, 0, 0, 6, 0, 0, 0]);
        var tone = Enumerable.Range(0, SongListener.Rate * 7)
            .Select(i => (float)(0.05 * Math.Sin(2 * Math.PI * hz * (i / 2) / SongListener.Rate))).ToArray();
        var input = Hear(tone);
        Assert.Null(input.Recent());
        var expected = 6 * Math.Log2(hz / 1000);
        var output = Hear([.. tone.Select(x => (float)(x * Math.Pow(10, expected / 20)))]);
        Assert.Equal(expected, output.ComparisonBands()![5] - input.ComparisonBands()![5], 3);
        Assert.InRange(Math.Abs(output.ComparisonBands()![5] - input.ComparisonBands(preset)![5]), 0, 0.02);
    }

    [Fact]
    public void Comparison_ignores_silence_and_normalizes_the_number_of_windows()
    {
        Assert.Null(Hear(new float[SongListener.Rate * 2]).ComparisonBands());
        var excerpt = Music(3.5);
        var listener = Hear(excerpt);
        var first = listener.ComparisonBands()!;
        listener.Break();
        listener.Push(excerpt);
        foreach (var (a, b) in first.Zip(listener.ComparisonBands()!)) Assert.Equal(a, b, 6);
    }

    [Fact]
    public void An_equalizer_filter_shows_up_where_it_acts()
    {
        var filter = new ParametricEq([new PeqFilter(FilterType.Peak, 3500, 8, 1)]);
        var reading = Hear(Music(21, f => filter.ResponseDb(f))).Read()!;
        Assert.True(reading.Zones[4] > SongZone.Noticeable);
        Assert.Equal("Crisp", reading.Headline);
    }

    [Fact]
    public void Loudness_follows_the_standard()
    {
        // EBU Tech 3341, case 1: a stereo 1 kHz sine at -23 dBFS reads -23 LUFS, within 0.1.
        var x = new float[Rate * 21 * 2];
        for (var i = 0; i < x.Length; i++) x[i] = (float)(Math.Pow(10, -23 / 20.0) * Math.Sin(2 * Math.PI * 1000 * (i / 2) / Rate));
        Assert.Equal(-23, Hear(x).Loudness(), 0.1);
    }

    [Fact]
    public void Contrast_follows_the_standard()
    {
        // EBU Tech 3342, case 1: 20 s at -20 dBFS and 20 s at -30 dBFS have a range of 10 LU, within 1.
        var x = new float[Rate * 80 * 2];
        for (var i = 0; i < x.Length; i++)
            x[i] = (float)(Math.Pow(10, (i / 2 / Rate / 20 % 2 == 0 ? -20 : -30) / 20.0) * Math.Sin(2 * Math.PI * 1000 * (i / 2) / Rate));
        var reading = Hear(x).Read()!;
        Assert.InRange(reading.Contrast!.Value, 9, 11);
        Assert.Equal("Big", reading.ContrastWord);
    }

    [Fact]
    public void Silence_doesnt_count_and_short_songs_have_no_reading()
    {
        var music = Music(15);
        var listener = Hear(music);
        listener.Push(new float[Rate * 2 * 30]);
        Assert.Null(listener.Read());
        Assert.InRange(listener.Seconds, 14.8, 15.2);
        listener.Push(music);
        Assert.NotNull(listener.Read());
        Assert.Null(listener.Read()!.Contrast); // It needs a minute.
    }

    [Fact]
    public void Broken_samples_dont_spoil_it()
    {
        var x = Music(21);
        for (var i = 0; i < x.Length; i += 50001) x[i] = i % 2 == 0 ? float.NaN : float.PositiveInfinity;
        Assert.All(Hear(x).Read()!.Zones, z => Assert.True(double.IsFinite(z)));
    }

    [Theory]
    [InlineData(new double[] { 7, 5, 0, 0, -4, 0 }, "Deep bass · Soft detail")]
    [InlineData(new double[] { -4, 5, 0, 0, 0, 0 }, "Little deep bass · Strong bass")]
    [InlineData(new double[] { 0, 0, 0, 3.5, 4, 5 }, "Crisp · Bright")]
    [InlineData(new double[] { 0, 0, 0, 7, 0, -5 }, "Prominent mids · Dark")]
    [InlineData(new double[] { 2, -2, 1, 0, 0, 2.9 }, "Balanced")]
    public void Headline_says_the_most_important(double[] zones, string expected) =>
        Assert.Equal(expected, new SongReading(new double[10], zones, 10, null, 30).Headline);

    [Fact]
    public void It_is_much_faster_than_the_music()
    {
        var x = Music(5);
        var listener = new SongListener();
        listener.Push(x);
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 6; i++) listener.Push(x);
        listener.Read();
        Assert.True(clock.Elapsed.TotalSeconds < 3, $"30 s of music took {clock.Elapsed.TotalSeconds:0.00} s."); // 10% of one core at worst.
    }
}
