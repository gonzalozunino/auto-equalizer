using AutoEqualizer.Core.AdaptiveModel;

/// <summary>A tonal fault of an output device: the same shelf boost on every track played through it.</summary>
internal sealed record Fault(string Name, double BassDb = 0, double HighDb = 0)
{
    public static readonly Fault None = new("none"), Bass6 = new("bass +6 dB", 6), Bass9 = new("bass +9 dB", 9),
        High6 = new("highs +6 dB", 0, 6), High9 = new("highs +9 dB", 0, 9);

    public static readonly Fault[] All = [None, Bass6, Bass9, High6, High9];

    public bool IsBass => BassDb > 0;
    public bool IsHigh => HighDb > 0;
}

/// <summary>The three per-track numbers that the multi-track detectors can combine; null if there was too little sound.</summary>
internal sealed record Estimates(ToneEstimate? Shares, ToneEstimate? Ratios, ToneEstimate? Scores)
{
    public static Estimates Of(SpectrumFrame[] frames)
    {
        TrackSummary bassShare = new(0, 1), highShare = new(0, 1), bassRatio = new(-12, 7), highRatio = new(-12, 7),
            bassScore = new(-15, 8), highScore = new(-35, 10);
        var predictor = new TonePredictor();
        for (var i = 0; i < frames.Length; i++)
        {
            var frame = frames[i];
            if (frame.RmsDb <= ToneWindow.SilenceDb)
                continue;
            bassShare.Add(frame.BassShare);
            highShare.Add(frame.HighShare);
            var mid = Math.Max(1 - frame.BassShare - frame.HighShare, 1e-3);
            bassRatio.Add(Math.Log(Math.Max(frame.BassShare, 1e-6) / mid));
            highRatio.Add(Math.Log(Math.Max(frame.HighShare, 1e-6) / mid));
            var prediction = predictor.Predict(frames.AsSpan(0, i + 1));
            if (prediction == default)
                continue;
            bassScore.Add(LogOdds(prediction.BassExcess));
            highScore.Add(LogOdds(prediction.HighExcess));
        }
        return new(Pair(bassShare, highShare), Pair(bassRatio, highRatio), Pair(bassScore, highScore));
    }

    private static double LogOdds(double p) => Math.Log(p / (1 - p));

    private static ToneEstimate? Pair(TrackSummary bass, TrackSummary high) =>
        bass.Take() is { } b && high.Take() is { } h ? new ToneEstimate(b, h) : null;
}

/// <summary>A song as heard through one device, also with the host's cut on the bass (1), the highs (2) or both (3).</summary>
internal sealed record Track(Source Source, SpectrumFrame[][] ByCut, Estimates[] Estimates);

/// <summary>Every source with every fault, measured once. Sessions are then put together from these.</summary>
internal sealed class TrackPool
{
    public const int PerFamily = 12;

    private static readonly Func<double, double> Always = _ => 0, Quiet = t => t % 10 < 4 ? -45 : 0;
    private static readonly SpectrumFrame[] SilentFrames = [.. Enumerable.Repeat(new SpectrumFrame(-200, -200, 0, 0), Scenario.Seconds)];

    private readonly Dictionary<(Source, Fault, bool Quiet), Track> _tracks;

    /// <param name="splits">Where the sources come from. The seeds are not those of the single-track experiment.</param>
    /// <param name="cache">A folder that keeps the measurements, because making the sound takes minutes. Null for none.</param>
    public TrackPool(bool withQuiet, string? cache, params Split[] splits)
    {
        Sources = [.. splits.SelectMany(split => global::Sources.Of(split, PerFamily, first: 500)).Where(s => s.Family.Intent != Intent.Sparse)];
        var variants = Fault.All.Select(fault => (Fault: fault, Quiet: false))
            .Concat(withQuiet ? [(Fault.None, true), (Fault.Bass9, true), (Fault.High9, true)] : []).ToArray();
        var scenarios = variants.Select(v => new Scenario(v.Fault.Name, v.Fault.BassDb, v.Fault.HighDb) { LevelDb = v.Quiet ? Quiet : Always, HasHost = true }).ToArray();
        _tracks = Sources.AsParallel().SelectMany(source => Measure(source)
            .Select((byCut, i) => (Key: (source, variants[i].Fault, variants[i].Quiet), Track: new Track(source, byCut, [.. byCut.Select(Estimates.Of)]))))
            .ToDictionary(x => x.Key, x => x.Track);

        SpectrumFrame[][][] Measure(Source source)
        {
            var file = cache == null ? null : Path.Combine(cache, $"{source.Seed}-{withQuiet}.bin");
            if (file != null && File.Exists(file))
            {
                using var reader = new BinaryReader(File.OpenRead(file));
                double Read() => reader.ReadDouble();
                return [.. scenarios.Select(_ => Enumerable.Range(0, 4).Select(_ => Enumerable.Range(0, Scenario.Seconds)
                    .Select(_ => new SpectrumFrame(Read(), Read(), Read(), Read())).ToArray()).ToArray())];
            }
            var frames = Stream.Create(source, 48_000, scenarios).Select(s => s.ByCut).ToArray();
            if (file != null)
            {
                using var writer = new BinaryWriter(File.Create(file + ".tmp"));
                foreach (var frame in frames.SelectMany(byCut => byCut).SelectMany(f => f))
                    foreach (var value in (double[])[frame.RmsDb, frame.PeakDb, frame.BassShare, frame.HighShare])
                        writer.Write(value);
                writer.Close();
                File.Move(file + ".tmp", file, true);
            }
            return frames;
        }
    }

