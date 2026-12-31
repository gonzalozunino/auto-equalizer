using AutoEqualizer.Controls;
using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.SoundDna.Tests;

public class MusicGlowTests
{
    [Fact]
    public void Every_bar_has_a_distinct_peak_and_silence_clears_it()
    {
        for (int i = 0; i < SongListener.SpectrumCount; i++)
        {
            var listener = new SongListener();
            double hz = SongListener.SpectrumEdgeHz(i);
            Assert.True(hz < SongListener.SpectrumEdgeHz(i + 1));
            var samples = new float[16384];
            for (int j = 0; j < samples.Length / 2; j++)
                samples[2 * j + i % 2] = (float)(.25 * Math.Sin(2 * Math.PI * hz * j / SongListener.Rate));
            listener.Push(samples);
            var power = listener.LatestPower!;
            Assert.Equal(64, power.Count);
            Assert.Equal(i, Array.IndexOf(power.ToArray(), power.Max()));
            listener.Push(new float[16384]);
            Assert.All(listener.LatestPower!, v => Assert.Equal(0, v));
            listener.Break();
            Assert.Null(listener.LatestPower);
        }
    }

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
