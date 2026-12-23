using System.Globalization;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Listeners with a known target curve who pick whichever option is closer to it. The targets are drawn by hand and
/// are not combinations of the engine's own shapes. This checks the arithmetic, not whether anyone likes the result.
/// </summary>
public class SimulatedListenerTests(ITestOutputHelper output)
{
    private const int Seeds = 100;

    private static readonly double[] WarmAndDark = [3, 2.5, 2, 1, 0, 0, 0, -0.5, -1.5, -2];
    private static readonly double[] LeanAndBright = [-3, -2.5, -1.5, -0.5, 0, 0, 0.5, 1, 2, 2.5];
    private static readonly double[] ForwardVoices = [-1, -1, -0.5, 0, 0.5, 1.5, 2.5, 2, 1, 0];

    public static TheoryData<string, double[]> Targets => new()
    {
        { "Warm and dark", WarmAndDark },
        { "Lean and bright", LeanAndBright },
        { "Forward voices", ForwardVoices },
    };

    private static PreferenceVote Closest(PreferencePair pair, double[] target, double tie = 1e-9) =>
        Simulation.Prefer(pair, p => -Simulation.Distance(p.Gains, target), tie);

    private static PreferenceVote Opposite(PreferenceVote vote) => vote switch
    {
        PreferenceVote.A => PreferenceVote.B,
        PreferenceVote.B => PreferenceVote.A,
        _ => vote,
    };

    private static double Size(SoundProfile profile) => Math.Sqrt(profile.OffsetsDb.Average(o => o * o));

    [Theory]
    [MemberData(nameof(Targets))]
    public void EverySeedEndsMuchCloserToTheTargetThanFlat(string name, double[] target)
    {
        var flat = Simulation.Distance(new double[EqBands.Count], target);
        var left = Enumerable.Range(0, Seeds)
            .Select(seed => Simulation.Distance(Simulation.Run(seed, (pair, _) => Closest(pair, target)).Profile.OffsetsDb, target) / flat)
            .ToList();
        var example = Simulation.Run(1, (pair, _) => Closest(pair, target)).Profile;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{name}: distance to target flat {flat:0.00} dB; left on average {left.Average():P0}, worst seed {left.Max():P0}; seed 1: {string.Join(" ", example.OffsetsDb.Select(o => o.ToString("0.0", CultureInfo.InvariantCulture)))}, {Simulation.Distance(example.OffsetsDb, target):0.00} dB"));
        Assert.True(left.Average() < 0.5, $"average {left.Average():P0}");
        Assert.True(left.Max() < 0.75, $"worst {left.Max():P0}");
    }

    [Fact]
    public void LearnsBassAndTrebleInTheRightDirection()
    {
        for (var seed = 0; seed < Seeds; seed++)
        {
            var warm = Simulation.Run(seed, (pair, _) => Closest(pair, WarmAndDark)).Profile.OffsetsDb;
            var bright = Simulation.Run(seed, (pair, _) => Closest(pair, LeanAndBright)).Profile.OffsetsDb;
            Assert.True(warm[0] > 0.5 && warm[9] < -0.5, $"seed {seed}: {warm[0]} {warm[9]}");
            Assert.True(bright[0] < -0.5 && bright[9] > 0.5, $"seed {seed}: {bright[0]} {bright[9]}");
        }
    }

    [Fact]
    public void AListenerWhoMissesSmallDifferencesStillGetsCloser()
    {
        foreach (var target in new[] { WarmAndDark, LeanAndBright, ForwardVoices })
            for (var seed = 0; seed < Seeds; seed++)
            {
                var offsets = Simulation.Run(seed, (pair, _) => Closest(pair, target, tie: 0.4)).Profile.OffsetsDb;
                Assert.True(Simulation.Distance(offsets, target) < Simulation.Distance(new double[EqBands.Count], target), $"seed {seed}");
            }
    }

    [Fact]
    public void ContradictoryAnswersShrinkTheCorrection()
    {
        double steady = 0, contradictory = 0;
        for (var seed = 0; seed < Seeds; seed++)
        {
            steady += Size(Simulation.Run(seed, (pair, _) => Closest(pair, WarmAndDark)).Profile) / Seeds;
            // Every second time each question comes up, the listener says the opposite.
            contradictory += Size(Simulation.Run(seed, (pair, round) =>
                round / 3 % 2 == 0 ? Closest(pair, WarmAndDark) : Opposite(Closest(pair, WarmAndDark))).Profile) / Seeds;
        }
        output.WriteLine($"Average size of the correction: steady {steady:0.00} dB, contradictory {contradictory:0.00} dB");
        Assert.True(contradictory < steady / 2, $"{contradictory} vs {steady}");
    }

    [Theory]
    [InlineData(PreferenceVote.A)]
    [InlineData(PreferenceVote.B)]
    public void OneStrayVoteAmongTiesBarelyChangesAnything(PreferenceVote strayVote)
    {
        var worst = new double[PreferenceSession.TotalRounds];
        for (var seed = 0; seed < Seeds; seed++)
            for (var stray = 0; stray < worst.Length; stray++)
            {
                var profile = Simulation.Run(seed, (_, round) => round == stray ? strayVote : PreferenceVote.NoDifference).Profile;
                worst[stray] = Math.Max(worst[stray], profile.OffsetsDb.Max(Math.Abs));
            }
        output.WriteLine($"Stray {strayVote}, largest offset by round: {string.Join(" ", worst.Select(w => w.ToString("0.0", CultureInfo.InvariantCulture)))}");
        Assert.All(worst, offset => Assert.True(offset <= 0.5, $"{offset}"));
    }

    [Theory]
    [InlineData(PreferenceVote.A)]
    [InlineData(PreferenceVote.B)]
    public void AlwaysPickingTheSameSideBarelyChangesAnything(PreferenceVote side)
    {
        for (var seed = 0; seed < Seeds; seed++)
            Assert.True(Simulation.Run(seed, (_, _) => side).Profile.OffsetsDb.Max(Math.Abs) <= 0.75);
    }

    [Fact]
    public void RandomAnswersGiveSmallerCorrectionsThanSteadyOnes()
    {
        double steady = 0, guessing = 0;
        for (var seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed + 1000);
            steady += Size(Simulation.Run(seed, (pair, _) => Closest(pair, WarmAndDark)).Profile) / Seeds;
            guessing += Size(Simulation.Run(seed, (_, _) => (PreferenceVote)random.Next(2)).Profile) / Seeds;
        }
        output.WriteLine($"Average size of the correction: steady {steady:0.00} dB, guessing {guessing:0.00} dB");
        Assert.True(guessing < steady * 0.75, $"{guessing} vs {steady}");
    }
}
