using System.Globalization;
using System.Text;
using AutoEqualizer.Core.AdaptiveModel;

/// <summary>A detector whose on levels can be moved, so that detectors can be compared at the same false activation rate.</summary>
/// <param name="Low">Below any useful bass and high level.</param>
/// <param name="Top">Above any useful one.</param>
internal sealed record Contender(string Name, Func<double, double, ISessionDetector> Create, double Bass, double High, double Low, double Top)
{
    public ISessionDetector Start() => Create(Bass, High);
}

/// <summary>What happened in one session, by track.</summary>
/// <param name="Bass">Whether the bass cut was on for at least half of the track's audible seconds.</param>
/// <param name="Audible">False for silent tracks, which aren't counted.</param>
/// <param name="FirstBass">Seconds of the session until the first bass cut, or null.</param>
internal sealed record Outcome(bool[] Bass, bool[] High, bool[] Audible, double? FirstBass, double? FirstHigh)
{
    public (int On, int Of) Count(Func<Outcome, int, bool> on, int from, int to = Session.Length)
    {
        int hits = 0, all = 0;
        for (var t = from; t < to; t++)
            if (Audible[t])
            {
                all++;
                hits += on(this, t) ? 1 : 0;
            }
        return (hits, all);
    }

    public static bool BassOn(Outcome o, int t) => o.Bass[t];
    public static bool HighOn(Outcome o, int t) => o.High[t];
    public static bool AnyOn(Outcome o, int t) => o.Bass[t] || o.High[t];
}

/// <summary>Whether several tracks on one device tell a fault from a song that is meant to sound that way.</summary>
internal static class TrackExperiment
{
    private const ulong TuneSeed = 11, TestSeed = 22;
    private const int SessionCount = 200;

    /// <summary>The app would hear whole songs; the simulated ones last 30 s. Times are also given for songs this long.</summary>
    public const double SongMinutes = 3.5;

    // ---- Tuning: training and validation families only ----

    public static void Tune(string settingsPath)
    {
        var pool = new TrackPool(withQuiet: false, null, Split.Train, Split.Validation);
        var training = pool.Sources.Where(s => s.Family.Split == Split.Train).ToArray();
        var fitSessions = Session.Create(Listening.Mixed, training, Families(training), SessionCount, TuneSeed);
        var sessions = Session.Create(Listening.Mixed, pool.Sources, Families(pool.Sources), SessionCount, TuneSeed + 1);

        var fixedRules = Fixed();
        double bassLimit = FalseRate(pool, sessions, fixedRules, Outcome.BassOn), highLimit = FalseRate(pool, sessions, fixedRules, Outcome.HighOn);
        Console.WriteLine($"Fixed rules, false activations by track while tuning: bass {bassLimit:P1}, highs {highLimit:P1}");
        var (fixedBass, fixedHigh) = Recall(pool, sessions, fixedRules);
        Console.WriteLine($"  recall: bass {fixedBass:P1}, highs {fixedHigh:P1}");

        var lines = new List<string>();
        (string Name, double Gain) best = ("", double.NegativeInfinity);
        var results = TrackMethod.All.AsParallel().AsOrdered().Select(method =>
        {
            var model = method.Evidence == Evidence.Learned ? FitModel(pool, fitSessions, method) : null;
            var contender = Match(pool, sessions, Multi(method, model, 0, 0), bassLimit, highLimit);
            contender = Multi(method, model, Math.Round(contender.Bass, 4), Math.Round(contender.High, 4));
            return (method, model, contender, Recall: Recall(pool, sessions, contender));
        }).ToArray();
        foreach (var (method, model, contender, recall) in results)
        {
            Console.WriteLine($"{method.Name,-36} on at {contender.Bass,8:0.000} {contender.High,8:0.000}  recall: bass {recall.Bass:P1}, highs {recall.High:P1}");
            var gain = Math.Min(recall.Bass - fixedBass, recall.High - fixedHigh);
            if (gain > best.Gain)
                best = (method.Name, gain);
            lines.Add(string.Join(" | ", method.Name, Text([contender.Bass, contender.High]), Text(model?.Bass ?? []), Text(model?.High ?? [])));
        }
        Console.WriteLine($"Best while tuning: {best.Name}, {best.Gain:P1} over the fixed rules in its weaker band");
        lines.Insert(0, $"candidate | {best.Name}");
        lines.Insert(0, "# Written by tools/adaptive-model (tracks tune). Method | on levels | bass weights | high weights");
        File.WriteAllText(settingsPath, string.Join('\n', lines) + "\n");
    }

