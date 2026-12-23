using System.Globalization;

/// <summary>The search described in search.md.</summary>
internal static class Search
{
    /// <summary>One idea: how many tracks, and which quantiles its bands may use.</summary>
    /// <param name="Margin">Room to spare that tuning asks for in the false activations of every kind but mixed.</param>
    /// <param name="Spreads">The spreads to try; without them, tuning doesn't look at how much the tracks differ.</param>
    /// <param name="Draws">Tuning asks for the conditions in this many draws of its families with replacement.</param>
    private sealed record Attempt(string Idea, int Size, double[] Quantiles, bool Bass = true, bool High = true, double Margin = 0, int Draws = 1, double[]? Spreads = null);

    private static readonly Attempt[] Attempts =
    [
        new("10 tracks, median", 10, [0.5]),
        new("10 tracks, low track", 10, [0.1, 0.2, 0.3]),
        new("5 tracks, low track", 5, [0, 0.25]),
        new("15 tracks, low track", 15, [0.1, 0.15, 0.2, 0.25, 0.3]),
        new("15 tracks, low track, bass only, tuned with room to spare", 15, [0, 0.1, 0.2], High: false, Margin: 0.015, Draws: 4),
        new("15 tracks, low track, only if the tracks differ", 15, [0, 0.1, 0.2], Margin: 0.005, Draws: 3, Spreads: [0.5, 1, 1.5, 2]),
        new("the same, with more room to spare", 15, [0, 0.1], Margin: 0.02, Draws: 6, Spreads: [1.5, 2, 2.5, 3]),
        new("the same, lowest track, room in between", 15, [0], Margin: 0.01, Draws: 5, Spreads: [1.5, 1.75, 2, 2.25, 2.5]),
        new("the same again on other families", 15, [0], Margin: 0.01, Draws: 5, Spreads: [1.5, 1.75, 2, 2.25, 2.5]),
    ];

    private static readonly Split[] Development = [Split.Train, Split.Validation, Split.Test, Split.NewTest, Split.Search];
    private static readonly Listening[] Counted = [.. Enum.GetValues<Listening>().Where(k => k < Listening.OnlyBassHeavy)];

    /// <summary>All the rates that the protocol compares, for one detector on one set of sessions.</summary>
    internal sealed record Rates(
        Dictionary<Listening, (double Any, double Bass, double High)> False, Dictionary<Listening, (double Bass, double High)> Recall, double HighCutOnBassFault, double BassCutOnHighFault);

    public static Rates Measure(TrackPool pool, Dictionary<Listening, Session[]> sessions, Contender contender)
    {
        var falses = new Dictionary<Listening, (double, double, double)>();
        var recalls = new Dictionary<Listening, (double, double)>();
        double wrongHigh = 0, wrongBass = 0;
        foreach (var (kind, list) in sessions)
        {
            double Rate(IEnumerable<Outcome> outcomes, Func<Outcome, int, bool> on) => TrackExperiment.Rate(TrackExperiment.Sum(outcomes, on));
            var healthy = TrackExperiment.PlayAll(pool, list, contender, Fault.None);
            falses[kind] = (Rate(healthy, Outcome.AnyOn), Rate(healthy, Outcome.BassOn), Rate(healthy, Outcome.HighOn));
            var bass = TrackExperiment.PlayAll(pool, list, contender, Fault.Bass9);
            var high = TrackExperiment.PlayAll(pool, list, contender, Fault.High9);
            if (kind == Listening.Mixed)
            {
                bass = [.. bass, .. TrackExperiment.PlayAll(pool, list, contender, Fault.Bass6)];
                high = [.. high, .. TrackExperiment.PlayAll(pool, list, contender, Fault.High6)];
                (wrongHigh, wrongBass) = (Rate(bass, Outcome.HighOn), Rate(high, Outcome.BassOn));
            }
            recalls[kind] = (Rate(bass, Outcome.BassOn), Rate(high, Outcome.HighOn));
        }
        return new(falses, recalls, wrongHigh, wrongBass);
    }

    /// <summary>
    /// Conditions 1 to 4 of the protocol as room to spare, in points: negative is a fail. The clear gain needs the
    /// bootstrap and is checked at the end.
    /// </summary>
    public static (string Name, double Room)[] Check(Rates mine, Rates theirs) =>
    [
        .. mine.False.Keys.SelectMany(kind =>
        {
            var (a, b) = (mine.False[kind], theirs.False[kind]);
            var mixed = kind == Listening.Mixed;
            double total = mixed ? 0 : 0.02, band = mixed ? 0.01 : 0.02;
            var name = $"false, {TrackExperiment.Words(kind)}";
            return new[] { (name, b.Any + total - a.Any), ($"{name}, bass", b.Bass + band - a.Bass), ($"{name}, highs", b.High + band - a.High) };
        }),
        .. mine.Recall.Keys.SelectMany(kind =>
        {
            var (a, b) = (mine.Recall[kind], theirs.Recall[kind]);
            var slack = kind == Listening.Mixed ? 0 : 0.02;
            var name = $"recall, {TrackExperiment.Words(kind)}";
            return new[] { ($"{name}, bass", a.Bass + slack - b.Bass), ($"{name}, highs", a.High + slack - b.High) };
        }),
        ("highs cut with a bass fault", theirs.HighCutOnBassFault + 0.01 - mine.HighCutOnBassFault),
        ("bass cut with a high fault", theirs.BassCutOnHighFault + 0.01 - mine.BassCutOnHighFault),
    ];

