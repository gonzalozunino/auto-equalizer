using System.Globalization;
using AutoEqualizer.Core.AdaptiveModel;

/// <summary>One window with the right answer for each head; null where it is ambiguous.</summary>
/// <param name="BassShare">The lowest bass share of the newest 3 seconds, which is what a threshold rule acts on.</param>
/// <param name="HighShare">The same for the highs.</param>
internal sealed record Example(
    Source Source, Scenario Scenario, ToneWindow Window, ExtraMeasures Extra, double BassShare, double HighShare, bool? Bass, bool? High);

internal static class Training
{
    private const double Ridge = 1;

    /// <summary>At most this share of the windows of any balanced family may be a false "yes".</summary>
    private const double MaxFalseYes = 0.01;

    /// <summary>At most this share of the true faults may fall under the "no" score.</summary>
    private const double MaxFalseNo = 0.05;

    private static readonly Scenario[] ForBalanced =
    [
        new("clean"), new("bass +2", 2), new("high +2", 0, 2), new("bass -2", -2), new("high -2", 0, -2),
        new("bass +6", 6), new("bass +9", 9), new("bass +12", 12), new("high +6", 0, 6), new("high +9", 0, 9), new("high +12", 0, 12),
        new("both +9", 9, 9),
        new("bass onset", 9) { Bass = Scenario.From(12) }, new("high onset", 0, 9) { High = Scenario.From(12) },
        new("bass spike", 15) { Bass = Scenario.Between(14, 16) }, new("high spike", 0, 15) { High = Scenario.Between(14, 16) },
    ];

    // The faults on deliberate mixes are only for the shared-fault experiment.
    private static readonly Scenario[] ForOthers = [new("clean"), new("bass +6", 6), new("bass +2", 2), new("high +2", 0, 2), new("bass -2", -2), new("high -2", 0, -2)];

    public static Example[] Examples(Split split, int perFamily)
    {
        var sources = Sources.Of(split, perFamily).Where(s => s.Family.Intent != Intent.Sparse).ToArray();
        var streams = Stream.CreateAll(sources, i => [i % 2 == 0 ? 44_100 : 48_000], ForBalanced, ForOthers);
        return [.. streams.SelectMany(Windows)];
    }

    private static IEnumerable<Example> Windows(Stream stream)
    {
        for (var second = 0; second < stream.Frames.Length; second++)
        {
            if (!ToneWindow.TryCreate(stream.Frames.AsSpan(0, second + 1), out var window))
                continue;
            var extras = stream.Extras[Math.Max(0, second + 1 - window.Seconds)..(second + 1)];
            var extra = new ExtraMeasures(Median(extras, e => e.SubShare), Median(extras, e => e.LowMidShare), Median(extras, e => e.BassCrestDb));
            var recent = stream.Frames[(second - 2)..(second + 1)];
            yield return new Example(stream.Source, stream.Scenario, window, extra,
                recent.Min(f => f.BassShare), recent.Min(f => f.HighShare), Known(stream.Scenario.HasBassFault(second)), Known(stream.Scenario.HasHighFault(second)));

            // More bass on a mix that was made bass-heavy has no clear right answer.
            bool? Known(bool? fault) => stream.Source.Family.Intent != Intent.Balanced && stream.Scenario.Name == "bass +6" ? null : fault;
        }
    }