    private static string Text(double[] values) => string.Join(' ', values.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture)));

    public static (Contender[] Methods, string Candidate) Load(string settingsPath)
    {
        var lines = File.ReadAllLines(settingsPath).Where(l => !l.StartsWith('#')).Select(l => l.Split('|', StringSplitOptions.TrimEntries)).ToArray();
        static double[] Numbers(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture))];
        var methods = TrackMethod.All.Select(method =>
        {
            var line = lines.Single(l => l[0] == method.Name);
            var on = Numbers(line[1]);
            return Multi(method, method.Evidence == Evidence.Learned ? new TrackModel(Numbers(line[2]), Numbers(line[3])) : null, on[0], on[1]);
        }).ToArray();
        return (methods, lines.Single(l => l[0] == "candidate")[1]);
    }

    /// <summary>One row per session, fault and settled track. No cuts are on: the model learns from uncorrected sound.</summary>
    private static TrackModel FitModel(TrackPool pool, Session[] sessions, TrackMethod method)
    {
        var bass = new List<(double[], bool, double)>();
        var high = new List<(double[], bool, double)>();
        foreach (var session in sessions)
            foreach (var fault in Fault.All)
            {
                var detector = new AfterTracks(method with { Evidence = Evidence.Learned }, null, double.PositiveInfinity, double.PositiveInfinity);
                foreach (var song in session.Songs)
                {
                    detector.EndTrack(pool[song!, fault, false], 0);
                    if (detector.Values is not { } combined)
                        continue;
                    var inputs = detector.Inputs(combined);
                    bass.Add((inputs.Bass, fault.IsBass, 1));
                    high.Add((inputs.High, fault.IsHigh, 1));
                }
            }
        static double[] Rounded(double[] weights) => [.. weights.Select(w => Math.Round(w, 4))];
        return new TrackModel(Rounded(Training.Fit([.. bass])), Rounded(Training.Fit([.. high])));
    }

    // ---- The contenders ----

    public static Contender Fixed() => new("Fixed rules", (b, h) => new EverySecond(() => ThresholdDetector.On(b, h)), 0.62, 0.22, 0, 1.5);

    public static Contender[] Single() =>
    [
        Fixed(),
        Fixed() with { Name = "Re-tuned rules", Bass = 0.689, High = 0.101 },
        new("Single-track TonePredictor", (b, h) => new EverySecond(() => new ModelDetector(b, h)), 0, 0, -40, 20),
    ];

    private static Contender Multi(TrackMethod method, TrackModel? model, double bass, double high) =>
        new(method.Name, (b, h) => new AfterTracks(method, model, b, h), bass, high, method.Evidence == Evidence.Rules ? 0 : -60, method.Evidence == Evidence.Rules ? 1.5 : 60);

    // ---- Playing sessions ----

    public static Family[] Families(Source[] sources) => [.. sources.Select(s => s.Family).Distinct()];

    /// <summary>The host cuts 2 dB while a detector is on, and the detector hears the result.</summary>
    public static Outcome Play(TrackPool pool, Session session, Func<int, Fault> fault, ISessionDetector detector, Func<int, string>? device = null)
    {
        bool[] bass = new bool[Session.Length], high = new bool[Session.Length], audible = new bool[Session.Length];
        double? firstBass = null, firstHigh = null;
        var current = "";
        for (var t = 0; t < Session.Length; t++)
        {
            var name = device?.Invoke(t) ?? "A";
            if (name != current)
                detector.UseDevice(current = name);
            var song = session.Songs[t];
            var track = song == null ? TrackPool.Silence(pool.Sources[0]) : pool[song, fault(t), session.Kind == Listening.QuietPassages];
            int bassSeconds = 0, highSeconds = 0, seconds = 0, cut = 0;
            for (var i = 0; i < Scenario.Seconds; i++)
            {
                cut = (detector.Now.Bass ? 1 : 0) + (detector.Now.High ? 2 : 0);
                var frame = track.ByCut[cut][i];
                detector.Hear(frame);
                if (detector.Now.Bass)
                    firstBass ??= t * Scenario.Seconds + i + 1;
                if (detector.Now.High)
                    firstHigh ??= t * Scenario.Seconds + i + 1;
                if (frame.RmsDb <= ToneWindow.SilenceDb)
                    continue;
                seconds++;
                bassSeconds += detector.Now.Bass ? 1 : 0;
                highSeconds += detector.Now.High ? 1 : 0;
            }
            (bass[t], high[t], audible[t]) = (bassSeconds * 2 >= seconds, highSeconds * 2 >= seconds, seconds > 0);
            detector.EndTrack(track, cut);
        }
        return new Outcome(bass, high, audible, firstBass, firstHigh);
    }

    public static Outcome[] PlayAll(TrackPool pool, Session[] sessions, Contender contender, Fault fault) =>
        [.. sessions.Select(s => Play(pool, s, _ => fault, contender.Start()))];

    public static (int On, int Of) Sum(IEnumerable<Outcome> outcomes, Func<Outcome, int, bool> on, int from = Session.Settled, int to = Session.Length) =>
        outcomes.Select(o => o.Count(on, from, to)).Aggregate((On: 0, Of: 0), (a, b) => (a.On + b.On, a.Of + b.Of));

    public static double Rate((int On, int Of) count) => count.Of == 0 ? 0 : (double)count.On / count.Of;

    private static double FalseRate(TrackPool pool, Session[] sessions, Contender contender, Func<Outcome, int, bool> on) =>
        Rate(Sum(PlayAll(pool, sessions, contender, Fault.None), on));

    private static (double Bass, double High) Recall(TrackPool pool, Session[] sessions, Contender contender)
    {
        double Of(Fault a, Fault b, Func<Outcome, int, bool> on) =>
            Rate(Sum(PlayAll(pool, sessions, contender, a).Concat(PlayAll(pool, sessions, contender, b)), on));
        return (Of(Fault.Bass6, Fault.Bass9, Outcome.BassOn), Of(Fault.High6, Fault.High9, Outcome.HighOn));
    }

    /// <summary>The lowest on levels that keep false activations of each band within its limit.</summary>
    public static Contender Match(TrackPool pool, Session[] sessions, Contender contender, double bassLimit, double highLimit)
    {
        double Search(Func<double, Contender> at, Func<Outcome, int, bool> on, double limit)
        {
            double low = contender.Low, high = contender.Top;
            for (var i = 0; i < 18; i++)
            {
                var middle = (low + high) / 2;
                if (FalseRate(pool, sessions, at(middle), on) <= limit)
                    high = middle;
                else
                    low = middle;
            }
            return high;
        }
        // The other band stays off meanwhile, so that its cut doesn't interfere.
        return contender with
        {
            Bass = Search(level => contender with { Bass = level, High = contender.Top }, Outcome.BassOn, bassLimit),
            High = Search(level => contender with { High = level, Bass = contender.Top }, Outcome.HighOn, highLimit),
        };
    }

    // ---- The report ----

    public static string Evaluate(string settingsPath, Split split)
    {
        var (methods, candidateName) = Load(settingsPath);
        var contenders = Single().Concat(methods).ToArray();
        var candidate = methods.Single(m => m.Name == candidateName);
        var fixedRules = contenders[0];
        // Longer tables only follow the single-track detectors and the candidate's size, with and without learning.
        var setup = candidateName[candidateName.IndexOf(',')..];
        Contender[] main = [.. contenders[..3], .. methods.Where(m => m.Name.EndsWith(setup) && (m == candidate || m.Name.StartsWith("Rules") || m.Name.StartsWith("Learned")))];

        var pool = split == Split.Validation ? new TrackPool(true, null, Split.Train, Split.Validation) : new TrackPool(true, null, split);
        var families = Families(pool.Sources);
        var mixed = Session.Create(Listening.Mixed, pool.Sources, families, SessionCount, TestSeed);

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

        Line($"# Several tracks on one device: {(split == Split.NewTest ? "new test families" : split == Split.Test ? "earlier test families" : "tuning families")}");
        Line();
        Line($"Written by `tools/adaptive-model` (`tracks evaluate`). {pool.Sources.Length} synthetic sources from {families.Length} families: " +
            string.Join(", ", families.Select(f => f.Name)) + ". " +
            $"Every row plays the same {SessionCount} sessions of {Session.Length} tracks of {Scenario.Seconds} s. A track counts as *on* if the cut was on for at least half of its audible seconds, " +
            $"and only tracks {Session.Settled + 1} to {Session.Length} count, when every detector has heard enough unless songs repeat or are silent. The host cuts {-Scenario.HostCutDb} dB while a detector is on, and the detector hears the result.");
        Line();

        Line("## All detectors, mixed listening");
        Line();
        Line("80% balanced songs, 10% bass-heavy and 10% bright on purpose. On levels were set on the tuning families to allow the same false activations as the fixed rules there. *Candidate* did best in tuning.");
        Line();
        var played = contenders.AsParallel().AsOrdered().Select(c => (Contender: c, ByFault: Fault.All.ToDictionary(f => f, f => PlayAll(pool, mixed, c, f)))).ToArray();
        Table("Detector | False: bass | False: highs | Bass +6 found | Bass +9 found | Highs +6 found | Highs +9 found", played.Select(p =>
            $"{p.Contender.Name}{(p.Contender == candidate ? " (**candidate**)" : "")} | {Show(p.ByFault[Fault.None], Outcome.BassOn)} | {Show(p.ByFault[Fault.None], Outcome.HighOn)}"
            + $" | {Show(p.ByFault[Fault.Bass6], Outcome.BassOn)} | {Show(p.ByFault[Fault.Bass9], Outcome.BassOn)}"
            + $" | {Show(p.ByFault[Fault.High6], Outcome.HighOn)} | {Show(p.ByFault[Fault.High9], Outcome.HighOn)}"));

        Line("## Uncertainty");
        Line();
        Line("95% intervals from 200 rounds that draw the families again with replacement and make 60 new sessions each. The differences compare both detectors in the same round. Recall is over +6 and +9 dB together.");
        Line();
        var rounds = Bootstrap(pool, families, main);
        Table("Detector | False: bass or highs | Bass recall | High recall | False, minus fixed rules | Bass recall, minus fixed rules | High recall, minus fixed rules", main.Select((c, i) =>
        {
            var p = played.Single(x => x.Contender == c);
            var own = Scores(p.ByFault);
            var reference = Scores(played[0].ByFault);
            string Cell(int k) => $"{own[k]:P0} ({Interval(rounds.Select(r => r[i][k]))})";
            string Difference(int k) => i == 0 ? "-" : $"{Points(own[k] - reference[k])} ({Points(Training.Quantile(rounds.Select(r => r[i][k] - r[0][k]), 0.025))} to {Points(Training.Quantile(rounds.Select(r => r[i][k] - r[0][k]), 0.975))})";
            return $"{c.Name} | {Cell(0)} | {Cell(1)} | {Cell(2)} | {Difference(0)} | {Difference(1)} | {Difference(2)}";
        }));

        Line("## At the same false activation rate");
        Line();
        double bassLimit = Rate(Sum(played[0].ByFault[Fault.None], Outcome.BassOn)), highLimit = Rate(Sum(played[0].ByFault[Fault.None], Outcome.HighOn));
        Line($"For analysis only: here the on levels are moved **on these families** until each band has no more false activations than the fixed rules ({bassLimit:P1} bass, {highLimit:P1} highs). A real detector couldn't know these levels. Small overshoots come from setting one band at a time.");
        Line();
        Table("Detector | False: bass | False: highs | Bass recall | High recall", contenders.AsParallel().AsOrdered().Select((c, i) =>
        {
            var matched = i == 0 ? c : Match(pool, mixed, c, bassLimit, highLimit);
            var healthy = PlayAll(pool, mixed, matched, Fault.None);
            var recall = Recall(pool, mixed, matched);
            return $"{c.Name} | {Rate(Sum(healthy, Outcome.BassOn)):P1} | {Rate(Sum(healthy, Outcome.HighOn)):P1} | {recall.Bass:P0} | {recall.High:P0}";
        }).ToArray());

        Line("## Wrong band");
        Line();
        Line("Tracks with the cut on the band that did *not* have the fault, +6 and +9 dB together.");
        Line();
        Table("Detector | Highs cut with a bass fault | Bass cut with a high fault", played.Where(p => main.Contains(p.Contender)).Select(p =>
            $"{p.Contender.Name} | {Show([.. p.ByFault[Fault.Bass6], .. p.ByFault[Fault.Bass9]], Outcome.HighOn)} | {Show([.. p.ByFault[Fault.High6], .. p.ByFault[Fault.High9]], Outcome.BassOn)}"));

        Line("## By kind of listening");
        Line();
        Line("*False* is either band on a device without a fault. *Sessions* counts those with at least one such track. Recall is for +9 dB faults.");
        Line();
        var kinds = Enum.GetValues<Listening>().Where(kind => kind < Listening.OnlyBassHeavy).Select(kind => (kind, sessions: kind == Listening.Mixed ? mixed : Session.Create(kind, pool.Sources, families, SessionCount, TestSeed))).ToArray();
        var byKind = kinds.SelectMany(k => main.Select(c => (k.kind, k.sessions, c))).AsParallel().AsOrdered().Select(x =>
        {
            var healthy = PlayAll(pool, x.sessions, x.c, Fault.None);
            return (x.kind, x.c, False: Rate(Sum(healthy, Outcome.AnyOn)), Row: $"{Words(x.kind)} | {x.c.Name} | {Show(healthy, Outcome.AnyOn)} | {healthy.Count(o => o.Count(Outcome.AnyOn, Session.Settled).On > 0)} of {healthy.Length}"
                + $" | {Show(PlayAll(pool, x.sessions, x.c, Fault.Bass9), Outcome.BassOn)} | {Show(PlayAll(pool, x.sessions, x.c, Fault.High9), Outcome.HighOn)}");
        }).ToArray();
        Table("Listening | Detector | False | Sessions with a false one | Bass +9 found | Highs +9 found", byKind.Select(x => x.Row));

        Line("## Time to detect");
        Line();
        Line($"Mixed listening, fault from the first second. Seconds are for these {Scenario.Seconds} s tracks. The last column is for songs of {SongMinutes} minutes, and only makes sense for detectors that wait for whole tracks.");
        Line();
        Table("Detector | Fault | Ever found | Median | 9 in 10 found within | Median with whole songs", main.SelectMany(c => Fault.All.Skip(1).Select(fault =>
        {
            var times = played.Single(p => p.Contender == c).ByFault[fault].Select(o => (fault.IsBass ? o.FirstBass : o.FirstHigh) ?? double.PositiveInfinity).ToArray();
            string At(double q) => Training.Quantile(times, q) is var s && double.IsInfinity(s) ? "not found" : $"{s:0} s";
            var tracks = Training.Quantile(times, 0.5) / Scenario.Seconds;
            var whole = main.ToList().IndexOf(c) < 3 ? "-" : double.IsInfinity(tracks) ? "not found" : $"{Math.Floor(tracks) * SongMinutes:0} min";
            return $"{c.Name} | {fault.Name} | {times.Count(double.IsFinite)} of {times.Length} | {At(0.5)} | {At(0.9)} | {whole}";
        })));

        Line("## Time to recover");
        Line();
        Line("A +9 dB fault goes away after track 12, or the listener moves to a second device without one. *Tracks to let go* counts the tracks from the change until the cut on that band is off for a whole track, among sessions where it was on at the change.");
        Line();
        Table($"Detector | Change | On at the change | Median tracks to let go | Never let go in {Session.Length - 12} tracks", main.SelectMany(c => new[] { (Fault.Bass9, false), (Fault.High9, false), (Fault.Bass9, true), (Fault.High9, true) }.Select(x =>
        {
            const int change = 12;
            var (fault, moves) = x;
            var on = fault.IsBass ? (Func<Outcome, int, bool>)Outcome.BassOn : Outcome.HighOn;
            var outcomes = mixed.Select(s => Play(pool, s, t => t < change ? fault : Fault.None, c.Start(), moves ? t => t < change ? "A" : "B" : null)).Where(o => on(o, change - 1)).ToArray();
            var waits = outcomes.Select(o => (double)Enumerable.Range(0, Session.Length - change).TakeWhile(i => on(o, change + i)).Count()).ToArray();
            return $"{c.Name} | {fault.Name}, {(moves ? "new device" : "fault gone")} | {outcomes.Length} of {mixed.Length} | {(waits.Length == 0 ? "-" : Training.Quantile(waits, 0.5))} | {waits.Count(w => w >= Session.Length - change)} of {waits.Length}";
        })));

        Line("## The rule for adoption");
        Line();
        Line("Fixed before these families were run: the candidate must have no more false activations than the fixed rules in mixed listening and in every other kind of listening (2 points of tolerance there), no less recall in either band, and at least one recall gain whose interval stays above zero.");
        Line();
        var mine = Scores(played.Single(p => p.Contender == candidate).ByFault);
        var theirs = Scores(played[0].ByFault);
        var at = Array.IndexOf(main, candidate);
        double Lower(int k) => Training.Quantile(rounds.Select(r => r[at][k] - r[0][k]), 0.025);
        var worse = byKind.Where(x => x.c == candidate && x.kind != Listening.Mixed && x.False > byKind.Single(y => y.kind == x.kind && y.c == fixedRules).False + 0.02).Select(x => Words(x.kind)).ToArray();
        (string Text, bool Pass)[] checks =
        [
            ("False activations in mixed listening not worse", mine[0] <= theirs[0]),
            ("False activations in the other kinds not worse" + (worse.Length == 0 ? "" : $" (worse: {string.Join(", ", worse)})"), worse.Length == 0),
            ("Bass recall not worse", mine[1] >= theirs[1]),
            ("High recall not worse", mine[2] >= theirs[2]),
            ("A clear gain in some band", Lower(1) > 0 || Lower(2) > 0),
        ];
        Table($"Check for {candidate.Name} | Result", checks.Select(c => $"{c.Text} | {(c.Pass ? "pass" : "**fail**")}"));
        Line(checks.All(c => c.Pass) ? "**All checks pass.**" : "**No-go.**");
        return report.ToString().Replace(" %", "%");
    }

    // ---- Cost ----

    /// <summary>Prints time and memory. Not part of the report, because it differs from one computer to the next.</summary>
    public static void Cost()
    {
        SpectrumFrame[] frames = [.. Enumerable.Range(0, 8).Select(i => new SpectrumFrame(-20, -8, 0.4 + 0.01 * (i % 3), 0.04))];
        var predictor = new TonePredictor();
        var summary = new TrackSummary(0, 1);
        var window = new TrackWindow(10, trimmed: true);
        double sink = 0;
        Measure("TonePredictor.Predict, per second of sound", 2_000_000, _ => sink += predictor.Predict(frames).BassExcess);
        Measure("ThresholdDetector.Next, per second of sound", 2_000_000, i => sink += Rules.Next(frames).Bass ? 1 : 0);
        Measure("TrackSummary.Add, per second of sound and band", 2_000_000, i => summary.Add(frames[i % 8].BassShare));
        Measure("TrackSummary.Take, per track and band", 200_000, _ =>
        {
            for (var i = 0; i < 10; i++)
                summary.Add(0.4);
            sink += summary.Take() ?? 0;
        });
        Measure("TrackWindow.Add and Combined with 10 tracks, per track", 500_000, i =>
        {
            window.Add(i, new(0.4 + i % 7 * 0.01, 0.04));
            sink += window.Combined?.Bass ?? 0;
        });
        var before = GC.GetAllocatedBytesForCurrentThread();
        var kept = (new TrackSummary(0, 1), new TrackSummary(0, 1), new TrackWindow(10, trimmed: true));
        Console.WriteLine($"Memory for one device: {GC.GetAllocatedBytesForCurrentThread() - before} bytes");
        GC.KeepAlive((kept, sink));
    }

    private static readonly ThresholdDetector Rules = ThresholdDetector.Fixed();

    private static void Measure(string name, int count, Action<int> action)
    {
        for (var i = 0; i < 50_000; i++)
            action(i);
        Thread.Sleep(200); // Lets the compiler finish optimizing in the background.
        var best = double.PositiveInfinity;
        long bytes = 0;
        for (var round = 0; round < 5; round++)
        {
            bytes = GC.GetAllocatedBytesForCurrentThread();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < count; i++)
                action(i);
            best = Math.Min(best, clock.Elapsed.TotalNanoseconds / count);
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        }
        Console.WriteLine($"{name}: {best:0} ns, {(double)bytes / count:0.##} bytes allocated");
    }

    public static string Show(IEnumerable<Outcome> outcomes, Func<Outcome, int, bool> on)
    {
        var count = Sum(outcomes, on);
        return $"{Rate(count):P0} ({count.On} of {count.Of})";
    }

    /// <summary>False activations in either band, bass recall and high recall.</summary>
    public static double[] Scores(Dictionary<Fault, Outcome[]> byFault) =>
    [
        Rate(Sum(byFault[Fault.None], Outcome.AnyOn)),
        Rate(Sum(byFault[Fault.Bass6].Concat(byFault[Fault.Bass9]), Outcome.BassOn)),
        Rate(Sum(byFault[Fault.High6].Concat(byFault[Fault.High9]), Outcome.HighOn)),
    ];

    /// <summary>By round, then by contender: the three scores.</summary>
    public static double[][][] Bootstrap(TrackPool pool, Family[] families, Contender[] contenders) =>
        [.. Enumerable.Range(0, 200).AsParallel().AsOrdered().Select(round =>
        {
            var random = new Rng((ulong)round + 9_000);
            var drawn = families.GroupBy(f => f.Intent).SelectMany(g => g.Select(_ => g.ElementAt(random.Int(0, g.Count())))).ToArray();
            var sessions = Session.Create(Listening.Mixed, pool.Sources, drawn, 60, (ulong)round + 5_000);
            return contenders.Select(c => Scores(Fault.All.ToDictionary(f => f, f => PlayAll(pool, sessions, c, f)))).ToArray();
        })];

    public static string Interval(IEnumerable<double> values)
    {
        var all = values.ToArray();
        return $"{Training.Quantile(all, 0.025):P0} to {Training.Quantile(all, 0.975):P0}";
    }

    public static string Points(double difference) => (100 * difference).ToString("+0;-0;0", CultureInfo.InvariantCulture);

    public static string Words(Listening kind) => kind switch
    {
        Listening.Mixed => "mixed", Listening.OneFamily => "one family", Listening.FamilyChange => "change of family halfway",
        Listening.OneSongRepeated => "one song on repeat", Listening.FourSongsRepeated => "four songs on repeat", Listening.QuietPassages => "quiet passages",
        Listening.SilentGaps => "every third track silent", Listening.MostlyBassHeavy => "70% bass-heavy on purpose", Listening.MostlyBright => "70% bright on purpose",
        Listening.OnlyBassHeavy => "only bass-heavy", _ => "only bright",
    };
}
