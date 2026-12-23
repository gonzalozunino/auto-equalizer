using System.Text;
using AutoEqualizer.Core.AdaptiveModel;

/// <summary>Runs the detectors over the same streams and writes the report.</summary>
internal static class Evaluation
{
    private const int MainRate = 48_000;

    private static readonly (string Name, Func<IDetector> Create)[] Detectors =
        [("Fixed thresholds", ThresholdDetector.Fixed), ("Re-tuned thresholds", ThresholdDetector.Retuned),
            ("Model", () => new ModelDetector())];

    private static readonly double[] Strengths = [2, 4, 6, 9, 12];

    private static readonly Scenario Clean = new("clean") { HasHost = true };

    private static readonly Scenario[] BassFaults = [new("bass +6", 6) { HasHost = true }, new("bass +9", 9) { HasHost = true }, new("bass +12", 12)];
    private static readonly Scenario[] HighFaults = [new("high +6", 0, 6) { HasHost = true }, new("high +9", 0, 9) { HasHost = true }, new("high +12", 0, 12)];

    // Nothing here should turn anything on: no fault, or one that is over before it has lasted 3 seconds.
    private static readonly Scenario[] Harmless =
    [
        new("2 dB more bass", 2), new("2 dB more highs", 0, 2), new("2 dB less bass", -2), new("2 dB less highs", 0, -2),
        new("18 dB quieter") { LevelDb = _ => -18 },
        new("12 dB level jump") { LevelDb = t => t < 15 ? -12 : 0 },
        new("quiet passages") { LevelDb = t => t % 10 < 4 ? -45 : 0 },
        new("right channel inverted") { FlipRight = true },
        new("clipped by 6 dB") { ClipDb = 6 }, new("clipped by 12 dB") { ClipDb = 12 },
        new("1 s bass spike, +15 dB", 15) { Bass = Scenario.Between(14, 15) }, new("2 s bass spike, +15 dB", 15) { Bass = Scenario.Between(14, 16) },
        new("1 s high spike, +15 dB", 0, 15) { High = Scenario.Between(14, 15) }, new("2 s high spike, +15 dB", 0, 15) { High = Scenario.Between(14, 16) },
        new("bass and highs +15 dB in turns", 15, 15) { Bass = t => (int)t % 2, High = t => 1 - (int)t % 2 },
    ];

    private static readonly Scenario BassOnset = new("bass onset", 9) { Bass = Scenario.From(12) };
    private static readonly Scenario HighOnset = new("high onset", 0, 9) { High = Scenario.From(12) };
    private static readonly Scenario BassRamp = new("bass ramp", 9) { Bass = Scenario.Ramp(6, 21) };
    private static readonly Scenario HighRamp = new("high ramp", 0, 9) { High = Scenario.Ramp(6, 21) };

    private sealed record Trace(Stream Stream, Decision[] Steps)
    {
        public bool Bass => Steps.Any(d => d.Bass);
        public bool High => Steps.Any(d => d.High);
        public Intent Intent => Stream.Source.Family.Intent;
        public string Scenario => Stream.Scenario.Name;
    }

