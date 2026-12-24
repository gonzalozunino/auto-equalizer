namespace AutoEqualizer.Core.Personalization;

public enum PreferenceVote
{
    A,
    B,
    NoDifference,
}

/// <summary>Two versions of the same music to compare, at the same estimated loudness.</summary>
public sealed record PreferencePair(EqPreset A, EqPreset B);

/// <summary>
/// A short listening test: the user hears two versions at a time and picks one, and the answers become a
/// <see cref="SoundProfile"/>. Lives in memory only; to cancel, drop it. Not safe to use from several threads at once.
/// </summary>
/// <remarks>
/// It keeps a table of possible listeners, one per combination of taste in bass, presence and treble. Each vote makes
/// the listeners who would have voted that way more likely, and the average listener is the estimate. The next pair is
/// that estimate with one of the three tones turned up in one version and down in the other. See docs/personalization.md.
/// </remarks>
public sealed class PreferenceSession
{
    // Audition range only. The learned taste still uses the original ±2.5 dB grid.
    private static readonly double[] Steps = [6, 4, 2.5, 1.5];
    private static int RoundsPerTone => Steps.Length;

    // Keep the learned curves stable across versions.
    private static readonly double[][] Tones =
    [
        [1, 1, 2 / 3.0, 1 / 3.0, 0, 0, 0, 0, 0, 0],         // Bass
        [0, 0, 0, 0, 1 / 3.0, 2 / 3.0, 1, 2 / 3.0, 1 / 3.0, 0], // Presence
        [0, 0, 0, 0, 0, 0, 0, 1 / 3.0, 2 / 3.0, 1],         // Treble
    ];

    // Wider probes make 125 Hz and 8 kHz useful on small speakers. Learn scores the
    // actual pair, so these extra cues do not become permanent boosts.
    private static readonly double[][] Probes =
    [
        [0.9, 1, 1, 0.5, 0, 0, 0, 0, 0, 0],
        Tones[1],
        [0, 0, 0, 0, 0, 0, 0, 0.5, 1, 0.85],
    ];

    public static int TotalRounds => RoundsPerTone * Tones.Length;

    /// <summary>The strongest taste considered, in dB either way.</summary>
    private const double MaxTaste = 2.5;
    private const double TasteStep = 0.5;

    /// <summary>How strong tastes usually are, in dB: strong ones need more votes to be believed.</summary>
    private const double UsualTaste = 1.5;

    /// <summary>
    /// How much likelier "no taste in this tone" is at the start than all the other strengths of it together. This is
    /// what keeps a stray vote or a faint taste from becoming a correction: it takes several votes that agree.
    /// </summary>
    private const double NoTasteOdds = 1.5;

    /// <summary>Squared dB, summed over the bands, by which one version must be closer for the vote to become fairly predictable.</summary>
    private const double Fuzziness = 3;

    /// <summary>Chance that a vote on each side is a slip, however clear the difference.</summary>
    private const double SlipChance = 0.05;

    private readonly double[][] _tastes = AllTastes();
    private readonly double[][] _heard;
    private readonly double[] _likelihood;

    private readonly int[] _toneOrder;
    private readonly bool[] _raisedFirst;
    private sealed class ToneProgress
    {
        public double Contrast = Steps[0] * 2;
        public double? Unclear;
        public double Clear = Steps[0] * 2;
        public int Choices, Direction;
        public bool Done;

        public void Update(int direction, int attempts)
        {
            if (direction == 0)
            {
                if (Choices == 0 && attempts >= 2) Done = true;
                Unclear = Contrast;
                Contrast = (Contrast + Clear) / 2;
                return;
            }
            Choices++;
            Direction += direction;
            if (Unclear >= Contrast) Unclear = null;
            Clear = Contrast;
            Contrast = Unclear is double lower
                ? (Contrast + lower) / 2
                : Steps[Math.Min(Choices, Steps.Length - 1)] * 2;
        }
    }

    private readonly ToneProgress[] _progress = Tones.Select(_ => new ToneProgress()).ToArray();
    private int _cursor;
    private int CurrentTone => _toneOrder[_cursor];
    private bool RaisedFirst => _raisedFirst[CurrentTone] == (_cursor / Tones.Length is 0 or 3);
    public int MaximumRounds => CompletedRounds + _toneOrder.Skip(_cursor).Count(t => !_progress[t].Done);
    private double _evidenceDb;
    private PreferencePair? _current;
    public double ContrastDb => IsComplete ? 0 : _progress[CurrentTone].Contrast;

