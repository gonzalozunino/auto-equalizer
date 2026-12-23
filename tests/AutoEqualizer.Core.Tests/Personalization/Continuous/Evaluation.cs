using System.Globalization;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;

namespace ContinuousLearning;

internal delegate SoundProfile Estimator(SoundProfile calibration, Genre genre, IReadOnlyList<Saved> history);

/// <summary>A running average that remembers how many values went in.</summary>
internal record struct Mean(double Sum, long Count)
{
    public void Add(double value) => (Sum, Count) = (Sum + value, Count + 1);
    public readonly double Value => Count == 0 ? double.NaN : Sum / Count;
}

/// <summary>What one listener got from one rule, added up over every save, genre and band.</summary>
internal sealed class Score
{
    /// <summary>Distance in dB from what was wanted, on bands where the listener wants a change of 0.5 dB or more.</summary>
    public Mean WantedError;

    /// <summary>Share of those bands moved the right way, and the wrong way.</summary>
    public Mean Right, Wrong;

    /// <summary>Size in dB of the change on bands that should be left alone: in genres already edited, and in others.</summary>
    public Mean NeutralEdited, NeutralUnseen;

    /// <summary>Share of the bands to leave alone, in genres never edited, that moved at all.</summary>
    public Mean UnseenMoved;

    /// <summary>Saves until half of the wanted bands move the right way, averaged over genres. Null if it never happens.</summary>
    public int? SavesToAdapt;

    /// <summary>After the taste turns around: saves until no more than a tenth of the wanted bands go the wrong way.</summary>
    public int? SavesToRecover;

    public bool Turned;
    public double Lowest, Highest;
}

/// <summary>A difference between two rules, averaged over listeners, with a 95% interval.</summary>
internal readonly record struct Difference(double Mean, double Margin, int Listeners)
{
    public double Low => Mean - Margin;
    public double High => Mean + Margin;
}

internal static class Evaluation
{
    public const int ListenersPerFamily = 400;
    public const int DevelopmentSeed = 1_000_000;
    public const int HeldOutSeed = 77_000_000;

    /// <summary>Bands the listener wants moved by less than this are bands to leave alone.</summary>
    private const double Neutral = 0.25;
    private const double Wanted = 0.5;
    private const double Moved = 0.05;

    private static readonly SoundProfile Flat = new(1, new double[EqBands.Count]);

    public static Listener[] Make(Family family, int index, int seed) =>
        Enumerable.Range(0, ListenersPerFamily).Select(n => family.Make(new Random(seed + index * 10_000 + n))).ToArray();

    public static Score[] Run(Estimator estimate, IReadOnlyList<Listener> listeners) =>
        listeners.AsParallel().AsOrdered().Select(listener => Run(estimate, listener)).ToArray();

    /// <summary>Replays the saves one at a time and looks at every genre's preset after each, from the first save on.</summary>
    private static Score Run(Estimator estimate, Listener listener)
    {
        var score = new Score();
        var edited = new HashSet<Genre>();
        int? turnedAt = null;
        for (var n = 0; n < listener.Saves.Count; n++)
        {
            if (listener.Saves[n].Source is { } source) edited.Add(source);
            var history = listener.Saves.Take(n + 1).TakeLast(ReferenceEstimator.Window).ToArray();
            Mean right = default, wrong = default;
            foreach (var genre in GenreInfo.All)
            {
                var wanted = listener.Wanted(n, genre);
                if (n > 0 && turnedAt is null && wanted.Zip(listener.Wanted(0, genre)).Any(p => p.First * p.Second < 0)) turnedAt = n;
                var learned = estimate(Flat, genre, history).OffsetsDb;
                for (var band = 0; band < EqBands.Count; band++)
                {
                    score.Lowest = Math.Min(score.Lowest, learned[band]);
                    score.Highest = Math.Max(score.Highest, learned[band]);
                    var moved = Math.Abs(learned[band]) >= Moved;
                    if (Math.Abs(wanted[band]) >= Wanted)
                    {
                        var agrees = learned[band] * wanted[band] > 0;
                        score.WantedError.Add(Math.Abs(learned[band] - wanted[band]));
                        right.Add(moved && agrees ? 1 : 0);
                        wrong.Add(moved && !agrees ? 1 : 0);
                    }
                    else if (Math.Abs(wanted[band]) < Neutral)
                    {
                        if (edited.Contains(genre)) score.NeutralEdited.Add(Math.Abs(learned[band]));
                        else
                        {
                            score.NeutralUnseen.Add(Math.Abs(learned[band]));
                            score.UnseenMoved.Add(moved ? 1 : 0);
                        }
                    }
                }
            }
            score.Right = new(score.Right.Sum + right.Sum, score.Right.Count + right.Count);
            score.Wrong = new(score.Wrong.Sum + wrong.Sum, score.Wrong.Count + wrong.Count);
            if (right.Count == 0) continue;
            if (turnedAt is null && right.Value >= 0.5) score.SavesToAdapt ??= n + 1;
            if (turnedAt is { } turn && wrong.Value <= 0.1) score.SavesToRecover ??= n - turn + 1;
        }
        score.Turned = turnedAt is not null;
        return score;
    }