    private static double Median(ExtraMeasures[] extras, Func<ExtraMeasures, double> pick)
    {
        var sorted = extras.Select(pick).Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    private static double[] BassInputs(Example e) => [1, e.Window.LastingBass];

    private static double[] HighInputs(Example e) => [1, e.Window.LastingHigh];

    /// <summary>Fits the model on the training families, sets its cut-offs with the validation families and prints both.</summary>
    public static string Run(int perFamily)
    {
        var train = Examples(Split.Train, perFamily);
        var validation = Examples(Split.Validation, perFamily);
        Console.WriteLine($"{train.Length} training windows, {validation.Length} validation windows");

        var bass = Head("bass", train, validation, BassInputs, e => e.BassShare, e => e.Bass);
        var high = Head("high", train, validation, HighInputs, e => e.HighShare, e => e.High);
        CompareMeasures(train, validation);

        double Low(Func<ToneWindow, double> pick) => Quantile(train.Select(e => pick(e.Window)), 0.001) - 0.25;
        double High(Func<ToneWindow, double> pick) => Quantile(train.Select(e => pick(e.Window)), 0.999) + 0.25;
        return $$"""
            namespace AutoEqualizer.Core.AdaptiveModel;

            // Written by tools/adaptive-model (train --per-family {{perFamily}}). Don't edit by hand.
            internal static partial class ToneModel
            {
                // Bias, weight, highest "no".
                public static readonly ToneHead Bass = new({{bass}});
                public static readonly ToneHead High = new({{high}});

                // The range of the median ratios in training, on the log scale.
                private const double MinBass = {{Text(Low(w => w.Bass))}}, MaxBass = {{Text(High(w => w.Bass))}};
                private const double MinHigh = {{Text(Low(w => w.High))}}, MaxHigh = {{Text(High(w => w.High))}};
            }

            """;
    }

    private static string Text(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Head(
        string name, Example[] train, Example[] validation,
        Func<Example, double[]> inputs, Func<Example, double> share, Func<Example, bool?> truth)
    {
        // Mixes that are bass-heavy or bright on purpose stay out of the fit. Their shares look like a fault, so as
        // "no" examples they only teach it side effects of how they were generated.
        var weights = Fit([.. train.Where(e => e.Source.Family.Intent == Intent.Balanced)], inputs, truth);
        double Score(Example e) => Dot(weights, inputs(e));

        // The strictest family decides, so that one easy family can't hide a hard one.
        double Cutoff(Func<Example, double> score) => train.Concat(validation)
            .Where(e => e.Source.Family.Intent == Intent.Balanced && truth(e) == false)
            .GroupBy(e => e.Source.Family.Name).Max(family => Quantile(family.Select(score), 1 - MaxFalseYes));
        var yes = Cutoff(Score);
        var no = Quantile(validation.Where(e => truth(e) == true).Select(Score), MaxFalseNo);
        weights[0] -= yes;
        var highestNo = Math.Min(1 / (1 + Math.Exp(yes - no)), 0.4);

        Console.WriteLine($"{name}: AUC {Auc(train, Score, truth):0.000} in training, {Auc(validation, Score, truth):0.000} in validation");
        Console.WriteLine($"  the same limit on false answers puts a plain share threshold at {Cutoff(share):0.000}");

        // What it would cost to also spare the mixes that are like that on purpose.
        var spareAll = Quantile(validation.Where(e => e.Source.Family.Intent != Intent.Balanced && truth(e) == false).Select(Score), 1 - MaxFalseYes);
        var left = validation.Where(e => truth(e) == true).Average(e => Score(e) > spareAll ? 1.0 : 0);
        Console.WriteLine($"  sparing deliberate mixes too would leave {left:P1} of the validation faults detected");
        foreach (var family in train.Concat(validation).GroupBy(e => e.Source.Family))
        {
            string Rate(bool answer) => family.Any(e => truth(e) == answer)
                ? family.Where(e => truth(e) == answer).Average(e => Score(e) >= 0 ? 1.0 : 0).ToString("P1", CultureInfo.InvariantCulture) : "-";
            Console.WriteLine($"  {family.Key.Split,-10} {family.Key.Name,-20} false yes {Rate(false),7}  true yes {Rate(true),7}");
        }
        return string.Join(", ", weights.Append(highestNo).Select(Text));
    }

    /// <summary>
    /// Logistic regression by Newton's method. Every source weighs the same, and faults weigh as much as non-faults.
    /// </summary>
    private static double[] Fit(Example[] examples, Func<Example, double[]> inputs, Func<Example, bool?> truth)
    {
        var rows = examples.Where(e => truth(e) != null)
            .GroupBy(e => (e.Source, Yes: truth(e)!.Value))
            .SelectMany(g => g.Select(e => (X: inputs(e), g.Key.Yes, Weight: 1.0 / g.Count()))).ToArray();
        double positives = rows.Where(r => r.Yes).Sum(r => r.Weight), negatives = rows.Where(r => !r.Yes).Sum(r => r.Weight);
        var size = rows[0].X.Length;
        var weights = new double[size];
        for (var step = 0; step < 30; step++)
        {
            var slope = new double[size];
            var curve = new double[size, size];
            for (var i = 1; i < size; i++) // The bias isn't penalized.
            {
                slope[i] = Ridge * weights[i];
                curve[i, i] = Ridge;
            }
            foreach (var (x, yes, weight) in rows)
            {
                var p = 1 / (1 + Math.Exp(-Dot(weights, x)));
                var w = weight * 100 / (yes ? positives : negatives);
                for (var i = 0; i < size; i++)
                {
                    slope[i] += w * (p - (yes ? 1 : 0)) * x[i];
                    for (var j = 0; j < size; j++)
                        curve[i, j] += w * p * (1 - p) * x[i] * x[j];
                }
            }
            var change = Solve(curve, slope);
            for (var i = 0; i < size; i++)
                weights[i] -= change[i];
        }
        return weights;
    }

    /// <summary>Gaussian elimination. The matrix is positive definite, so no pivoting is needed.</summary>
    private static double[] Solve(double[,] a, double[] b)
    {
        var n = b.Length;
        for (var k = 0; k < n; k++)
            for (var i = k + 1; i < n; i++)
            {
                var factor = a[i, k] / a[k, k];
                for (var j = k; j < n; j++)
                    a[i, j] -= factor * a[k, j];
                b[i] -= factor * b[k];
            }
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = i + 1; j < n; j++)
                b[i] -= a[i, j] * b[j];
            b[i] /= a[i, i];
        }
        return b;
    }