    public static Contender Hybrid(string name, int size, BandRule bass, BandRule high) =>
        new(name, (_, _) => new HybridDetector(size, bass, high), 0, 0, 0, 0);

    private static Dictionary<Listening, Session[]> Sessions(TrackPool pool, Family[] families, int count, ulong seed) =>
        Counted.ToDictionary(kind => kind, kind => Session.Create(kind, pool.Sources, families, count, seed));

    /// <summary>A random half of the families of every intent, and the other half.</summary>
    private static (Family[] Tune, Family[] Check) Halves(TrackPool pool, int number)
    {
        var random = new Rng((ulong)number * 977 + 3);
        var tune = TrackExperiment.Families(pool.Sources).GroupBy(f => f.Intent)
            .SelectMany(g => g.Select(f => (f, order: random.Next())).OrderBy(x => x.order).Take(g.Count() / 2).Select(x => x.f)).ToHashSet();
        var all = TrackExperiment.Families(pool.Sources);
        return ([.. all.Where(tune.Contains)], [.. all.Where(f => !tune.Contains(f))]);
    }

    public static void Run(int number, string cache)
    {
        var attempt = Attempts[number - 1];
        var pool = new TrackPool(true, cache, Development);
        var (tune, check) = Halves(pool, number);
        var random = new Rng((ulong)number * 977 + 4);
        var draws = Enumerable.Range(0, attempt.Draws).Select(draw =>
        {
            Family[] families = draw == 0 ? tune : [.. tune.GroupBy(f => f.Intent).SelectMany(g => g.Select(_ => g.ElementAt(random.Int(0, g.Count()))))];
            var sessions = Sessions(pool, families, 60, (ulong)(number * 10 + draw * 1000));
            return (sessions, reference: Measure(pool, sessions, TrackExperiment.Fixed()));
        }).ToArray();

        BandRule Best(bool isBass)
        {
            var grid = from q in attempt.Quantiles
                       from level in Enumerable.Range(0, 17).Select(i => (isBass ? -1.0 : -3.5) + i * 0.25)
                       from clear in Enumerable.Range(0, attempt.Spreads == null ? 12 : 5).Select(i => attempt.Spreads == null ? level - 0.25 - i * 0.25 : (isBass ? -1 : -3) - i * 0.25).Append(double.NegativeInfinity)
                       from spread in attempt.Spreads ?? [0]
                       select new BandRule(q, level, clear, spread);
            return grid.AsParallel().AsOrdered().Select(rule =>
            {
                var contender = isBass ? Hybrid("", attempt.Size, rule, BandRule.Unused) : Hybrid("", attempt.Size, BandRule.Unused, rule);
                double room = double.PositiveInfinity, gain = 0;
                // First only the false activations where they are most likely, because most rules already fail there.
                foreach (var (sessions, reference) in draws)
                    foreach (var kind in (Listening[])[isBass ? Listening.MostlyBassHeavy : Listening.MostlyBright, Listening.OneFamily, Listening.Mixed])
                    {
                        if (room < -0.03)
                            break; // Far from passing. If no rule passes, the one that comes closest is taken.
                        var healthy = TrackExperiment.PlayAll(pool, sessions[kind], contender, Fault.None);
                        var limit = kind == Listening.Mixed ? 0 : 0.02 - attempt.Margin;
                        room = Math.Min(room, reference.False[kind].Any + limit - TrackExperiment.Rate(TrackExperiment.Sum(healthy, Outcome.AnyOn)));
                    }
                if (room < 0)
                    return (rule, score: room - 1);
                foreach (var (sessions, reference) in draws)
                {
                    var rates = Measure(pool, sessions, contender);
                    room = Math.Min(room, Check(rates, reference).Min(c => c.Room - (c.Name.StartsWith("false, ") && !c.Name.StartsWith("false, mixed") ? attempt.Margin : 0)));
                    var (mine, theirs) = (rates.Recall[Listening.Mixed], reference.Recall[Listening.Mixed]);
                    gain += (isBass ? mine.Bass - theirs.Bass : mine.High - theirs.High) / draws.Length;
                    if (room < -0.03)
                        break;
                }
                // Passing comes first, then recall.
                return (rule, score: room < 0 ? room - 1 : gain);
            }).MaxBy(x => x.score).rule;
        }
        var bass = attempt.Bass ? Best(true) : BandRule.Unused;
        var high = attempt.High ? Best(false) : BandRule.Unused;
        var chosen = Hybrid(attempt.Idea, attempt.Size, bass, high);
        Console.WriteLine($"Attempt {number}: {attempt.Idea}");
        Console.WriteLine($"  bass {bass}");
        Console.WriteLine($"  high {high}");
        Report("tuned on", pool, draws[0].sessions, chosen, draws[0].reference);
        var others = Sessions(pool, check, 150, (ulong)number * 10 + 1);
        Report("checked on", pool, others, chosen, Measure(pool, others, TrackExperiment.Fixed()));
    }

