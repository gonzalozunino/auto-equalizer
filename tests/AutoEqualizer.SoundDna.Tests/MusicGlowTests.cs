using AutoEqualizer.Controls;

namespace AutoEqualizer.SoundDna.Tests;

public class MusicGlowTests
{
    [Fact]
    public void Flat_segments_do_not_overshoot()
    {
        var line = MiniCurve.Smooth([new(0, 0), new(10, 10), new(20, 10), new(30, 0)]);
        Assert.Equal(10, line.Bounds.Bottom, 5);
        Assert.Equal(0, line.Bounds.Top, 5);
    }

    [Fact]
    public void Pulse_follows_attacks_and_decays_in_silence()
    {
        var envelope = new MusicGlow.Envelope();
        Assert.Equal(0, envelope.Step(0));
        for (var i = 0; i < 100; i++) envelope.Step(.2f);
        var steady = envelope.Step(.2f);
        var hit = envelope.Step(.85f);
        Assert.True(hit > steady + .35);
        Assert.InRange(envelope.Step(0), .3, hit);
        for (var i = 0; i < 40; i++) envelope.Step(0);
        Assert.InRange(envelope.Step(float.NaN), 0, .005);
    }
}
