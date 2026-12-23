using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Continuous;
using Xunit;

namespace ContinuousLearning;

public class ContinuousEstimatorTests
{
    private static readonly SoundProfile Flat = new(1, new double[10]);

    /// <summary>A change to the lowest band. The top band tells apart edits that would otherwise be copies.</summary>
    private static SavedEdit Bass(Genre? genre, double bass, double top = 0) => new(genre, [bass, 0, 0, 0, 0, 0, 0, 0, 0, top]);

    private static double Shift(Genre genre, params SavedEdit[] history) =>
        ContinuousEstimator.Estimate(Flat, genre, history).OffsetsDb[0];

    [Fact]
    public void ThreeSavesInOneGenreMoveOnlyThatGenre()
    {
        SavedEdit[] history = [Bass(Genre.Rock, 2), Bass(Genre.Rock, 2, 1), Bass(Genre.Rock, 2)];
        Assert.Equal(0.5, Shift(Genre.Rock, history), 9);
        Assert.All(GenreInfo.All.Where(g => g != Genre.Rock), genre => Assert.Equal(0, Shift(genre, history)));
    }

    [Fact]
    public void ASecondGenreThatAgreesMakesItAPreferenceForEveryGenre()
    {
        SavedEdit[] history = [Bass(Genre.Rock, 2), Bass(Genre.Rock, 2), Bass(Genre.Jazz, 2)];
        Assert.All(GenreInfo.All, genre => Assert.Equal(0.5, Shift(genre, history), 9));
    }

    [Fact]
    public void OtherGenresThatCancelOutDoNotConfirmTheStrongestOne() =>
        Assert.Equal(0, Shift(Genre.Pop, Bass(Genre.Rock, 2), Bass(Genre.Rock, 2, 1), Bass(Genre.Rock, 2), Bass(Genre.Rock, 1),
            Bass(Genre.Jazz, 2), Bass(Genre.Latin, -2)));

    [Fact]
    public void CustomPresetsCountAsOneSource()
    {
        SavedEdit[] custom = [Bass(null, 2), Bass(null, 2, 1), Bass(null, 2)];
        Assert.Equal(0, Shift(Genre.Rock, custom));
        Assert.True(Shift(Genre.Rock, [.. custom, Bass(Genre.Jazz, 2)]) > 0);
    }

    [Fact]
    public void NothingIsLearnedBeforeThreeSavesAgree()
    {
        Assert.Equal(0, Shift(Genre.Rock));
        Assert.Equal(0, Shift(Genre.Rock, Bass(Genre.Rock, 2), Bass(Genre.Jazz, 2)));
        Assert.Equal(0, Shift(Genre.Rock, Bass(Genre.Rock, 2), Bass(Genre.Jazz, 2), Bass(Genre.Pop, -2)));
    }

    [Fact]
    public void CopiesInARowCountTwiceAtMost()
    {
        var copies = Enumerable.Repeat(Bass(Genre.Rock, 2), 8).ToArray();
        Assert.Equal(0, Shift(Genre.Rock, copies));
        Assert.Equal(0.5, Shift(Genre.Rock, [.. copies, Bass(Genre.Rock, 2, 1)]), 9);
    }

    [Fact]
    public void FourSavesInARowReplaceOlderOnesThatDisagree()
    {
        SavedEdit[] older = [.. Enumerable.Range(0, 6).Select(i => Bass(i % 2 == 0 ? Genre.Rock : Genre.Jazz, 2))];
        SavedEdit[] newer = [.. Enumerable.Range(0, 4).Select(i => Bass(i % 2 == 0 ? Genre.Rock : Genre.Jazz, -2))];
        Assert.True(Shift(Genre.Pop, [.. older, .. newer[..3]]) > 0);
        Assert.Equal(-2 * 4 / 12.0, Shift(Genre.Pop, [.. older, .. newer]), 9);
    }

    [Fact]
    public void TakingTurnsLearnsNothing() =>
        Assert.All(Enumerable.Range(1, 12), n => Assert.Equal(0, Shift(Genre.Pop,
            [.. Enumerable.Range(0, n).Select(i => Bass(i % 3 == 0 ? Genre.Rock : Genre.Jazz, i % 2 == 0 ? 2 : -2))])));

    [Fact]
    public void VotesAndSizesMustPointTheSameWay() =>
        Assert.Equal(0, Shift(Genre.Rock, Bass(Genre.Rock, -2), Bass(Genre.Rock, 0.5), Bass(Genre.Rock, 0.5, 1),
            Bass(Genre.Rock, -2), Bass(Genre.Rock, 0.5), Bass(Genre.Rock, 0.5, 1), Bass(Genre.Rock, 0.5)));

