using System.Text.Json;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;

public class SoundProfileTests
{
    private static readonly double[] Offsets = [2, 2, 1.3, 0.7, 0, 0, 0, -0.5, -1, -1.5];

    private static SoundProfile Profile(params double[] offsets) => new(SoundProfile.CurrentVersion, offsets);

    private static double[] With(int band, double value)
    {
        var values = new double[EqBands.Count];
        values[band] = value;
        return values;
    }

    [Fact]
    public void IsRebuiltFromItsVersionAndOffsets()
    {
        var original = Profile(Offsets);
        var copy = new SoundProfile(original.Version, original.OffsetsDb);
        Assert.Equal(SoundProfile.CurrentVersion, copy.Version);
        Assert.Equal(Offsets, copy.OffsetsDb);
    }

    [Fact]
    public void SurvivesJson()
    {
        var copy = JsonSerializer.Deserialize<SoundProfile>(JsonSerializer.Serialize(Profile(Offsets)))!;
        Assert.Equal(SoundProfile.CurrentVersion, copy.Version);
        Assert.Equal(Offsets, copy.OffsetsDb);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Version":1}""")]
    [InlineData("""{"Version":2,"OffsetsDb":[0,0,0,0,0,0,0,0,0,0]}""")]
    [InlineData("""{"Version":1,"OffsetsDb":[0,0,0]}""")]
    [InlineData("""{"Version":1,"OffsetsDb":[9,0,0,0,0,0,0,0,0,0]}""")]
    public void InvalidJsonIsRejected(string json) =>
        Assert.ThrowsAny<ArgumentException>(() => JsonSerializer.Deserialize<SoundProfile>(json));

    [Fact]
    public void DoesNotShareItsOffsets()
    {
        var source = Offsets.ToArray();
        var profile = Profile(source);
        source[0] = -3;
        Assert.Equal(Offsets, profile.OffsetsDb);
        Assert.Throws<NotSupportedException>(() => ((IList<double>)profile.OffsetsDb)[0] = 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2)]
    public void RejectsUnknownVersions(int version) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new SoundProfile(version, Offsets));

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(11)]
    public void RejectsTheWrongNumberOfBands(int count)
    {
        Assert.Throws<ArgumentException>(() => Profile(new double[count]));
        Assert.Throws<ArgumentException>(() => Profile(Offsets).Apply(new double[count], 1));
    }

    [Fact]
    public void RejectsMissingLists()
    {
        Assert.Throws<ArgumentNullException>(() => new SoundProfile(SoundProfile.CurrentVersion, null!));
        Assert.Throws<ArgumentNullException>(() => Profile(Offsets).Apply(null!, 1));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(3.01)]
    [InlineData(-3.01)]
    public void RejectsOffsetsOutsideTheRange(double value)
    {
        // Every band has the value, so only the range can be at fault, not a jump.
        Assert.Throws<ArgumentOutOfRangeException>(() => Profile(Enumerable.Repeat(value, EqBands.Count).ToArray()));
        Assert.Throws<ArgumentOutOfRangeException>(() => Profile(With(9, value)));
    }

    [Fact]
    public void AcceptsOffsetsAtTheLimits()
    {
        Profile(3, 1, -1, -3, -3, -1, 1, 3, 3, 3);
        Profile(1.1, -0.9, 1.1, -0.9, 1.1, -0.9, 1.1, -0.9, 1.1, -0.9); // 2 dB apart, give or take a rounding error.
    }

    [Fact]
    public void RejectsJumpsBetweenNeighbors() =>
        Assert.Throws<ArgumentException>(() => Profile(With(4, 2.1)));

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void RejectsIntensitiesOutsideZeroToOne(double intensity) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Profile(Offsets).Apply(new double[EqBands.Count], intensity));

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(12.01)]
    [InlineData(-12.01)]
    public void RejectsInvalidGainsEvenWhenNothingWouldChange(double gain)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Profile(Offsets).Apply(With(3, gain), 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Profile(Offsets).Apply(With(3, gain), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Profile(new double[EqBands.Count]).Apply(With(3, gain), 1));
    }

    [Fact]
    public void AddsTheOffsetsInProportionToTheIntensity()
    {
        double[] gains = [1, 1, 1, 1, 1, 1, 1, 1, 1, 1];
        Assert.Equal(gains, Profile(Offsets).Apply(gains, 0));
        Assert.Equal([2, 2, 1.65, 1.35, 1, 1, 1, 0.75, 0.5, 0.25], Profile(Offsets).Apply(gains, 0.5).Select(g => Math.Round(g, 6)));
        Assert.Equal([3, 3, 2.3, 1.7, 1, 1, 1, 0.5, 0, -0.5], Profile(Offsets).Apply(gains, 1).Select(g => Math.Round(g, 6)));
    }

    [Fact]
    public void ANeutralProfileKeepsTheGainsExactly()
    {
        var neutral = Profile(new double[EqBands.Count]);
        Assert.True(neutral.IsNeutral);
        Assert.False(Profile(Offsets).IsNeutral);
        foreach (var preset in DefaultPresets.All) Assert.Equal(preset.Gains, neutral.Apply(preset.Gains, 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(1)]
    public void ReturnsANewArrayAndLeavesThePresetAlone(double intensity)
    {
        double[] gains = [3, 4, 3, 1, -1, 0, 2, 3, 3, 2];
        var before = gains.ToArray();
        var result = Profile(Offsets).Apply(gains, intensity);
        Assert.NotSame(gains, result);
        result[0] = 99;
        Assert.Equal(before, gains);
    }

    [Fact]
    public void StaysWithinTheGainLimits()
    {
        var up = Profile(Enumerable.Repeat(3.0, EqBands.Count).ToArray());
        var down = Profile(Enumerable.Repeat(-3.0, EqBands.Count).ToArray());
        Assert.All(up.Apply(Enumerable.Repeat(12.0, EqBands.Count).ToArray(), 1), g => Assert.Equal(EqPreset.MaxGain, g));
        Assert.All(down.Apply(Enumerable.Repeat(-12.0, EqBands.Count).ToArray(), 1), g => Assert.Equal(EqPreset.MinGain, g));
    }
}
