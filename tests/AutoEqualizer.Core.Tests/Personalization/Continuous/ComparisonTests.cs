using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;
using Xunit.Abstractions;

namespace ContinuousLearning;

public class ComparisonTests(ITestOutputHelper output)
{
    private static readonly Estimator NoLearning = (calibration, _, _) => calibration;

    private static readonly Estimator Candidate = (calibration, genre, history) => ContinuousEstimator.Estimate(
        calibration, genre, history.Select(save => new SavedEdit(save.Source, save.Delta)).ToArray());

    [Fact]
    public void Development() =>
        Assert.All(Compare("Development", Listeners.Development, Evaluation.DevelopmentSeed), check => Assert.True(check.Passed, check.Check));

    /// <summary>
    /// The candidate was final before this first ran, and it missed one check. That is the result, not something to
    /// fix here: these listeners have been seen now, so a new rule needs new ones.
    /// </summary>
    [Fact]
    public void HeldOut() =>
        Assert.Equal(["3. Still learns 'shared, two favorite genres'"],
            Compare("Held out", Listeners.HeldOut, Evaluation.HeldOutSeed).Where(check => !check.Passed).Select(check => check.Check));

    /// <summary>
    /// Added after the held-out result, to explain it: the bands only the reference moved the right way, split by
    /// whether the saves so far came from one source, when nobody could know they weren't about that genre alone.
    /// </summary>
    [Fact]
    public void MostOfWhatTheCandidateMissedCouldNotBeKnownYet()
    {
        var index = Listeners.HeldOut.ToList().FindIndex(family => family.Name == "shared, two favorite genres");
        var flat = new SoundProfile(1, new double[EqBands.Count]);
        int missed = 0, oneSource = 0;
        foreach (var listener in Evaluation.Make(Listeners.HeldOut[index], index, Evaluation.HeldOutSeed))
            for (var n = 1; n <= listener.Saves.Count; n++)
            {
                var history = listener.Saves.Take(n).ToArray();
                foreach (var genre in GenreInfo.All)
                {
                    var wanted = listener.Wanted(n - 1, genre);
                    var before = ReferenceEstimator.Estimate(flat, genre, history).OffsetsDb;
                    var after = Candidate(flat, genre, history).OffsetsDb;
                    for (var band = 0; band < EqBands.Count; band++)
                    {
                        if (Math.Abs(wanted[band]) < 0.5 || before[band] * wanted[band] <= 0 || after[band] * wanted[band] > 0) continue;
                        missed++;
                        if (history.Where(save => save.Delta[band] != 0).Select(save => save.Source).Distinct().Count() == 1) oneSource++;
                    }
                }
            }
        output.WriteLine($"{oneSource} of {missed} missed bands had saves from one source only");
        Assert.True(oneSource > missed / 2);
    }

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
