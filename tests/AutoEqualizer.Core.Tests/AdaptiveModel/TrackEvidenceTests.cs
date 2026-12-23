using AutoEqualizer.Core.AdaptiveModel;
using Xunit;

public class TrackEvidenceTests
{
    private static readonly ToneEstimate Normal = new(0.4, 0.04), Boomy = new(0.9, 0.01);

    private static TrackWindow Window(int size, bool trimmed, params double[] bass)
    {
        var window = new TrackWindow(size, trimmed);
        for (var i = 0; i < bass.Length; i++)
            window.Add(i, new(bass[i], -bass[i]));
        return window;
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(10)]
    public void Waits_for_enough_different_tracks(int size)
    {
        var window = new TrackWindow(size, trimmed: false);
        for (var i = 0; i < size; i++)
        {
            Assert.Null(window.Combined);
            window.Add(i, Normal);
        }
        Assert.Equal(Normal, window.Combined);
    }

    [Theory]
    [InlineData(false, 3)] // Median of 1 2 3 4 100.
    [InlineData(true, 3)] // Mean of 2 3 4.
    public void Combines_five_tracks(bool trimmed, double expected)
    {
        var combined = Window(5, trimmed, 100, 1, 3, 2, 4).Combined!.Value;
        Assert.Equal(expected, combined.Bass, 9);
        Assert.Equal(-expected, combined.High, 9);
    }

    [Theory]
    [InlineData(false, 5.5)] // Mean of the middle two, 5 and 6.
    [InlineData(true, 5.5)] // Mean of 3 to 8.
    [InlineData(false, 5.5, -1000)]
    [InlineData(true, 5.5, -1000)]
    public void Combines_ten_tracks(bool trimmed, double expected, double lowest = 1) =>
        Assert.Equal(expected, Window(10, trimmed, lowest, 2, 3, 4, 5, 6, 7, 8, 9, 1000).Combined!.Value.Bass, 9);

    [Theory]
    [InlineData(3, false)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(10, false)]
    [InlineData(10, true)]
    public void One_unusual_track_changes_nothing(int size, bool trimmed)
    {
        var window = new TrackWindow(size, trimmed);
        for (var i = 0; i < 3 * size; i++)
        {
            window.Add(i, i == size + 1 ? Boomy : Normal);
            if (window.Combined is { } combined)
                Assert.Equal(Normal.Bass, combined.Bass, 9);
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.25, 2)]
    [InlineData(0.375, 2.5)]
    [InlineData(1, 100)]
    public void Quantiles_go_from_the_lowest_track_to_the_highest(double q, double expected) =>
        Assert.Equal(expected, Window(5, false, 100, 1, 3, 2, 4).Quantile(q)!.Value.Bass, 9);

    [Fact]
    public void Quantiles_order_each_band_on_its_own_and_wait_for_enough_tracks()
    {
        Assert.Null(Window(5, false, 1, 2, 3, 4).Quantile(0));
        Assert.Equal(new ToneEstimate(1, -3), Window(3, false, 3, 1, 2).Quantile(0)); // High is minus bass here.
    }

    /// <summary>What the 15-track rule rests on: a fault moves the lowest track and leaves the spread as it was.</summary>
    [Fact]
    public void A_fault_on_every_track_moves_the_lowest_one_and_a_taste_with_exceptions_does_not()
    {
        static (double Low, double Spread) Of(TrackWindow w) => (w.Quantile(0)!.Value.Bass, w.Quantile(1)!.Value.Bass - w.Quantile(0)!.Value.Bass);
        var (low, spread) = Of(Window(5, false, -2, -1, 0, 1, 2));
        var fault = Of(Window(5, false, 0, 1, 2, 3, 4));
        Assert.Equal((low + 2, spread), fault);
        Assert.Equal(low, Of(Window(5, false, -2, 2, 2, 2, 2)).Low);
    }

    [Fact]
    public void Old_tracks_make_room_for_new_ones()
    {
        var window = Window(3, false, 1, 1, 1);
        window.Add(10, new(9, 9));
        Assert.Equal(1, window.Combined!.Value.Bass);
        window.Add(11, new(9, 9)); // Two of three have changed.
        Assert.Equal(9, window.Combined!.Value.Bass);
    }

    [Fact]
    public void A_repeated_song_counts_once_with_its_latest_estimate()
    {
        var window = new TrackWindow(3, trimmed: false);
        for (var i = 0; i < 20; i++)
            window.Add(7, Boomy);
        window.Add(1, Normal);
        Assert.Null(window.Combined);
        window.Add(2, Normal);
        Assert.Equal(Normal, window.Combined);
        window.Add(1, Boomy); // Same song, now boomy: it replaces its own estimate.
        Assert.Equal(Boomy, window.Combined);
    }

    [Fact]
    public void Another_device_starts_over()
    {
        var window = new TrackWindow(3, trimmed: false);
        Assert.True(window.UseDevice("speaker"));
        for (var i = 0; i < 3; i++)
            window.Add(i, Boomy);
        Assert.False(window.UseDevice("speaker"));
        Assert.Equal(Boomy, window.Combined);

        Assert.True(window.UseDevice("headphones"));
        Assert.Null(window.Combined);
        Assert.True(window.UseDevice("speaker")); // Coming back starts over as well.
        Assert.Null(window.Combined);
    }

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void Skips_estimates_that_are_not_numbers(double bass, double high)
    {
        var window = Window(3, false, 1, 1);
        window.Add(5, new(bass, high));
        Assert.Null(window.Combined);
    }

    [Fact]
    public void A_summary_is_the_median_within_half_a_step()
    {
        var random = new Random(3);
        var summary = new TrackSummary(0, 1);
        foreach (var seconds in (int[])[11, 201, 1501])
        {
            var values = Enumerable.Range(0, seconds).Select(_ => random.NextDouble()).ToArray();
            foreach (var value in values)
                summary.Add(value);
            Assert.InRange(summary.Take()!.Value - values.Order().ElementAt(seconds / 2), -0.000501, 0.000501);
        }
    }

    [Fact]
    public void A_summary_needs_ten_usable_seconds_and_starts_again_after_each_track()
    {
        var summary = new TrackSummary(0, 1);
        for (var i = 0; i < 9; i++)
            summary.Add(0.5);
        summary.Add(double.NaN);
        Assert.Null(summary.Take());
        for (var i = 0; i < 10; i++)
            summary.Add(0.2);
        Assert.Equal(0.2, summary.Take()!.Value, 2);
        Assert.Null(summary.Take());
    }

    [Fact]
    public void Values_out_of_range_count_at_the_ends()
    {
        var summary = new TrackSummary(0, 1);
        for (var i = 0; i < 10; i++)
            summary.Add(1e300);
        Assert.Equal(1, summary.Take()!.Value, 2);
        for (var i = 0; i < 10; i++)
            summary.Add(-1e300);
        Assert.Equal(0, summary.Take()!.Value, 2);
    }

    [Fact]
    public void Allocates_nothing_once_running()
    {
        var window = new TrackWindow(10, trimmed: true);
        var summary = new TrackSummary(0, 1);
        long Run()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 3_000; i++)
            {
                summary.Add(0.4);
                if (i % 20 == 19 && summary.Take() is { } bass)
                    window.Add(i, new(bass, 0));
                _ = window.Combined;
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Run();
        Assert.Equal(0, Run());
    }
}
