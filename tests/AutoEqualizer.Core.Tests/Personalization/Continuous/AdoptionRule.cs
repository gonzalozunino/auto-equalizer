using System.Globalization;

namespace ContinuousLearning;

/// <summary>When the candidate deserves to replace the reference. Written down in docs/sound-dna-learning.md before tuning.</summary>
internal static class AdoptionRule
{
    public static IReadOnlyList<(string Check, bool Passed, string Detail)> Judge(
        IReadOnlyList<(Family Family, Score[] Candidate, Score[] Reference)> results)
    {
        var checks = new List<(string, bool, string)>();
        void Add(string check, bool passed, FormattableString detail) =>
            checks.Add((check, passed, detail.ToString(CultureInfo.InvariantCulture)));

        // Families where both readings of the same saves are possible can't decide this. They are reported apart.
        var judged = results.Where(r => r.Family.Role != Role.Ambiguous).ToArray();
        var candidate = judged.SelectMany(r => r.Candidate).ToArray();
        var reference = judged.SelectMany(r => r.Reference).ToArray();

        var traps = judged.Where(r => r.Family.Role == Role.Trap).ToArray();
        Score[] trapsC = traps.SelectMany(r => r.Candidate).ToArray(), trapsR = traps.SelectMany(r => r.Reference).ToArray();
        var spread = Evaluation.Compare(trapsC, trapsR, s => s.NeutralUnseen);
        double before = Evaluation.Average(trapsR, s => s.NeutralUnseen), after = Evaluation.Average(trapsC, s => s.NeutralUnseen);
        Add("1. Unwanted transfer to unseen genres at least 25% lower", spread.High < 0 && after <= 0.75 * before,
            $"{before:0.000} to {after:0.000} dB, difference {spread.Mean:0.000} ± {spread.Margin:0.000}, {spread.Listeners} listeners");

        var wrong = Evaluation.Compare(candidate, reference, s => s.Wrong);
        Add("2. Wrong-direction rate no worse overall", wrong.High <= 0.005,
            $"{Evaluation.Average(reference, s => s.Wrong):P2} to {Evaluation.Average(candidate, s => s.Wrong):P2}, difference {100 * wrong.Mean:0.00} ± {100 * wrong.Margin:0.00} points, {wrong.Listeners} listeners");
        foreach (var (family, c, r) in judged)
        {
            var one = Evaluation.Compare(c, r, s => s.Wrong);
            if (one.Listeners > 0) Add($"2. ... nor in '{family.Name}'", one.Mean <= 0.02, $"{100 * one.Mean:0.00} ± {100 * one.Margin:0.00} points");
        }

        foreach (var (family, c, r) in judged.Where(r => r.Family.Role == Role.Shared))
        {
            var error = Evaluation.Compare(c, r, s => s.WantedError);
            var right = Evaluation.Compare(c, r, s => s.Right);
            double adaptC = Evaluation.MedianSaves(c.Select(s => s.SavesToAdapt)), adaptR = Evaluation.MedianSaves(r.Select(s => s.SavesToAdapt));
            Add($"3. Still learns '{family.Name}'", error.High <= 0.10 && right.Mean >= -0.10 && adaptC <= adaptR + 2,
                $"error {error.Mean:0.000} ± {error.Margin:0.000} dB, right way {100 * right.Mean:0.0} points, saves to adapt {adaptR} to {adaptC}");
        }

        var neutral = Evaluation.Compare(candidate, reference, s => s.NeutralEdited);
        Add("4. Bands to leave alone in edited genres no worse", neutral.High <= 0.02,
            $"difference {neutral.Mean:0.000} ± {neutral.Margin:0.000} dB, {neutral.Listeners} listeners");

        var own = Evaluation.Compare(trapsC, trapsR, s => s.WantedError);
        Add("5. Still learns tastes that belong to one genre", own.High <= 0.10,
            $"error {own.Mean:0.000} ± {own.Margin:0.000} dB, {own.Listeners} listeners");
        return checks;
    }
}
