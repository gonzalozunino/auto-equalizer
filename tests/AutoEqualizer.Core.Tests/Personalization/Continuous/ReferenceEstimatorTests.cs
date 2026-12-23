using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;

namespace ContinuousLearning;

/// <summary>The figures the app's own tests expect, so the copy used in the comparison is known to be faithful.</summary>
public class ReferenceEstimatorTests
{
    private static Saved Bass(double amount, Genre? genre) =>
        ReferenceEstimator.Measure(genre, [amount, amount, 0, 0, 0, 0, 0, 0, 0, 0])!;

    private static double Shift(Genre genre, params Saved[] history) =>
        ReferenceEstimator.Estimate(new SoundProfile(1, new double[10]), genre, history).OffsetsDb[0];

    [Fact]
    public void ThreeSavesMoveHalfADecibelAndAnOppositeOneCancelsThem()
    {
        var up = Bass(2, Genre.Rock);
        Assert.Equal(0, Shift(Genre.Rock, up, up));
        Assert.Equal(.5, Shift(Genre.Rock, up, up, up));
        Assert.Equal(0, Shift(Genre.Rock, up, up, up, Bass(-2, Genre.Rock)));
    }

    [Fact]
    public void ThreeRockSavesMoveEveryOtherGenreToo() =>
        Assert.All(GenreInfo.All, genre => Assert.Equal(.5, Shift(genre, [.. Enumerable.Repeat(Bass(2, Genre.Rock), 3)])));

    [Fact]
    public void GenreEvidenceWins()
    {
        Saved[] history = [.. Enumerable.Repeat(Bass(10, Genre.Pop), 9), .. Enumerable.Repeat(Bass(-2, Genre.Rock), 3)];
        Assert.Equal(-.5, Shift(Genre.Rock, history));
        Assert.Equal(1, Shift(Genre.Pop, history));
    }

    [Fact]
    public void VolumeAndTinyChangesAreIgnoredAndBigOnesAreCapped()
    {
        Assert.Null(ReferenceEstimator.Measure(null, Enumerable.Repeat(1d, 10).ToArray()));
        Assert.Null(ReferenceEstimator.Measure(null, [.4, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal([2, 0, -2, 0, 0, 0, 0, 0, 0, 0], ReferenceEstimator.Measure(null, [10, .4, -5, 0, 0, 0, 0, 0, 0, 0])!.Delta);
    }
}
