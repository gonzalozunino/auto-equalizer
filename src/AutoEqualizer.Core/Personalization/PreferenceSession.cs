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
    private const int RoundsPerTone = 4;

    /// <summary>Wide overlapping curves. Their slopes keep any mix of tones within the limits of <see cref="SoundProfile"/>.</summary>
    private static readonly double[][] Tones =
    [
        [1, 1, 2 / 3.0, 1 / 3.0, 0, 0, 0, 0, 0, 0],         // Bass
        [0, 0, 0, 0, 1 / 3.0, 2 / 3.0, 1, 2 / 3.0, 1 / 3.0, 0], // Presence
        [0, 0, 0, 0, 0, 0, 0, 1 / 3.0, 2 / 3.0, 1],         // Treble
    ];

    public static int TotalRounds => RoundsPerTone * Tones.Length;

    /// <summary>The strongest taste considered, in dB either way.</summary>
    private const double MaxTaste = 2.5;
    private const double TasteStep = 0.5;

    /// <summary>How strong tastes usually are, in dB: strong ones need more votes to be believed.</summary>
    private const double UsualTaste = 1.5;

    /// <summary>How far each version is from the estimate, in dB. Less would be hard to hear.</summary>
    private const double Step = 1.25;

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
    private PreferencePair? _current;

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

    public bool IsComplete => CompletedRounds == TotalRounds;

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
        _current = null;
        CompletedRounds++;
    }

    /// <summary>The correction learned. Only after the last round.</summary>
    public SoundProfile Finish()
    {
        if (!IsComplete) throw new InvalidOperationException($"Only {CompletedRounds} of {TotalRounds} rounds are done.");
        return new SoundProfile(SoundProfile.CurrentVersion, ToTenths(Mix(Estimate())));
    }

    private PreferencePair Ask()
    {
        var tone = _toneOrder[CompletedRounds];
        var estimate = Estimate();
        var center = Math.Clamp(estimate[tone], Step - MaxTaste, MaxTaste - Step);

        double[] more = [.. estimate], less = [.. estimate];
        more[tone] = center + Step;
        less[tone] = center - Step;
        // Up, down, down, up (or the reverse), so always picking the same side cancels out.
        var moreIsA = _raisedFirst[tone] == (CompletedRounds / Tones.Length is 0 or 3);
        var (a, b) = moreIsA ? (more, less) : (less, more);
        return new PreferencePair(ToPreset(a), ToPreset(b));
    }

    private void Learn(PreferencePair pair, PreferenceVote vote)
    {
        double[] a = AsHeard(pair.A.Gains), b = AsHeard(pair.B.Gains);
        for (var i = 0; i < _heard.Length; i++)
        {
            var closerToA = SquaredDistance(_heard[i], b) - SquaredDistance(_heard[i], a);
            var votesA = SlipChance + (1 - 2 * SlipChance) / (1 + Math.Exp(-closerToA / Fuzziness));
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

    private static EqPreset ToPreset(double[] taste) => new(Genre.Flat, Array.AsReadOnly(ToTenths(Mix(taste))));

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
