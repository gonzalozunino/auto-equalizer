using AutoEqualizer.Core.AdaptiveModel;

/// <summary>
/// What is done to a source. A fault is a shelf boost of a known size, so the right answer comes from here and never
/// from a measured share. Envelopes go from 0 (no fault) to 1 (all of it) over time in seconds.
/// </summary>
internal sealed record Scenario(string Name, double BassDb = 0, double HighDb = 0)
{
    public const int Seconds = 30;

    /// <summary>From this boost up it is a fault; up to <see cref="HarmlessDb"/> it isn't. In between it is ambiguous.</summary>
    public const double FaultDb = 6, HarmlessDb = 2;

    /// <summary>The cut the host makes when it corrects, for the closed-loop test.</summary>
    public const double HostCutDb = -2;

    public Func<double, double> Bass { get; init; } = _ => 1;
    public Func<double, double> High { get; init; } = _ => 1;
    public Func<double, double> LevelDb { get; init; } = _ => 0;

    /// <summary>Raises the peak to this many dB over full scale, then cuts it off at full scale. 0 is off.</summary>
    public double ClipDb { get; init; }

    public bool FlipRight { get; init; }

    /// <summary>Also measures the stream with the host's cuts, so that a correction can be simulated.</summary>
    public bool HasHost { get; init; }

    public bool? HasBassFault(int second) => HasFault(BassDb, Bass, second);
    public bool? HasHighFault(int second) => HasFault(HighDb, High, second);

    /// <summary>True once the fault has lasted 3 seconds, false if there is none or it is that new, null if ambiguous.</summary>
    private static bool? HasFault(double db, Func<double, double> envelope, int second)
    {
        double At(int s) => db * envelope(s + 0.5);
        if (At(second) <= HarmlessDb)
            return false;
        if (At(second) < FaultDb)
            return null;
        return second >= 2 && At(second - 1) >= FaultDb && At(second - 2) >= FaultDb;
    }

    public static Func<double, double> From(double start) => t => t >= start ? 1 : 0;
    public static Func<double, double> Between(double start, double end) => t => t >= start && t < end ? 1 : 0;
    public static Func<double, double> Ramp(double start, double end) => t => Math.Clamp((t - start) / (end - start), 0, 1);
}

/// <summary>
/// The frames of one stream. With <see cref="Scenario.HasHost"/>, <paramref name="ByCut"/> also has them with the bass
/// cut (1), the highs cut (2) and both (3).
/// </summary>
internal sealed record Stream(Source Source, Scenario Scenario, int Rate, SpectrumFrame[][] ByCut, ExtraMeasures[] Extras)
{
    public SpectrumFrame[] Frames => ByCut[0];

    public static Stream[] Create(Source source, int rate, IEnumerable<Scenario> scenarios)
    {
        var dry = source.Render(rate, Scenario.Seconds);
        return [.. scenarios.Select(scenario => Create(source, dry, rate, scenario))];
    }

    private static Stream Create(Source source, float[] dry, int rate, Scenario scenario)
    {
        const int channels = 2;
        var corners = source.FaultCorners();
        var filters = new Biquad[channels, 4];
        for (var c = 0; c < channels; c++)
        {
            filters[c, 0] = Biquad.LowShelf(rate, corners.Bass, scenario.BassDb);
            filters[c, 1] = Biquad.HighShelf(rate, corners.High, scenario.HighDb);
            filters[c, 2] = Biquad.LowShelf(rate, 160, Scenario.HostCutDb);
            filters[c, 3] = Biquad.HighShelf(rate, 3500, Scenario.HostCutDb);
        }
        var highCuts = new Biquad[channels];
        for (var c = 0; c < channels; c++)
            highCuts[c] = filters[c, 3];

        var drive = scenario.ClipDb == 0 ? 1 : Math.Pow(10, scenario.ClipDb / 20) / dry.Max(Math.Abs);
        var variants = scenario.HasHost ? 4 : 1;
        var meters = Enumerable.Range(0, variants).Select(_ => new FrameMeter(rate, channels)).ToArray();
        var frames = Enumerable.Range(0, variants).Select(_ => new SpectrumFrame[Scenario.Seconds]).ToArray();
        var extras = new ExtraMeasures[Scenario.Seconds];
        const int block = 64; // The envelopes move once per block.
        for (var second = 0; second < Scenario.Seconds; second++)
        {
            double bass = 0, high = 0, level = 0;
            for (var i = 0; i < rate; i++)
            {
                if (i % block == 0)
                {
                    var time = second + (double)i / rate;
                    (bass, high, level) = (scenario.Bass(time), scenario.High(time), Math.Pow(10, scenario.LevelDb(time) / 20));
                }
                for (var c = 0; c < channels; c++)
                {
                    double x = dry[(second * rate + i) * channels + c];
                    if (scenario.BassDb != 0)
                        x += bass * (filters[c, 0].Run(x) - x);
                    if (scenario.HighDb != 0)
                        x += high * (filters[c, 1].Run(x) - x);
                    x *= level * drive;
                    if (drive != 1)
                        x = Math.Clamp(x, -1, 1);
                    if (scenario.FlipRight && c == 1)
                        x = -x;
                    meters[0].Add(c, x);
                    if (variants == 1)
                        continue;
                    var lessBass = filters[c, 2].Run(x);
                    meters[1].Add(c, lessBass);
                    meters[2].Add(c, filters[c, 3].Run(x));
                    meters[3].Add(c, highCuts[c].Run(lessBass));
                }
            }
            for (var m = 0; m < variants; m++)
            {
                var (frame, extra) = meters[m].Take();
                frames[m][second] = frame;
                if (m == 0)
                    extras[second] = extra;
            }
        }
        return new Stream(source, scenario, rate, frames, extras);
    }

    /// <summary>All sources in parallel; the order of the result doesn't depend on timing.</summary>
    public static Stream[] CreateAll(Source[] sources, Func<int, int[]> rates, IReadOnlyList<Scenario> balanced, IReadOnlyList<Scenario> others) =>
        [.. sources.SelectMany((source, i) => rates(i).Select(rate => (source, rate))).AsParallel().AsOrdered()
            .SelectMany(job => Create(job.source, job.rate, job.source.Family.Intent == Intent.Balanced ? balanced : others))];
}
