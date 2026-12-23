using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Continuous;
using Xunit;
using Xunit.Abstractions;

namespace ContinuousLearning;

public class ComparisonTests(ITestOutputHelper output)
{
    private static readonly Estimator NoLearning = (calibration, _, _) => calibration;

    private static readonly Estimator Candidate = (calibration, genre, history) => ContinuousEstimator.Estimate(
        calibration, genre, history.Select(save => new SavedEdit(save.Source, save.Delta)).ToArray());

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

    private IReadOnlyList<(string Check, bool Passed, string Detail)> Compare(string title, IReadOnlyList<Family> families, int seed)
    {
        var results = families.Select((family, i) =>
        {
            var listeners = Evaluation.Make(family, i, seed);
            return (Family: family, Scores: new[] { NoLearning, ReferenceEstimator.Estimate, Candidate }
                .Select(rule => Evaluation.Run(rule, listeners)).ToArray());
        }).ToArray();
        output.WriteLine(Evaluation.Report(title, results, ["none", "reference", "candidate"]));
        var checks = AdoptionRule.Judge(results.Select(r => (r.Family, r.Scores[2], r.Scores[1])).ToArray());
        foreach (var (check, passed, detail) in checks) output.WriteLine($"{(passed ? "PASS" : "FAIL")} {check}: {detail}");
        return checks;
    }
}
