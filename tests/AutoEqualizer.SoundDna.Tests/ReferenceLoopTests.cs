using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
namespace AutoEqualizer.SoundDna.Tests;

public class ReferenceLoopTests
{
    private const int Second = 48000 * 2;
    private static float[] Read(ReferenceLoop loop, int count)
    {
        var data = new float[count];
        Assert.Equal(count, loop.Read(data, 0, count));
        return data;
    }

    [Fact]
    public void FlatRenderPreservesTheWholeWaveformAfterPreamp()
    {
        var loop = new ReferenceLoop();
        loop.Restart();
        Read(loop, Second / 4);
        var raw = Read(loop, 4 * Second);
        var flat = DefaultPresets.For(Genre.Flat);
        loop.Apply(flat, 0, true);
        Read(loop, Second / 100 + Second / 4);
        var actual = Read(loop, 4 * Second);
        var scale = Math.Pow(10, flat.Preamp / 20);
        // Skip the two 2 ms fades at the loop boundary.
        double worst = 0;
        for (int i = 192; i < raw.Length - 192; i++)
            worst = Math.Max(worst, Math.Abs(actual[i] - scale * raw[i]));
        Assert.True(worst < 1e-6, $"Maximum flat render error {worst}");
    }

    [Fact]
    public void EveryRoundChangesActualStereoSamplesBeforeWindowsEffects()
    {
        var loop = new ReferenceLoop();
        var session = new PreferenceSession(123);
        float[] Render(EqPreset preset)
        {
            loop.Pause();
            Read(loop, Second / 100);
            loop.Apply(preset, 0, true);
            Read(loop, Second / 4);
            return Read(loop, Second);
        }
        while (!session.IsComplete)
        {
            var pair = session.NextPair();
            var a = Render(pair.A);
            var b = Render(pair.B);
            Assert.True(a.SequenceEqual(Render(pair.A)));
            Assert.InRange(a.Max(Math.Abs), 0.01, 0.8);
            Assert.InRange(b.Max(Math.Abs), 0.01, 0.8);
            double energy = 0, difference = 0;
            for (int i = 0; i < a.Length; i += 2)
            {
                energy += a[i] * a[i];
                difference += Math.Pow(a[i] - b[i], 2);
            }
            Assert.True(difference > 0.001 * energy, $"Round {session.CompletedRounds + 1}");
            session.Vote(PreferenceVote.NoDifference);
        }
    }

    [Fact]
    public void RestartsOnTheSameSamplesAndPausesWithoutOpeningAnAudioDevice()
    {
        var loop = new ReferenceLoop();
        Assert.True(Read(loop, Second).All(v => v == 0));
        loop.Restart();
        Assert.True(Read(loop, Second / 4).All(v => v == 0));
        var passage = Read(loop, 4 * Second);
        Assert.InRange(passage.Max(Math.Abs), 0.1f, 0.7f);
        Assert.True(passage.SequenceEqual(Read(loop, 4 * Second)));
        Read(loop, Second / 3);
        loop.Pause();
        Read(loop, Second / 100);
        Assert.True(Read(loop, Second).All(v => v == 0));
        loop.Restart();
        Read(loop, Second / 4);
        Assert.True(passage.SequenceEqual(Read(loop, 4 * Second)));
        Read(loop, Second / 2);
        loop.Restart();
        Read(loop, Second / 100 + Second / 4);
        Assert.True(passage.SequenceEqual(Read(loop, 4 * Second)));
    }
}
