using AutoEqualizer.Core.Personalization;
using Xunit;
using Xunit.Abstractions;

namespace ContinuousLearning;

public class ComparisonTests(ITestOutputHelper output)
{
    private static readonly Estimator NoLearning = (calibration, _, _) => calibration;

    [Fact]
    public void Development() => Compare("Development", Listeners.Development, Evaluation.DevelopmentSeed);

    /// <summary>Only checks that the held-out scenarios are well formed. It uses other seeds and shows no results.</summary>
    [Fact]
    public void HeldOutListenersAreValid()
    {
        foreach (var family in Listeners.HeldOut)
            for (var seed = 0; seed < 50; seed++)
            {
                var listener = family.Make(new Random(seed));
                Assert.InRange(listener.Saves.Count, 3, 24);
                Assert.All(listener.Saves, save => Assert.All(save.Delta, x => Assert.InRange(x, -2, 2)));
            }
    }

    private void Compare(string title, IReadOnlyList<Family> families, int seed)
    {
        var results = families.Select((family, i) =>
        {
            var listeners = Evaluation.Make(family, i, seed);
            return (family, new[] { Evaluation.Run(NoLearning, listeners), Evaluation.Run(ReferenceEstimator.Estimate, listeners) });
        }).ToArray();
        output.WriteLine(Evaluation.Report(title, results, ["none", "reference"]));
    }
}