    [Fact]
    public void OnlyTheLastTwelveSavesCount()
    {
        SavedEdit[] old = [Bass(Genre.Rock, 2), Bass(Genre.Jazz, 2), Bass(Genre.Rock, 2)];
        SavedEdit[] later = [.. Enumerable.Range(0, 12).Select(i => new SavedEdit(Genre.Pop, [0, 0, 0, 0, 0, 0, 0, 0, 0, i % 2 == 0 ? 1 : -1]))];
        Assert.True(Shift(Genre.Latin, [.. old, .. later[..9]]) > 0);
        Assert.Equal(0, Shift(Genre.Latin, [.. old, .. later]));
    }

    [Fact]
    public void ForgettingReturnsTheOriginalCalibration()
    {
        var calibration = new SoundProfile(1, [1, 1, 0, 0, 0, 0, 0, 0, 0, -1]);
        Assert.Same(calibration, ContinuousEstimator.Estimate(calibration, Genre.Rock, []));
    }

    [Fact]
    public void BandsRaisedTogetherKeepTheirShapeNextToASteepCalibration()
    {
        // The first two bands are as far apart as allowed, so the first can only go up once the second has.
        var calibration = new SoundProfile(1, [2, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        SavedEdit[] history = [.. new[] { Genre.Rock, Genre.Jazz, Genre.Pop }.Select(g => new SavedEdit(g, [2, 2, 0, 0, 0, 0, 0, 0, 0, 0]))];
        Assert.Equal([2.5, 0.5, 0, 0, 0, 0, 0, 0, 0, 0], ContinuousEstimator.Estimate(calibration, Genre.Latin, history).OffsetsDb);
    }

    [Fact]
    public void AnyHistoryOnAnyCalibrationStaysInBoundsAndChangesNoInput()
    {
        for (var seed = 0; seed < 3000; seed++)
        {
            var r = new Random(seed);
            var offsets = new double[10];
            offsets[0] = r.Next(-3, 4);
            for (var i = 1; i < 10; i++) offsets[i] = Math.Clamp(offsets[i - 1] + (r.Next(2) == 0 ? 2 : -2), -3, 3);
            var calibration = new SoundProfile(1, offsets);
            var taste = Enumerable.Range(0, 10).Select(_ => r.Next(-2, 3)).ToArray();
            var history = Enumerable.Range(0, r.Next(0, 20)).Select(_ => new SavedEdit(r.Next(5) == 0 ? null : (Genre)r.Next(3),
                taste.Select(t => r.Next(4) == 0 ? r.NextDouble() * 4 - 2 : t).ToArray())).ToArray();
            var before = history.Select(edit => edit.DeltaDb.ToArray()).ToArray();

            var learned = ContinuousEstimator.Estimate(calibration, (Genre)r.Next(5), history).OffsetsDb;

            for (var i = 0; i < 10; i++)
            {
                Assert.InRange(learned[i], -3, 3);
                Assert.InRange(learned[i] - offsets[i], -1 - 1e-9, 1 + 1e-9);
                if (i > 0) Assert.InRange(learned[i] - learned[i - 1], -2 - 1e-9, 2 + 1e-9);
            }
            Assert.Equal(offsets, calibration.OffsetsDb);
            Assert.All(history.Zip(before), p => Assert.Equal(p.Second, p.First.DeltaDb));
        }
    }

    [Fact]
    public void HistoriesOfTwoOutputsDoNotMix()
    {
        SavedEdit[] speakers = [Bass(Genre.Rock, 2), Bass(Genre.Jazz, 2), Bass(Genre.Pop, 2)];
        SavedEdit[] headphones = [Bass(Genre.Rock, -2), Bass(Genre.Jazz, -2), Bass(Genre.Pop, -2)];
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(0.5, Shift(Genre.Latin, speakers), 9);
            Assert.Equal(-0.5, Shift(Genre.Latin, headphones), 9);
        }
    }

    [Fact]
    public void InvalidDataIsRejectedInsteadOfGuessed()
    {
        Assert.Throws<ArgumentNullException>(() => new SavedEdit(Genre.Rock, null!));
        Assert.Throws<ArgumentException>(() => new SavedEdit(Genre.Rock, new double[9]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SavedEdit((Genre)99, new double[10]));
        foreach (var bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 2.01, -2.01 })
            Assert.Throws<ArgumentOutOfRangeException>(() => Bass(Genre.Rock, bad));
        Assert.Throws<ArgumentNullException>(() => ContinuousEstimator.Estimate(null!, Genre.Rock, []));
        Assert.Throws<ArgumentNullException>(() => ContinuousEstimator.Estimate(Flat, Genre.Rock, null!));
        Assert.Throws<ArgumentException>(() => ContinuousEstimator.Estimate(Flat, Genre.Rock, [null!]));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContinuousEstimator.Estimate(Flat, (Genre)99, []));
    }

    [Fact]
    public void AnEditKeepsItsOwnCopy()
    {
        var delta = new double[10];
        var edit = new SavedEdit(Genre.Rock, delta);
        delta[0] = 2;
        Assert.Equal(0, edit.DeltaDb[0]);
    }
}
