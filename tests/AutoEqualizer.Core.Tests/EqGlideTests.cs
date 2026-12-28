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
        glide.Commit(atQuarter);

        // At t = 0.5, cubic ease-out: 1 - (0.5)^3 = 0.875 -> 8 * 0.875 = 7.0
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(300), out var atHalf));
        Assert.Equal(7.0, atHalf[0]);
        Assert.True(glide.IsActive);
        glide.Commit(atHalf);

        // Second half moves less than first half (ease-out).
        Assert.True(atQuarter[0] - at0[0] > atHalf[0] - atQuarter[0]);

        // At t >= 1, completes cleanly with exact target and IsActive = false.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(500), out var atEnd));
        Assert.Equal(8.0, atEnd[0]);
        Assert.False(glide.IsActive);
        Assert.True(glide.HasUnappliedTarget);
        glide.Commit(atEnd);
        Assert.False(glide.HasUnappliedTarget);
        Assert.Equal(target, glide.Current);
        Assert.Equal(target, glide.Target);

        // Subsequent steps after completion and commit return false.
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
                glide.Commit(gains);
                emitted++;
            }
        }

        // Moving 0.0 -> 0.2 in 0.1 dB steps can emit at most 2 distinct frames (0.1 and 0.2).
        Assert.Equal(2, emitted);
        Assert.Equal(0.2, glide.Current[0]);
        Assert.False(glide.IsActive);
        Assert.False(glide.HasUnappliedTarget);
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
        glide.Commit(halfway);

        // Retarget downward to -1.0 dB at t = 200 ms.
        Assert.True(glide.Start(Band(-1), TimeSpan.FromMilliseconds(200)));
        Assert.True(glide.IsActive);
        Assert.Equal(7.0, glide.Current[0]);

        // 200 ms later (halfway through new glide): 7.0 + (-1 - 7) * 0.875 = 0.0 dB.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(400), out var nextHalf));
        Assert.Equal(0.0, nextHalf[0]);
        glide.Commit(nextHalf);

        // Complete at 600 ms.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(600), out var end));
        Assert.Equal(-1.0, end[0]);
        glide.Commit(end);
        Assert.False(glide.IsActive);
        Assert.False(glide.HasUnappliedTarget);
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
        Assert.False(glide.HasUnappliedTarget);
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

    [Fact]
    public void Rock_to_Metal_failed_write_at_315ms_retries_on_later_ticks_and_completion()
    {
        var glide = new EqGlide(); // 420 ms default
        var rock = DefaultPresets.For(Genre.Rock).Gains;
        var metal = DefaultPresets.For(Genre.Metal).Gains;
        glide.Snap(rock);

        Assert.True(glide.Start(metal, TimeSpan.Zero));
        Assert.True(glide.HasUnappliedTarget);

        // Ticks 45..270 ms succeed and commit.
        for (var ms = 45; ms <= 270; ms += 45)
        {
            if (glide.Step(TimeSpan.FromMilliseconds(ms), out var gains))
                glide.Commit(gains);
        }

        // At 315 ms, Rock -> Metal reaches the final quantized bands, but the APO write fails (Commit not called).
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(315), out var at315));
        Assert.True(EqGlide.SameQuantized(metal, at315));
        Assert.True(glide.IsActive);
        Assert.True(glide.HasUnappliedTarget);

        // Later ticks MUST still emit the unapplied Metal target!
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(360), out var at360));
        Assert.True(EqGlide.SameQuantized(metal, at360));
        Assert.True(glide.HasUnappliedTarget);

        // Persistent failure through completion (450 ms): IsActive becomes false, HasUnappliedTarget stays true.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(450), out var at450));
        Assert.True(EqGlide.SameQuantized(metal, at450));
        Assert.False(glide.IsActive);
        Assert.True(glide.HasUnappliedTarget);

        // Even after completion, Step keeps returning true until Commit succeeds.
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(495), out var retry));
        Assert.True(EqGlide.SameQuantized(metal, retry));

        // Once the retry write succeeds and commits, HasUnappliedTarget clears and Step stops emitting.
        glide.Commit(retry);
        Assert.False(glide.HasUnappliedTarget);
        Assert.False(glide.Step(TimeSpan.FromMilliseconds(540), out _));
    }

    [Fact]
    public void Uncommitted_snap_keeps_HasUnappliedTarget_and_Start_reemits_target()
    {
        var glide = new EqGlide();
        var rock = DefaultPresets.For(Genre.Rock).Gains;
        var metal = DefaultPresets.For(Genre.Metal).Gains;
        glide.Snap(rock, committed: true);

        // Snapping to Metal without committing (simulated failed write) leaves HasUnappliedTarget true.
        glide.Snap(metal, committed: false);
        Assert.False(glide.IsActive);
        Assert.True(glide.HasUnappliedTarget);

        // Start targeting the same Metal curve still returns true so the unapplied target gets written.
        Assert.True(glide.Start(metal, TimeSpan.FromMilliseconds(100)));
        Assert.True(glide.Step(TimeSpan.FromMilliseconds(100), out var gains));
        Assert.True(EqGlide.SameQuantized(metal, gains));

        glide.Commit(gains);
        Assert.False(glide.HasUnappliedTarget);
        Assert.False(glide.Start(metal, TimeSpan.FromMilliseconds(200)));
    }
}
