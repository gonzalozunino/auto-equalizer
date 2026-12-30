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
    public void RestartsOnTheSameSamplesWithoutOpeningAnAudioDevice()
    {
        var loop = new ReferenceLoop();
        Assert.True(Read(loop, Second).All(v => v == 0));
        loop.Restart();
        Assert.True(Read(loop, Second / 4).All(v => v == 0));
        var passage = Read(loop, 4 * Second);
        Assert.InRange(passage.Max(Math.Abs), 0.1f, 0.7f);
        Assert.True(passage.SequenceEqual(Read(loop, 4 * Second)));
        Read(loop, Second / 2);
        loop.Restart();
        Read(loop, Second / 100 + Second / 4);
        Assert.True(passage.SequenceEqual(Read(loop, 4 * Second)));
        loop.Restart();
        Read(loop, Second / 200);
        loop.Restart(); // Twice in a row, in the middle of the fade.
        Read(loop, Second / 200 + Second / 4);
        Assert.True(passage.SequenceEqual(Read(loop, 4 * Second)));
    }
}