    public Source[] Sources { get; }

    public Track this[Source source, Fault fault, bool quiet] => _tracks[(source, fault, quiet)];

    public static Track Silence(Source source) => new(source, [SilentFrames, SilentFrames, SilentFrames, SilentFrames], [.. Enumerable.Repeat(new Estimates(null, null, null), 4)]);
}

internal enum Listening
{
    /// <summary>Songs of every kind: 80% balanced, 10% bass-heavy and 10% bright on purpose.</summary>
    Mixed,
    OneFamily, FamilyChange, OneSongRepeated, FourSongsRepeated, QuietPassages, SilentGaps, MostlyBassHeavy, MostlyBright,
    OnlyBassHeavy, OnlyBright,
}

/// <summary>What someone plays in one sitting. The device's fault is chosen separately, so every fault gets the same songs.</summary>
internal sealed record Session(Listening Kind, Source?[] Songs)
{
    public const int Length = 30;

    /// <summary>
    /// From this track on, even the detectors that wait for 10 tracks have had them, unless songs repeat or are silent.
    /// </summary>
    public const int Settled = 10;

    /// <param name="families">Which families to draw from; one may be there twice, which the bootstrap uses.</param>
    public static Session[] Create(Listening kind, Source[] sources, IReadOnlyList<Family> families, int count, ulong seed)
    {
        var byFamily = sources.ToLookup(s => s.Family);
        Family[] Of(Intent intent) => [.. families.Where(f => f.Intent == intent)];
        Family[] balanced = Of(Intent.Balanced), low = Of(Intent.LowLed), bright = Of(Intent.BrightLed);
        var random = new Rng(seed * 1_000_003 + (ulong)kind);
        T Pick<T>(T[] from) => from[random.Int(0, from.Length)];

        return [.. Enumerable.Range(0, count).Select(_ =>
        {
            // Within a session, the songs of a family only repeat once all of them have been played.
            var decks = new Dictionary<Family, Queue<Source>>();
            Source From(Family[] some)
            {
                var family = Pick(some);
                if (!decks.TryGetValue(family, out var deck) || deck.Count == 0)
                    decks[family] = deck = new(byFamily[family].Select(song => (song, order: random.Next())).OrderBy(x => x.order).Select(x => x.song));
                return deck.Dequeue();
            }
            Source Song(double lowChance, double brightChance)
            {
                var draw = random.Unit();
                return From(draw < lowChance ? low : draw < lowChance + brightChance ? bright : balanced);
            }

            Family[] first = [Pick(balanced)], second = [Pick(balanced)];
            Source[] loop = [Song(0.1, 0.1), Song(0.1, 0.1), Song(0.1, 0.1), Song(0.1, 0.1)];
            return new Session(kind, [.. Enumerable.Range(0, Length).Select(t => kind switch
            {
                Listening.OneFamily => From(first),
                Listening.FamilyChange => From(t < Length / 2 ? first : second),
                Listening.OneSongRepeated => loop[0],
                Listening.FourSongsRepeated => loop[t % 4],
                Listening.SilentGaps => t % 3 == 2 ? null : Song(0.1, 0.1),
                Listening.MostlyBassHeavy => Song(0.7, 0),
                Listening.MostlyBright => Song(0, 0.7),
                Listening.OnlyBassHeavy => Song(1, 0),
                Listening.OnlyBright => Song(0, 1),
                _ => Song(0.1, 0.1),
            })]);
        })];
    }
}
