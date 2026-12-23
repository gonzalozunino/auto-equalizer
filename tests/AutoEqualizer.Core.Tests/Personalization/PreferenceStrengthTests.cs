using System.Globalization;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Listeners with no taste, a faint one, a subtle one and a strong one, in each of the three tones and both directions.
/// They can't tell versions apart when these are about equally far from what they like. The curves are drawn by hand.
/// </summary>
public class PreferenceStrengthTests(ITestOutputHelper output)
{
    private const int Seeds = 100;

    /// <summary>RMS dB by which one version must be closer to the target for the listener to notice.</summary>
    private const double Tolerance = 0.05;

    private static readonly double[] Flat = new double[EqBands.Count];

    private static readonly Dictionary<string, double[]> Curves = new()
    {
        ["Bass"] = [1, 1, 0.5, 0, 0, 0, 0, 0, 0, 0],
        ["Presence"] = [0, 0, 0, 0, 0.2, 0.7, 1, 0.8, 0.2, 0],
        ["Treble"] = [0, 0, 0, 0, 0, 0, 0, 0.2, 0.8, 1],
    };

    private static double[] Target(string tone, double strength) => Curves[tone].Select(c => c * strength).ToArray();

    private static SoundProfile Learn(int seed, double[] target) =>
        Simulation.Run(seed, (pair, _) => Simulation.Prefer(pair, p => -Simulation.Distance(p.Gains, target), Tolerance)).Profile;

    /// <summary>What is left of the distance between Flat and the target, for every seed. Above 1 the profile made things worse.</summary>
    private double[] Left(string name, double[] target)
    {
        var flat = Simulation.Distance(Flat, target);
        var left = Enumerable.Range(0, Seeds).Select(seed => Simulation.Distance(Learn(seed, target).OffsetsDb, target) / flat).ToArray();
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{name}: average {left.Average():P0} left, worst {left.Max():P0}, {left.Count(l => l > 1 + 1e-9)} of {Seeds} farther than Flat"));
        return left;
    }

    [Fact]
    public void NoTasteGivesExactlyZero()
    {
        for (var seed = 0; seed < Seeds; seed++) Assert.True(Learn(seed, Flat).IsNeutral);
    }

    [Theory]
    [InlineData("Bass", 0.2)]
    [InlineData("Bass", -0.2)]
    [InlineData("Presence", 0.2)]
    [InlineData("Presence", -0.2)]
    [InlineData("Treble", 0.2)]
    [InlineData("Treble", -0.2)]
    public void AFaintTasteIsNeverMadeWorse(string tone, double strength) =>
        Assert.All(Left($"{tone} {strength}", Target(tone, strength)), left => Assert.True(left <= 1 + 1e-9, $"{left:P0}"));

    [Theory]
    [InlineData("Bass", 0.5)]
    [InlineData("Bass", -0.5)]
    [InlineData("Presence", 0.5)]
    [InlineData("Presence", -0.5)]
    [InlineData("Treble", 0.5)]
    [InlineData("Treble", -0.5)]
    [InlineData("Bass", 1)]
    [InlineData("Bass", -1)]
    [InlineData("Presence", 1)]
    [InlineData("Presence", -1)]
    [InlineData("Treble", 1)]
    [InlineData("Treble", -1)]
    public void ASubtleTasteIsMostlyLearned(string tone, double strength)
    {
        var left = Left($"{tone} {strength}", Target(tone, strength));
        Assert.True(left.Average() < 0.6, $"average {left.Average():P0}");
        Assert.True(left.Max() < 1, $"worst {left.Max():P0}");
    }

    [Theory]
    [InlineData("Bass", 2)]
    [InlineData("Bass", -2)]
    [InlineData("Presence", 2)]
    [InlineData("Presence", -2)]
    [InlineData("Treble", 2)]
    [InlineData("Treble", -2)]
    public void AStrongTasteIsLearnedInTheRightDirection(string tone, double strength)
    {
        var target = Target(tone, strength);
        var left = Left($"{tone} {strength}", target);
        Assert.True(left.Average() < 0.35, $"average {left.Average():P0}");
        Assert.True(left.Max() < 0.5, $"worst {left.Max():P0}");
        var main = Array.IndexOf(Curves[tone], 1.0);
        for (var seed = 0; seed < Seeds; seed++)
            Assert.True(Learn(seed, target).OffsetsDb[main] * Math.Sign(strength) > 1, $"seed {seed}");
    }

    [Fact]
    public void TheReviewedWeakBassTargetIsNeverMadeWorse() =>
        Assert.All(Left("Review target", [0.2, 0.2, 0.1, 0, 0, 0, 0, 0, 0, 0]), left => Assert.True(left <= 1 + 1e-9, $"{left:P0}"));
}