    public static string Run(Split split, int perFamily)
    {
        var sources = Sources.Of(split, perFamily);
        Scenario[] ambiguous = [new("bass +4", 4), new("high +4", 0, 4)];
        Scenario[] balanced = [Clean, .. BassFaults, .. HighFaults, .. ambiguous, .. Harmless, BassOnset, HighOnset, BassRamp, HighRamp];
        Scenario[] others = [Clean, new("18 dB quieter") { LevelDb = _ => -18 }];
        var streams = Stream.CreateAll(sources, _ => [MainRate], balanced, others);
        Scenario[] core = [new("clean"), BassFaults[1] with { HasHost = false }, HighFaults[1] with { HasHost = false }];
        var otherRates = Stream.CreateAll([.. sources.Where(s => s.Family.Intent == Intent.Balanced)], _ => [44_100, 96_000], core, core);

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
        void PerDetector(string head, Func<Trace[], IEnumerable<string>> rows)
        {
            Table($"Detector | {head}", Detectors.SelectMany(d => rows(Follow(streams, d.Create)).Select(row => $"{d.Name} | {row}")));
        }

        Line($"# Adaptive EQ model: {split.ToString().ToLowerInvariant()} results");
        Line();
        Line($"Written by `tools/adaptive-model` (`evaluate`). {sources.Length} synthetic sources, {perFamily} per family, " +
            $"{Scenario.Seconds} s each, {MainRate} Hz unless noted. Every count is a number of streams, and a stream counts as " +
            "activated if the detector was on in at least one second. Synthetic sound only: nothing here shows an audible improvement.");
        Line();

        Line("## Balanced sources");
        Line();
        Line("A false activation is any bass or high activation on an unchanged source. Recall counts +6, +9 and +12 dB " +
            "faults. Precision sets those against the unchanged sources and the faults of the other band.");
        Line();
        PerDetector("False activations | Bass precision | Bass recall | High precision | High recall", traces =>
        {
            var set = traces.Where(t => t.Intent == Intent.Balanced).ToArray();
            var clean = set.Where(t => t.Scenario == "clean").ToArray();
            var bass = set.Where(t => BassFaults.Contains(t.Stream.Scenario)).ToArray();
            var high = set.Where(t => HighFaults.Contains(t.Stream.Scenario)).ToArray();
            return [$"{Of(clean, t => t.Bass || t.High)} | {Precision(bass, [.. clean, .. high], t => t.Bass)} | {Of(bass, t => t.Bass)}"
                + $" | {Precision(high, [.. clean, .. bass], t => t.High)} | {Of(high, t => t.High)}"];
        });

        Line("## By strength");
        Line();
        Line("Activations of the band that was raised. +2 dB counts as harmless and +4 dB as ambiguous.");
        Line();
        PerDetector("Band | " + string.Join(" | ", Strengths.Select(s => $"+{s} dB")), traces => new[] { "bass", "high" }.Select(band =>
            $"{band} | " + string.Join(" | ", Strengths.Select(s => Of(
                traces.Where(t => t.Intent == Intent.Balanced && t.Scenario == (s == 2 ? $"2 dB more {(band == "bass" ? "bass" : "highs")}" : $"{band} +{s}")),
                t => band == "bass" ? t.Bass : t.High)))));

        Line("## By family");
        Line();
        Line("Faults are +9 dB. Families that aren't balanced are only played unchanged, so every activation there is false.");
        Line();
        PerDetector("Family | Kind | Unchanged: bass on | Unchanged: highs on | Bass fault found | High fault found", traces =>
            traces.GroupBy(t => t.Stream.Source.Family).Select(family =>
            {
                string In(string scenario, Func<Trace, bool> on) => Of(family.Where(t => t.Scenario == scenario), on);
                return $"{family.Key.Name} | {Kind(family.Key.Intent)} | {In("clean", t => t.Bass)} | {In("clean", t => t.High)}"
                    + $" | {In("bass +9", t => t.Bass)} | {In("high +9", t => t.High)}";
            }));

        Line("## Hard cases without a fault");
        Line();
        Line("Balanced sources. *New* leaves out the sources that already activated unchanged. The last columns are the share of seconds in which the model abstained or gave scores without confidence.");
        Line();
        var both = Detectors.Select(d => Follow(streams, d.Create).Where(t => t.Intent == Intent.Balanced).ToArray()).ToArray();
        var already = both.Select(traces => traces.Where(t => t.Scenario == "clean" && (t.Bass || t.High)).Select(t => t.Stream.Source).ToHashSet()).ToArray();
        Table("Case | " + string.Join(" | ", Detectors.Select(d => $"{d.Name} | New")) + " | Model abstains | Model undecided", Harmless.Prepend(Clean).Select(scenario =>
            $"{scenario.Name} | " + string.Join(" | ", both.Select((traces, i) =>
            {
                var set = traces.Where(t => t.Stream.Scenario == scenario).ToArray();
                return $"{Of(set, t => t.Bass || t.High)} | {set.Count(t => (t.Bass || t.High) && !already[i].Contains(t.Stream.Source))}";
            })) + $" | {Doubts(both[^1].Where(t => t.Stream.Scenario == scenario))}"));

        Line("## Abstentions with a fault or an ambiguous change");
        Line();
        Table("Case | Model abstains | Model undecided", BassFaults.Concat(HighFaults).Concat(ambiguous).Select(scenario =>
            $"{scenario.Name} dB | {Doubts(both[^1].Where(t => t.Stream.Scenario == scenario))}"));

        Line("## Time to detection");
        Line();
        Line("Seconds from the start of a +9 dB fault, among the sources that were off until then. *Slow* rises from 0 to +9 dB over 15 s; its time counts from the start of the rise.");
        Line();
        PerDetector("Fault | Found | Median | Slowest", traces => new[] { (BassOnset, 12), (HighOnset, 12), (BassRamp, 6), (HighRamp, 6) }.Select(pair =>
        {
            var (scenario, start) = pair;
            var isBass = scenario.BassDb > 0;
            bool On(Decision d) => isBass ? d.Bass : d.High;
            var set = traces.Where(t => t.Stream.Scenario == scenario && !t.Steps.Take(start).Any(On)).ToArray();
            var times = set.Where(t => t.Steps.Any(On)).Select(t => (double)(Array.FindIndex(t.Steps, On) + 1 - start)).ToArray();
            var name = (isBass ? "bass" : "high") + (start == 6 ? ", slow" : "");
            return $"{name} | {times.Length} of {set.Length} | {(times.Length == 0 ? "-" : Training.Quantile(times, 0.5))} | {(times.Length == 0 ? "-" : times.Max())}";
        }));

        Line("## Sample rate");
        Line();
        Line("Balanced sources with the same notes and levels at each rate. Shares are the median over all seconds of the unchanged streams.");
        Line();
        Table("Rate | Bass share | High share | Detector | False activations | Bass +9 dB found | High +9 dB found", new[] { 44_100, MainRate, 96_000 }.SelectMany(rate =>
        {
            var set = (rate == MainRate ? streams : otherRates).Where(s => s.Rate == rate && s.Source.Family.Intent == Intent.Balanced).ToArray();
            var frames = set.Where(s => s.Scenario.Name == "clean").SelectMany(s => s.Frames).Where(f => f.RmsDb > ToneWindow.SilenceDb).ToArray();
            var shares = $"{rate} | {Training.Quantile(frames.Select(f => f.BassShare), 0.5):0.000} | {Training.Quantile(frames.Select(f => f.HighShare), 0.5):0.000}";
            return Detectors.Select(d =>
            {
                var traces = Follow(set, d.Create);
                string In(string scenario, Func<Trace, bool> on) => Of(traces.Where(t => t.Scenario == scenario), on);
                return $"{shares} | {d.Name} | {In("clean", t => t.Bass || t.High)} | {In("bass +9", t => t.Bass)} | {In("high +9", t => t.High)}";
            });
        }));

        Line("## After a correction");
        Line();
        Line($"The host cuts {-Scenario.HostCutDb} dB while the detector is on, and the detector hears the result. One round trip is on, off and on again. " +
            "*Activated* and *still on* (at the end of the stream) look at the band that was raised, or at either band for the unchanged sources. Switches count both bands.");
        Line();
        Table("Detector | Case | Streams that activated | Still on | Streams with a round trip | Most switches in one stream", Detectors.SelectMany(d =>
            new[] { Clean, BassFaults[0], BassFaults[1], HighFaults[0], HighFaults[1] }.Select(scenario =>
            {
                var loops = streams.Where(s => s.Scenario == scenario && s.Source.Family.Intent == Intent.Balanced).Select(s => Loop(s, d.Create())).ToArray();
                return $"{d.Name} | {scenario.Name} | {Of(loops, l => l.Activated)} | {loops.Count(l => l.StillOn)} | {loops.Count(l => l.Switches >= 3)} | {loops.Max(l => l.Switches)}";
            })));

        Line("## Confidence");
        Line();
        Line("Seconds with a score of 0.5 or more on balanced sources, split by confidence, and how many of them had a fault of that kind (6 dB or more for 3 s).");
        Line();
        Table("Confidence | Seconds | Correct", new[] { (0.0, 0.1), (0.1, 0.25), (0.25, 0.5), (0.5, 1.01) }.Select(bin =>
        {
            var predictor = new TonePredictor();
            int seconds = 0, correct = 0;
            foreach (var stream in streams.Where(s => s.Source.Family.Intent == Intent.Balanced))
                for (var i = 0; i < stream.Frames.Length; i++)
                {
                    var p = predictor.Predict(stream.Frames.AsSpan(0, i + 1));
                    if (Math.Max(p.BassExcess, p.HighExcess) < ToneModel.Yes || p.Confidence < bin.Item1 || p.Confidence >= bin.Item2)
                        continue;
                    var truth = p.BassExcess >= p.HighExcess ? stream.Scenario.HasBassFault(i) : stream.Scenario.HasHighFault(i);
                    if (truth == null)
                        continue;
                    seconds++;
                    correct += truth == true ? 1 : 0;
                }
            return $"{bin.Item1} to {Math.Min(1, bin.Item2)} | {seconds} | {(seconds == 0 ? "-" : $"{100.0 * correct / seconds:0}%")}";
        }));
        return report.ToString().TrimEnd('\n') + "\n";
    }