    private static double Dot(double[] a, double[] b) => a.Zip(b, (x, y) => x * y).Sum();

    public static double Quantile(IEnumerable<double> values, double q)
    {
        var sorted = values.Order().ToArray();
        return sorted[(int)Math.Round(q * (sorted.Length - 1))];
    }

    /// <summary>The chance that a random fault scores higher than a random non-fault. 0.5 is guessing.</summary>
    private static double Auc(IEnumerable<Example> examples, Func<Example, double> score, Func<Example, bool?> truth)
    {
        var rows = examples.Where(e => truth(e) != null).Select(e => (Score: score(e), Yes: truth(e)!.Value)).OrderBy(r => r.Score).ToArray();
        double below = 0, pairs = 0;
        foreach (var (_, yes) in rows)
        {
            if (yes)
                pairs += below;
            else
                below++;
        }
        return pairs / below / (rows.Length - below);
    }

    /// <summary>
    /// Whether one more measurement would tell a bass fault from a mix that is bass-heavy on purpose. Validation only:
    /// it is a hint about what to try next, not a result.
    /// </summary>
    private static void CompareMeasures(Example[] train, Example[] validation)
    {
        static double Odds(double share) => Math.Log(Math.Max(share, 1e-6) / Math.Max(1 - share, 1e-6));
        (string Name, Func<Example, double[]> Inputs)[] sets =
        [
            ("contract only", BassInputs),
            ("+ share under 60 Hz", e => [.. BassInputs(e), Odds(e.Extra.SubShare)]),
            ("+ share 160-500 Hz", e => [.. BassInputs(e), Odds(e.Extra.LowMidShare)]),
            ("+ bass crest", e => [.. BassInputs(e), e.Extra.BassCrestDb]),
        ];
        Console.WriteLine("bass AUC in validation by measurement: faults against all, balanced, bass-led on purpose");
        foreach (var (name, inputs) in sets)
        {
            var weights = Fit(train, inputs, e => e.Bass);
            double Against(params Intent[] intents) => Auc(
                validation.Where(e => e.Bass == true || (e.Bass == false && intents.Contains(e.Source.Family.Intent))),
                e => Dot(weights, inputs(e)), e => e.Bass);
            Console.WriteLine($"  {name,-22} {Against(Enum.GetValues<Intent>()):0.000}  {Against(Intent.Balanced):0.000}  {Against(Intent.LowLed):0.000}");
        }

        // The contract measurements again, but averaged over several tracks that share the same fault, as when the
        // speaker and not the song is boomy. Tracks are drawn from all validation families, deliberate ones included.
        Console.WriteLine("bass AUC in validation for a +6 dB fault shared by several tracks");
        var clean = PerSource("clean");
        var faulty = PerSource("bass +6");
        var random = new Rng(77);
        foreach (var tracks in (int[])[1, 5, 20])
        {
            double Mean(double[] values) => Enumerable.Range(0, tracks).Average(_ => values[random.Int(0, values.Length)]);
            var with = Enumerable.Range(0, 1000).Select(_ => Mean(faulty)).ToArray();
            var without = Enumerable.Range(0, 1000).Select(_ => Mean(clean)).ToArray();
            Console.WriteLine($"  {tracks,2} tracks {with.Average(w => without.Count(o => w > o) / 1000.0):0.000}");
        }

        double[] PerSource(string scenario) => [.. validation.Where(e => e.Scenario.Name == scenario)
            .GroupBy(e => e.Source).Select(g => Quantile(g.Select(e => e.Window.Bass), 0.5))];
    }
}