    /// <summary>The attempts that met every condition on the families they weren't tuned on.</summary>
    private static readonly Contender[] Finalists =
    [
        Hybrid("Attempt 7", 15, new(0, -1, double.NegativeInfinity, 2.5), new(0, -3.5, -3.75, 3)),
        Hybrid("Attempt 8", 15, new(0, -0.75, double.NegativeInfinity, 2.5), new(0, -2.75, -3.75, 2)),
        Hybrid("Attempt 9", 15, new(0, -0.75, double.NegativeInfinity, 2.25), new(0, -3, -3.5, 2)),
    ];

    /// <summary>The one that met the conditions in most draws of "search compare": 24 of 24.</summary>
    public static readonly Contender Candidate = Finalists[1] with { Name = "Fixed rules + 15 tracks" };

    /// <summary>How often each finalist meets the conditions when the development families are drawn again with replacement.</summary>
    public static void Compare(string cache)
    {
        var pool = new TrackPool(true, cache, Development);
        var random = new Rng(41);
        var all = TrackExperiment.Families(pool.Sources);
        var draws = Enumerable.Range(0, 24).Select(draw =>
            Sessions(pool, [.. all.GroupBy(f => f.Intent).SelectMany(g => g.Select(_ => g.ElementAt(random.Int(0, g.Count()))))], 100, (ulong)(5000 + draw))).ToArray();
        var fixedRules = draws.AsParallel().AsOrdered().Select(d => Measure(pool, d, TrackExperiment.Fixed())).ToArray();
        foreach (var finalist in Finalists)
        {
            var rates = draws.AsParallel().AsOrdered().Select(d => Measure(pool, d, finalist)).ToArray();
            var failed = rates.Select((r, i) => Check(r, fixedRules[i]).Where(c => c.Room < 0).ToArray()).ToArray();
            double Mean(Func<Rates, double> of) => rates.Select((r, i) => of(r) - of(fixedRules[i])).Average() * 100;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{finalist.Name}: meets every condition in {failed.Count(f => f.Length == 0)} of {draws.Length} draws; against the fixed rules, false {Mean(r => r.False[Listening.Mixed].Any):+0.0;-0.0}, bass found {Mean(r => r.Recall[Listening.Mixed].Bass):+0.0;-0.0}, highs found {Mean(r => r.Recall[Listening.Mixed].High):+0.0;-0.0} points"));
            foreach (var g in failed.SelectMany(f => f).GroupBy(c => c.Name).OrderByDescending(g => g.Count()))
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {g.Key}: {g.Count()} draws, by up to {-100 * g.Min(c => c.Room):0.0} points"));
        }
    }

    private static void Report(string name, TrackPool pool, Dictionary<Listening, Session[]> sessions, Contender contender, Rates theirs)
    {
        var mine = Measure(pool, sessions, contender);
        var checks = Check(mine, theirs);
        string P(double x) => (100 * x).ToString("0.0", CultureInfo.InvariantCulture);
        var (f, g) = (mine.False[Listening.Mixed], theirs.False[Listening.Mixed]);
        var (r, s) = (mine.Recall[Listening.Mixed], theirs.Recall[Listening.Mixed]);
        Console.WriteLine($"  {name}: false {P(f.Any)} ({P(g.Any)}), bass found {P(r.Bass)} ({P(s.Bass)}), highs found {P(r.High)} ({P(s.High)}); fixed rules in brackets");
        Console.WriteLine($"    {checks.Count(c => c.Room < 0)} of {checks.Length} conditions fail" + string.Concat(checks.Where(c => c.Room < 0).OrderBy(c => c.Room).Select(c => $"; {c.Name} by {P(-c.Room)}")));
        Console.WriteLine("    tightest: " + string.Join("; ", checks.OrderBy(c => c.Room).Take(5).Select(c => $"{c.Name} {P(c.Room)}")));
    }
}
