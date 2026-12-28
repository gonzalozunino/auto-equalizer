using AutoEqualizer.Core;
using Xunit;

namespace AutoEqualizer.Core.Tests;

public class EqGlideTests
{
    private static double[] Band(double first, double rest = 0)
    {
        var gains = new double[EqBands.Count];
        gains[0] = first;
        for (var i = 1; i < gains.Length; i++) gains[i] = rest;
        return gains;
    }

    [Fact]
    public void Cubic_ease_out_reaches_exact_endpoints_and_eases_fast_then_slow()
    {
        var glide = new EqGlide(TimeSpan.FromMilliseconds(400));
        var start = Band(0);
        var target = Band(8);
        glide.Snap(start);

        Assert.True(glide.Start(target, TimeSpan.FromMilliseconds(100)));
        Assert.True(glide.IsActive);

        // At t = 0, still at start -> no change from snapped start.
        Assert.False(glide.Step(TimeSpan.FromMilliseconds(100), out var at0));
        Assert.Equal(0, at0[0]);

        // At t = 0.25, cubic ease-out: 1 - (0.75)^3 = 0.578125 -> 8 * 0.578125 = 4.625 -> 4.6
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(200), out var atQuarter));
        Assert.Equal(4.6, atQuarter[0]);
        Assert.True(glide.IsActive);

        // At t = 0.5, cubic ease-out: 1 - (0.5)^3 = 0.875 -> 8 * 0.875 = 7.0
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(300), out var atHalf));
        Assert.Equal(7.0, atHalf[0]);
        Assert.True(glide.IsActive);

        // Second half moves less than first half (ease-out).
        Assert.True(atQuarter[0] - at0[0] > atHalf[0] - atQuarter[0]);

        // At t >= 1, completes cleanly with exact target and IsActive = false.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(500), out var atEnd));
        Assert.Equal(8.0, atEnd[0]);
        Assert.False(glide.IsActive);
        Assert.Equal(target, glide.Current);
        Assert.Equal(target, glide.Target);

        // Subsequent steps after completion return false.
        Assert.False(glide.Step(TimeSpan.FromMilliseconds(600), out var afterEnd));
        Assert.Equal(8.0, afterEnd[0]);
    }

    [Fact]
    public void Step_deduplicates_unchanged_quantized_frames()
    {
        var glide = new EqGlide(TimeSpan.FromMilliseconds(400));
        glide.Snap(Band(0));
        Assert.True(glide.Start(Band(0.2), TimeSpan.Zero));

        var emitted = 0;
        var previous = 0.0;
        for (var ms = 10; ms <= 450; ms += 10)
        {
            if (glide.Step(TimeSpan.FromMilliseconds(ms), out var gains))
            {
                Assert.NotEqual(previous, gains[0]);
                previous = gains[0];
                emitted++;
            }
        }

        // Moving 0.0 -> 0.2 in 0.1 dB steps can emit at most 2 distinct frames (0.1 and 0.2).
        Assert.Equal(2, emitted);
        Assert.Equal(0.2, glide.Current[0]);
        Assert.False(glide.IsActive);
    }

    [Fact]
    public void Mid_glide_retargeting_continues_from_current_interpolated_position()
    {
        var glide = new EqGlide(TimeSpan.FromMilliseconds(400));
        glide.Snap(Band(0));
        Assert.True(glide.Start(Band(8), TimeSpan.Zero));

        // Halfway (t = 0.5): cubic ease-out is at 7.0 dB.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(200), out var halfway));
        Assert.Equal(7.0, halfway[0]);

        // Retarget downward to -1.0 dB at t = 200 ms.
        Assert.True(glide.Start(Band(-1), TimeSpan.FromMilliseconds(200)));
        Assert.True(glide.IsActive);
        Assert.Equal(7.0, glide.Current[0]);

        // 200 ms later (halfway through new glide): 7.0 + (-1 - 7) * 0.875 = 0.0 dB.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(400), out var nextHalf));
        Assert.Equal(0.0, nextHalf[0]);

        // Complete at 600 ms.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(600), out var end));
        Assert.Equal(-1.0, end[0]);
        Assert.False(glide.IsActive);
    }

    [Fact]
    public void Snap_cancels_active_glide_immediately()
    {
        var glide = new EqGlide(TimeSpan.FromMilliseconds(400));
        glide.Snap(Band(0));
        Assert.True(glide.Start(Band(6), TimeSpan.Zero));
        Assert.True(glide.IsActive);

        var snapped = Band(-3, 1.5);
        glide.Snap(snapped);

        Assert.False(glide.IsActive);
        Assert.Equal(snapped, glide.Current);
        Assert.Equal(snapped, glide.Target);
        Assert.False(glide.Step(TimeSpan.FromMilliseconds(100), out var after));
        Assert.Equal(snapped, after);
    }

    [Fact]
    public void Start_returns_false_when_already_at_target_within_tolerance()
    {
        var glide = new EqGlide();
        glide.Snap(Band(3.0, -2.0));

        Assert.False(glide.Start(Band(3.0, -2.0), TimeSpan.FromMilliseconds(100)));
        Assert.False(glide.IsActive);

        // Within 0.05 dB quantizes to the same 0.1 dB value.
        Assert.False(glide.Start(Band(3.04, -2.04), TimeSpan.FromMilliseconds(200)));
        Assert.False(glide.IsActive);

        // 0.1 dB away starts gliding.
        Assert.True(glide.Start(Band(3.1, -2.0), TimeSpan.FromMilliseconds(300)));
        Assert.True(glide.IsActive);
    }

    [Fact]
    public void Clamps_gains_within_preset_bounds_and_quantizes_to_tenth_db()
    {
        var glide = new EqGlide(TimeSpan.FromMilliseconds(200));
        var extreme = new double[] { 20, -25, 3.149, -0.04, 12.5, -12.1, 0, 0.06, -0.06, 5.55 };
        glide.Snap(extreme);

        Assert.Equal(
            [EqPreset.MaxGain, EqPreset.MinGain, 3.1, 0.0, EqPreset.MaxGain, EqPreset.MinGain, 0.0, 0.1, -0.1, 5.6],
            glide.Current);

        Assert.True(glide.Start(Band(99, -99), TimeSpan.Zero));
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(200), out var end));
        Assert.Equal(EqPreset.MaxGain, end[0]);
        Assert.Equal(EqPreset.MinGain, end[1]);
    }

    [Fact]
    public void SameQuantized_compares_at_tenth_db_precision()
    {
        Assert.True(EqGlide.SameQuantized(Band(1.04), Band(1.01)));
        Assert.False(EqGlide.SameQuantized(Band(1.04), Band(1.06)));
        Assert.True(EqGlide.SameQuantized(Band(15), Band(12)));
    }
}