    /// <summary>Every listener counts the same, however many bands they contribute.</summary>
    public static double Average(IEnumerable<Score> scores, Func<Score, Mean> metric) =>
        scores.Select(metric).Where(m => m.Count > 0).Select(m => m.Value).DefaultIfEmpty(double.NaN).Average();

    public static long Cells(IEnumerable<Score> scores, Func<Score, Mean> metric) => scores.Sum(s => metric(s).Count);

    /// <summary>The same listeners under both rules, so what makes one listener harder than another cancels out.</summary>
    public static Difference Compare(IReadOnlyList<Score> candidate, IReadOnlyList<Score> reference, Func<Score, Mean> metric)
    {
        var differences = candidate.Zip(reference)
            .Where(p => metric(p.First).Count > 0)
            .Select(p => metric(p.First).Value - metric(p.Second).Value).ToArray();
        if (differences.Length < 2) return new(double.NaN, double.NaN, differences.Length);
        var mean = differences.Average();
        var variance = differences.Sum(d => (d - mean) * (d - mean)) / (differences.Length - 1);
        return new(mean, 1.96 * Math.Sqrt(variance / differences.Length), differences.Length);
    }

    /// <summary>Median, with "never" counted as later than anything.</summary>
    public static double MedianSaves(IEnumerable<int?> saves)
    {
        var sorted = saves.Select(s => s ?? double.PositiveInfinity).Order().ToArray();
        return sorted.Length == 0 ? double.NaN : sorted[(sorted.Length - 1) / 2];
    }

    /// <summary>Compares every rule on the same listeners. The last rule is the one being judged against the second to last.</summary>
    public static string Report(string title, IReadOnlyList<(Family Family, Score[][] Scores)> results, string[] rules)
    {
        var text = new System.Text.StringBuilder();
        void Line(FormattableString line) => text.AppendLine(line.ToString(CultureInfo.InvariantCulture));
        Line($"## {title}: {ListenersPerFamily} listeners per family");
        Line($"| Family | Rule | Error, wanted bands | Right way | Wrong way | Neutral, edited genres | Neutral, unseen genres | Unseen moved | Saves to adapt (never) | Saves to recover (never) | Min/max |");
        Line($"|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var (family, scores) in results)
        {
            for (var i = 0; i < rules.Length; i++)
            {
                var s = scores[i];
                var turned = s.Where(x => x.Turned).ToArray();
                var adapt = Cells(s, x => x.Right) == 0 ? "-"
                    : FormattableString.Invariant($"{MedianSaves(s.Select(x => x.SavesToAdapt))} ({s.Count(x => x.SavesToAdapt is null)}/{s.Length})");
                var recover = turned.Length == 0 ? "-"
                    : FormattableString.Invariant($"{MedianSaves(turned.Select(x => x.SavesToRecover))} ({turned.Count(x => x.SavesToRecover is null)}/{turned.Length})");
                Line($"| {(i == 0 ? family.Name : "")} | {rules[i]} | {Average(s, x => x.WantedError):0.000} | {Average(s, x => x.Right):P1} | {Average(s, x => x.Wrong):P2} | {Average(s, x => x.NeutralEdited):0.000} | {Average(s, x => x.NeutralUnseen):0.000} | {Average(s, x => x.UnseenMoved):P1} | {adapt} | {recover} | {s.Min(x => x.Lowest):0.00}/{s.Max(x => x.Highest):0.00} |");
            }
            Line($"| | values | {Cells(scores[0], x => x.WantedError)} | {Cells(scores[0], x => x.Right)} | {Cells(scores[0], x => x.Wrong)} | {Cells(scores[0], x => x.NeutralEdited)} | {Cells(scores[0], x => x.NeutralUnseen)} | {Cells(scores[0], x => x.UnseenMoved)} | | | |");
        }
        return text.ToString().Replace("NaN%", "-").Replace("NaN", "-");
    }
}