    /// <param name="seed">Decides the order of the questions and which version is A. The same seed and votes give the same result.</param>
    public PreferenceSession(int seed)
    {
        _heard = _tastes.Select(t => AsHeard(Mix(t))).ToArray();
        _likelihood = _tastes.Select(t => t.Select(StartingOdds).Aggregate((a, b) => a * b)).ToArray();

        var random = new Random(seed);
        // Every tone once per block, in a different order each time.
        _toneOrder = Enumerable.Range(0, RoundsPerTone).SelectMany(_ =>
        {
            var block = Enumerable.Range(0, Tones.Length).ToArray();
            random.Shuffle(block);
            return block;
        }).ToArray();
        _raisedFirst = Tones.Select(_ => random.Next(2) == 0).ToArray();
    }

    public int CompletedRounds { get; private set; }

    public string ListeningTip => IsComplete ? string.Empty : CurrentTone switch
    {
        0 => "Listen for the weight of the kick and bass.",
        1 => "Focus on how clearly the melody or voice comes through.",
        _ => "Listen for detail in cymbals and high notes.",
    };

    public bool IsComplete => _cursor == TotalRounds;

    /// <summary>The pair to compare now. Gives the same one until it is voted.</summary>
    public PreferencePair NextPair()
    {
        if (IsComplete) throw new InvalidOperationException("The session is complete.");
        return _current ??= Ask();
    }

    /// <summary>Answers the current pair. Each pair takes one vote.</summary>
    public void Vote(PreferenceVote vote)
    {
        if (!Enum.IsDefined(vote)) throw new ArgumentOutOfRangeException(nameof(vote), vote, "Unknown vote.");
        if (_current is not { } pair) throw new InvalidOperationException("Ask for a pair before voting.");
        Learn(pair, vote);
        var tone = CurrentTone;
        var progress = _progress[tone];
        int direction = vote == PreferenceVote.NoDifference ? 0 : (vote == PreferenceVote.A) == RaisedFirst ? 1 : -1;
        progress.Update(direction, _cursor / Tones.Length + 1);
        // Require agreement across both A/B placements as well as model support.
        if (Math.Abs(progress.Direction) == 3 && DirectionProbability(tone, Math.Sign(progress.Direction)) >= 0.80)
            progress.Done = true;
        _current = null;
        CompletedRounds++;
        do { _cursor++; } while (!IsComplete && _progress[CurrentTone].Done);
    }

    private double DirectionProbability(int tone, int direction)
    {
        double support = 0;
        for (var i = 0; i < _tastes.Length; i++)
            if (_tastes[i][tone] * direction > 0) support += _likelihood[i];
        return support / _likelihood.Sum();
    }

    /// <summary>The correction learned. Only after the last round.</summary>
    public SoundProfile Finish()
    {
        if (!IsComplete) throw new InvalidOperationException($"Only {CompletedRounds} of {TotalRounds} rounds are done.");
        // Avoid inventing a preference when all choices also favored flat.
        var offsets = Mix(Estimate());
        // A weak, inconsistent signal should not move unrelated bands after rounding.
        if (_progress.Sum(t => t.Choices) < 2)
            Array.Clear(offsets);
        // Fade in the result over two config increments of RMS evidence against flat.
        double weight = Math.Min(1, _evidenceDb / 0.2);
        offsets = ToTenths(offsets.Select(x => x * weight).ToArray());
        if (offsets.Sum(Math.Abs) <= 0.1) Array.Clear(offsets);
        return new SoundProfile(SoundProfile.CurrentVersion, offsets);
    }

    private PreferencePair Ask()
    {
        var tone = CurrentTone;
        var step = ContrastDb / 2;
        var estimate = CompletedRounds < Tones.Length ? new double[Tones.Length] : Estimate();
        var center = Mix(estimate);
        var probe = Probes[tone];
        double[] more = new double[EqBands.Count], less = new double[EqBands.Count];
        for (var i = 0; i < center.Length; i++)
        {
            // Move the midpoint, never clip one side of the comparison.
            double delta = probe[i] * step;
            double room = Steps[0] - delta;
            center[i] = Math.Clamp(center[i], -room, room);
            more[i] = center[i] + delta;
            less[i] = center[i] - delta;
        }
        // Limit the slope of the shared center without reducing A/B contrast.
        double factor = 1;
        for (int i = 1; i < center.Length; i++)
        {
            var slope = Math.Abs(center[i] - center[i - 1]);
            if (slope > 0) factor = Math.Min(factor, (4 - Math.Abs(probe[i] - probe[i - 1]) * step) / slope);
        }
        if (factor < 1)
            for (int i = 0; i < center.Length; i++)
            {
                more[i] = center[i] * factor + probe[i] * step;
                less[i] = center[i] * factor - probe[i] * step;
            }
        var moreIsA = RaisedFirst;
        var a = ToPreset(moreIsA ? more : less);
        var b = ToPreset(moreIsA ? less : more);
        return new PreferencePair(a.MatchTo(b), b.MatchTo(a));
    }

