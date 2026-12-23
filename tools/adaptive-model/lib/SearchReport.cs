using System.Globalization;
using System.Text;

/// <summary>The final run of the search: the chosen attempt against the fixed rules, on one set of families.</summary>
internal static class SearchReport
{
    private const ulong Seed = 33;
    private const int SessionCount = 200;

    public static (string Text, bool Pass) Run(string title, string settingsPath, string cache, params Split[] splits)
    {
        var pool = new TrackPool(true, cache, splits);
        var families = TrackExperiment.Families(pool.Sources);
        var candidate = Search.Candidate;
        var (methods, earlier) = TrackExperiment.Load(settingsPath);
        // The fixed rules come first, the candidate last.
        Contender[] contenders = [.. TrackExperiment.Single(), methods.Single(m => m.Name == earlier), methods.Single(m => m.Name == earlier.Replace("Rules", "Learned")), candidate];
        var sessions = Enum.GetValues<Listening>().ToDictionary(kind => kind, kind => Session.Create(kind, pool.Sources, families, SessionCount, Seed));
        var mixed = sessions[Listening.Mixed];

        var report = new StringBuilder();
        void Line(string text = "") => report.Append(text).Append('\n');
        void Table(string head, IEnumerable<string> rows)
        {
            Line($"| {head} |");
            Line("|" + string.Concat(Enumerable.Repeat(" --- |", head.Split('|').Length)));
            foreach (var row in rows)
                Line($"| {row} |");
            Line();
        }

        Line($"## {title}");
        Line();
        Line($"{pool.Sources.Length} synthetic sources from {families.Length} families ({families.Count(f => f.Intent == Intent.Balanced)} balanced, {families.Count(f => f.Intent == Intent.LowLed)} bass-heavy and {families.Count(f => f.Intent == Intent.BrightLed)} bright on purpose). "
            + $"{SessionCount} sessions of each kind, tracks {Session.Settled + 1} to {Session.Length} counted.");
        Line();

        Line("### Mixed listening");
        Line();
        var played = contenders.AsParallel().AsOrdered().Select(c => (Contender: c, ByFault: Fault.All.ToDictionary(f => f, f => TrackExperiment.PlayAll(pool, mixed, c, f)))).ToArray();
        string Show(IEnumerable<Outcome> outcomes, Func<Outcome, int, bool> on) => TrackExperiment.Show(outcomes, on);
        Table("Detector | False: either | False: bass | False: highs | Bass +6 found | Bass +9 found | Highs +6 found | Highs +9 found", played.Select(p =>
            $"{p.Contender.Name} | {Show(p.ByFault[Fault.None], Outcome.AnyOn)} | {Show(p.ByFault[Fault.None], Outcome.BassOn)} | {Show(p.ByFault[Fault.None], Outcome.HighOn)}"
            + $" | {Show(p.ByFault[Fault.Bass6], Outcome.BassOn)} | {Show(p.ByFault[Fault.Bass9], Outcome.BassOn)} | {Show(p.ByFault[Fault.High6], Outcome.HighOn)} | {Show(p.ByFault[Fault.High9], Outcome.HighOn)}"));

        Line("Difference with the fixed rules, with 95% intervals from 200 rounds that draw the families again. Recall is over +6 and +9 dB.");
        Line();
        var rounds = TrackExperiment.Bootstrap(pool, families, contenders);
        double Bound(int c, int k, double q) => Training.Quantile(rounds.Select(r => r[c][k] - r[0][k]), q);
        Table("Detector | False: either | Bass recall | High recall", contenders.Select((c, i) => (c, i)).Skip(1).Select(x =>
        {
            double[] own = TrackExperiment.Scores(played[x.i].ByFault), reference = TrackExperiment.Scores(played[0].ByFault);
            string Cell(int k) => $"{TrackExperiment.Points(own[k] - reference[k])} ({TrackExperiment.Points(Bound(x.i, k, 0.025))} to {TrackExperiment.Points(Bound(x.i, k, 0.975))})";
            return $"{x.c.Name} | {Cell(0)} | {Cell(1)} | {Cell(2)}";
        }));

        Line("Tracks with the wrong band cut, over +6 and +9 dB.");
        Line();
        Table("Detector | Highs cut with a bass fault | Bass cut with a high fault", played.Select(p =>
            $"{p.Contender.Name} | {Show([.. p.ByFault[Fault.Bass6], .. p.ByFault[Fault.Bass9]], Outcome.HighOn)} | {Show([.. p.ByFault[Fault.High6], .. p.ByFault[Fault.High9]], Outcome.BassOn)}"));

        Line("The other detectors with their on levels moved **on these families** until neither band has more false activations than the fixed rules. For analysis only.");
        Line();
        double Rate(Outcome[] outcomes, Func<Outcome, int, bool> on) => TrackExperiment.Rate(TrackExperiment.Sum(outcomes, on));
        double bassLimit = Rate(played[0].ByFault[Fault.None], Outcome.BassOn), highLimit = Rate(played[0].ByFault[Fault.None], Outcome.HighOn);
        Table("Detector | False: either | False: bass | False: highs | Bass recall | High recall", contenders.AsParallel().AsOrdered().Select((c, i) =>
        {
            var matched = i == 0 || c == candidate ? c : TrackExperiment.Match(pool, mixed, c, bassLimit, highLimit);
            var byFault = Fault.All.ToDictionary(f => f, f => TrackExperiment.PlayAll(pool, mixed, matched, f));
            var scores = TrackExperiment.Scores(byFault);
            return $"{c.Name}{(matched == c ? " (as is)" : "")} | {scores[0]:P1} | {Rate(byFault[Fault.None], Outcome.BassOn):P1} | {Rate(byFault[Fault.None], Outcome.HighOn):P1} | {scores[1]:P0} | {scores[2]:P0}";
        }).ToArray());

        Line("### By kind of listening");
        Line();
        Line("Faults are +9 dB. The last two kinds don't count for the conditions.");
        Line();
        Contender[] pair = [contenders[0], candidate];
        Table("Listening | Detector | False: either | False: bass | False: highs | Bass found | Highs found", sessions.SelectMany(s => pair.Select(c => (s.Key, s.Value, c))).AsParallel().AsOrdered().Select(x =>
        {
            var healthy = TrackExperiment.PlayAll(pool, x.Value, x.c, Fault.None);
            return $"{TrackExperiment.Words(x.Key)} | {x.c.Name} | {Show(healthy, Outcome.AnyOn)} | {Show(healthy, Outcome.BassOn)} | {Show(healthy, Outcome.HighOn)}"
                + $" | {Show(TrackExperiment.PlayAll(pool, x.Value, x.c, Fault.Bass9), Outcome.BassOn)} | {Show(TrackExperiment.PlayAll(pool, x.Value, x.c, Fault.High9), Outcome.HighOn)}";
        }).ToArray());

        Line("### Time to detect and to recover");
        Line();
        Line($"Mixed listening. The evidence needs 15 different tracks: about {15 * TrackExperiment.SongMinutes:0} minutes of whole songs. Before that, the candidate is the fixed rules. "
            + "To recover, a +9 dB fault goes away after track 20, or the listener moves to a second device without one.");
        Line();
        Table("Detector | Fault | Tracks 1-15 found | Tracks 16-30 found | Fault gone: median tracks to let go | Fault gone: never let go in 10 tracks | New device: median tracks to let go", pair.SelectMany(c => Fault.All.Skip(1).Select(fault =>
        {
            var on = fault.IsBass ? (Func<Outcome, int, bool>)Outcome.BassOn : Outcome.HighOn;
            var outcomes = TrackExperiment.PlayAll(pool, mixed, c, fault);
            string Part(int from, int to) => TrackExperiment.Rate(TrackExperiment.Sum(outcomes, on, from, to)).ToString("P0");
            const int change = 20;
            (double Median, int Never, int Of) Wait(bool moves)
            {
                var waits = mixed.Select(s => TrackExperiment.Play(pool, s, t => t < change ? fault : Fault.None, c.Start(), moves ? t => t < change ? "A" : "B" : null)).Where(o => on(o, change - 1))
                    .Select(o => (double)Enumerable.Range(0, Session.Length - change).TakeWhile(i => on(o, change + i)).Count()).ToArray();
                return (waits.Length == 0 ? 0 : Training.Quantile(waits, 0.5), waits.Count(w => w >= Session.Length - change), waits.Length);
            }
            var (gone, moved) = (Wait(false), Wait(true));
            return $"{c.Name} | {fault.Name} | {Part(0, 15)} | {Part(15, Session.Length)} | {gone.Median} | {gone.Never} of {gone.Of} | {moved.Median}";
        })));

        Line("### Conditions");
        Line();
        var counted = sessions.Where(s => s.Key < Listening.OnlyBassHeavy).ToDictionary();
        var checks = Search.Check(Search.Measure(pool, counted, candidate), Search.Measure(pool, counted, contenders[0]));
        var gains = new[] { Bound(contenders.Length - 1, 1, 0.025), Bound(contenders.Length - 1, 2, 0.025) };
        var clear = gains.Any(g => g > 0);
        Line($"{checks.Count(c => c.Room >= 0)} of the {checks.Length} comparisons in conditions 1 to 4 pass. The five with the least room, in points (negative fails):");
        Line();
        Table("Comparison | Room", checks.OrderBy(c => c.Room).Take(Math.Max(5, checks.Count(c => c.Room < 0))).Select(c => $"{c.Name} | {(100 * c.Room).ToString("0.0", CultureInfo.InvariantCulture)}"));
        Line($"Condition 5, a clear gain: {(clear ? "pass" : "**fail**")} (bass: at least {100 * gains[0]:0.0} points, highs: at least {100 * gains[1]:0.0}).");
        Line();
        var pass = clear && checks.All(c => c.Room >= 0);
        Line(pass ? "**All conditions pass.**" : "**The conditions are not met.**");
        Line();
        return (report.ToString().Replace(" %", "%"), pass);
    }
}