    private static Trace[] Follow(IEnumerable<Stream> streams, Func<IDetector> create) => [.. streams.Select(stream =>
    {
        var detector = create();
        return new Trace(stream, [.. stream.Frames.Select((_, i) => detector.Next(stream.Frames.AsSpan(0, i + 1)))]);
    })];

    /// <summary>Feeds the detector the version of each second that the host's correction so far would have made.</summary>
    private static (int Switches, bool Activated, bool StillOn) Loop(Stream stream, IDetector detector)
    {
        var heard = new SpectrumFrame[stream.Frames.Length];
        var now = default(Decision);
        var switches = 0;
        var activated = false;
        bool IsOn(Decision d) => (d.Bass && stream.Scenario.HighDb == 0) || (d.High && stream.Scenario.BassDb == 0);
        for (var i = 0; i < heard.Length; i++)
        {
            heard[i] = stream.ByCut[(now.Bass ? 1 : 0) + (now.High ? 2 : 0)][i];
            var next = detector.Next(heard.AsSpan(0, i + 1));
            switches += (next.Bass != now.Bass ? 1 : 0) + (next.High != now.High ? 1 : 0);
            now = next;
            activated |= IsOn(now);
        }
        return (switches, activated, IsOn(now));
    }

    private static string Kind(Intent intent) => intent switch
    {
        Intent.LowLed => "bass-heavy on purpose", Intent.BrightLed => "bright on purpose", Intent.Sparse => "bare tones", _ => "balanced",
    };

    private static string Of<T>(IEnumerable<T> items, Func<T, bool> test)
    {
        var all = items.ToArray();
        return all.Length == 0 ? "-" : $"{all.Count(test)} of {all.Length}";
    }

    private static string Precision(Trace[] faults, Trace[] rest, Func<Trace, bool> on)
    {
        int right = faults.Count(on), wrong = rest.Count(on);
        return right + wrong == 0 ? "-" : $"{100.0 * right / (right + wrong):0}% ({right} right, {wrong} wrong)";
    }

    private static string Doubts(IEnumerable<Trace> traces)
    {
        var steps = traces.SelectMany(t => t.Steps).ToArray();
        return $"{100.0 * steps.Count(d => d.Abstained) / steps.Length:0}% | {100.0 * steps.Count(d => d.Undecided) / steps.Length:0}%";
    }
}