    private void Learn(PreferencePair pair, PreferenceVote vote)
    {
        double[] a = AsHeard(pair.A.Gains), b = AsHeard(pair.B.Gains);
        var tone = CurrentTone;
        var flatAdvantage = b.Sum(x => x * x) - a.Sum(x => x * x);
        if (vote != PreferenceVote.NoDifference)
        {
            double difference = Math.Sqrt(a.Average(x => x * x)) - Math.Sqrt(b.Average(x => x * x));
            _evidenceDb = Math.Max(_evidenceDb, vote == PreferenceVote.A ? difference : -difference);
        }
        // An unresolved wide comparison mostly constrains its own tone. A listener
        // who can't hear the highs may still have a strong bass preference.
        bool unresolved = vote == PreferenceVote.NoDifference && _progress[tone].Choices == 0;
        var scale = Fuzziness * ContrastDb / 3.5;
        for (var i = 0; i < _heard.Length; i++)
        {
            var closerToA = SquaredDistance(_heard[i], b) - SquaredDistance(_heard[i], a);
            if (unresolved)
                closerToA = 0.5 * (closerToA - flatAdvantage) + _tastes[i][tone] * ContrastDb;
            var votesA = SlipChance + (1 - 2 * SlipChance) / (1 + Math.Exp(-closerToA / scale));
            _likelihood[i] *= vote switch
            {
                PreferenceVote.A => votesA,
                PreferenceVote.B => 1 - votesA,
                // Half a vote for each: listeners with no clear favorite in this pair become more likely.
                _ => Math.Sqrt(votesA * (1 - votesA)),
            };
        }
    }

    /// <summary>The average taste, giving each possible listener the weight the votes gave them.</summary>
    private double[] Estimate()
    {
        var estimate = new double[Tones.Length];
        for (var i = 0; i < _tastes.Length; i++)
            for (var tone = 0; tone < estimate.Length; tone++)
                estimate[tone] += _tastes[i][tone] * _likelihood[i];
        var total = _likelihood.Sum();
        return estimate.Select(e => e / total).ToArray();
    }

    /// <summary>How likely this strength of one tone is before any vote.</summary>
    private static double StartingOdds(double taste) =>
        taste == 0 ? NoTasteOdds * Levels.Where(level => level != 0).Sum(MildFirst) : MildFirst(taste);

    private static double MildFirst(double taste) => Math.Exp(-taste * taste / (2 * UsualTaste * UsualTaste));

    private static readonly double[] Levels =
        Enumerable.Range(0, (int)(2 * MaxTaste / TasteStep) + 1).Select(i => i * TasteStep - MaxTaste).ToArray();

    private static double[][] AllTastes() =>
        (from bass in Levels from presence in Levels from treble in Levels select new[] { bass, presence, treble }).ToArray();

    private static double[] Mix(double[] taste) =>
        Enumerable.Range(0, EqBands.Count).Select(band => Tones.Select((tone, i) => tone[band] * taste[i]).Sum()).ToArray();

    /// <summary>Tenths of a dB, like the file Equalizer APO reads. Adding 0 turns -0 into 0.</summary>
    private static double[] ToTenths(double[] gains) =>
        gains.Select(g => Math.Round(g, 1, MidpointRounding.AwayFromZero) + 0.0).ToArray();

    private static EqPreset ToPreset(double[] gains) =>
        new(Genre.Flat, Array.AsReadOnly(ToTenths(gains)));

    /// <summary>
    /// The curve with its estimated loudness taken out. Both versions play equally loud, so what the listener compares
    /// is the balance between bands, not how much was added overall.
    /// </summary>
    private static double[] AsHeard(IReadOnlyList<double> gains)
    {
        var loudness = new EqPreset(Genre.Flat, gains).LoudnessChange;
        return gains.Select(g => g - loudness).ToArray();
    }

    private static double SquaredDistance(double[] curve, double[] gains)
    {
        double sum = 0;
        for (var i = 0; i < curve.Length; i++) sum += (curve[i] - gains[i]) * (curve[i] - gains[i]);
        return sum;
    }
}
