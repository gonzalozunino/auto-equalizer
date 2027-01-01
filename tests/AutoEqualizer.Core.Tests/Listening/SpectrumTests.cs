using AutoEqualizer.Core.Listening;
using Xunit;

namespace AutoEqualizer.Core.Tests.Listening;

/// <summary>The 64 bars that follow the music.</summary>
public class SpectrumTests
{
    private static float[] Tone(double hz, int frames) =>
        [.. Enumerable.Range(0, frames * 2).Select(i => (float)(.25 * Math.Sin(2 * Math.PI * hz * (i / 2) / SongListener.Rate)))];

    private static double Center(int bar) => Math.Sqrt(SongListener.SpectrumEdgeHz(bar) * SongListener.SpectrumEdgeHz(bar + 1));

    private static double[] Bars(float[] stereo)
    {
        var listener = new SongListener();
        listener.Push(stereo);
        return [.. listener.LatestPower!];
    }

    [Fact]
    public void Every_bar_covers_the_same_share_of_an_octave()
    {
        var octaves = Math.Log2(20000 / SongListener.SpectrumEdgeHz(0)) / SongListener.SpectrumCount;
        for (var i = 0; i < SongListener.SpectrumCount; i++)
            Assert.Equal(octaves, Math.Log2(SongListener.SpectrumEdgeHz(i + 1) / SongListener.SpectrumEdgeHz(i)), 9);
    }

    [Fact]
    public void A_tone_peaks_at_its_bar()
    {
        for (var i = 0; i < SongListener.SpectrumCount; i++)
        {
            var bars = Bars(Tone(Center(i), 8192));
            // In the bass the measurement is coarser than a bar, so the peak can fall on the next one.
            Assert.InRange(Array.IndexOf(bars, bars.Max()), i - (Center(i) < 190 ? 1 : 0), i + (Center(i) < 190 ? 1 : 0));
        }
    }

    [Fact]
    public void Even_sound_has_no_steps_between_bars()
    {
        // A click has the same power at every frequency, so the bars only grow with their width in Hz.
        var click = new float[8192 * 2];
        click[8192] = click[8193] = 1;
        var bars = Bars(click);
        var expected = SongListener.SpectrumEdgeHz(1) / SongListener.SpectrumEdgeHz(0);
        for (var i = 1; i < bars.Length; i++) Assert.Equal(expected, bars[i] / bars[i - 1], 3);
    }

    [Fact]
    public void Bars_go_on_after_the_reading_is_done()
    {
        var listener = new SongListener();
        var music = Tone(440, SongListener.Rate);
        while (!listener.IsDone) listener.Push(music);
        listener.Push(music);
        var (seconds, loudness, bands) = (listener.Seconds, listener.Loudness(), listener.Read()!.Bands);

        listener.Push(Tone(4000, SongListener.Rate));

        var bars = listener.LatestPower!.ToArray();
        Assert.InRange(Center(Array.IndexOf(bars, bars.Max())), 3700, 4300);
        Assert.Equal(seconds, listener.Seconds);
        Assert.Equal(loudness, listener.Loudness());
        Assert.Equal(bands, listener.Read()!.Bands);

        listener.Push(new float[SongListener.Rate * 2]);
        Assert.All(listener.LatestPower!, v => Assert.Equal(0, v));
    }
}
