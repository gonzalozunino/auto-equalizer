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
    private const double MinStep = 1;
    private const double MaxStep = 1.5;

    /// <summary>Squared dB, summed over the bands, by which one version must be closer for the vote to become fairly predictable.</summary>
    private const double Fuzziness = 8;

    /// <summary>Chance that a vote on each side is a slip, however clear the difference.</summary>
    private const double SlipChance = 0.05;

    private readonly double[][] _tastes = AllTastes();
    private readonly double[][] _curves;
    private readonly double[] _likelihood;

    private readonly int[] _toneOrder;
    private readonly bool[] _raisedFirst;
    private Question? _current;

    /// <param name="seed">Decides the order of the questions and which version is A. The same seed and votes give the same result.</param>
    public PreferenceSession(int seed)
    {
        _curves = _tastes.Select(Mix).ToArray();
        _likelihood = _tastes.Select(t => Math.Exp(-SumOfSquares(t) / (2 * UsualTaste * UsualTaste))).ToArray();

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
        return (_current ??= Ask()).Pair;
    }

    /// <summary>Answers the current pair. Each pair takes one vote.</summary>
    public void Vote(PreferenceVote vote)
    {
        if (!Enum.IsDefined(vote)) throw new ArgumentOutOfRangeException(nameof(vote), vote, "Unknown vote.");
        if (_current is not { } question) throw new InvalidOperationException("Ask for a pair before voting.");
        Learn(question, vote);
        _current = null;
        CompletedRounds++;
    }

    /// <summary>The correction learned. Only after the last round.</summary>
    public SoundProfile Finish()
    {
        if (!IsComplete) throw new InvalidOperationException($"Only {CompletedRounds} of {TotalRounds} rounds are done.");
        return new SoundProfile(SoundProfile.CurrentVersion, ToTenths(Mix(Estimate())));
    }

    private Question Ask()
    {
        var tone = _toneOrder[CompletedRounds];
        var estimate = Estimate();
        // The less the votes agree about this tone, the further apart the two versions stay.
        var doubt = Math.Sqrt(Average(t => Math.Pow(t[tone] - estimate[tone], 2)));
        var step = Math.Clamp(doubt, MinStep, MaxStep);
        var center = Math.Clamp(estimate[tone], step - MaxTaste, MaxTaste - step);

        double[] more = [.. estimate], less = [.. estimate];
        more[tone] = center + step;
        less[tone] = center - step;
        // Up, down, down, up (or the reverse), so always picking the same side cancels out.
        var moreIsA = _raisedFirst[tone] == (CompletedRounds / Tones.Length is 0 or 3);
        var (a, b) = moreIsA ? (more, less) : (less, more);
        return new Question(new PreferencePair(ToPreset(a), ToPreset(b)), Math.Abs(a[tone]) - Math.Abs(b[tone]));
    }

    private void Learn(Question question, PreferenceVote vote)
    {
        // Equally strong versions: a tie says nothing.
        if (vote == PreferenceVote.NoDifference && Math.Abs(question.ExtraStrengthOfA) < 1e-9) return;

        var (a, b) = (question.Pair.A.Gains, question.Pair.B.Gains);
        for (var i = 0; i < _curves.Length; i++)
        {
            var closerToA = SquaredDistance(_curves[i], b) - SquaredDistance(_curves[i], a);
            var votesA = SlipChance + (1 - 2 * SlipChance) / (1 + Math.Exp(-closerToA / Fuzziness));
            _likelihood[i] *= vote switch
            {
                PreferenceVote.A => votesA,
                PreferenceVote.B => 1 - votesA,
                // No audible difference: half a vote for the weaker of the two, so nothing is corrected without a reason.
                _ => Math.Sqrt(question.ExtraStrengthOfA < 0 ? votesA : 1 - votesA),
            };
        }
    }

    /// <summary>The average taste, giving each possible listener the weight the votes gave them.</summary>
    private double[] Estimate() => Tones.Select((_, tone) => Average(t => t[tone])).ToArray();

    private double Average(Func<double[], double> value) =>
        _tastes.Select((t, i) => value(t) * _likelihood[i]).Sum() / _likelihood.Sum();

    private static double[][] AllTastes()
    {
        var steps = (int)(2 * MaxTaste / TasteStep) + 1;
        var levels = Enumerable.Range(0, steps).Select(i => i * TasteStep - MaxTaste).ToArray();
        return (from bass in levels from presence in levels from treble in levels select new[] { bass, presence, treble }).ToArray();
    }

    private static double[] Mix(double[] taste) =>
        Enumerable.Range(0, EqBands.Count).Select(band => Tones.Select((tone, i) => tone[band] * taste[i]).Sum()).ToArray();

    /// <summary>Tenths of a dB, like the file Equalizer APO reads. Adding 0 turns -0 into 0.</summary>
    private static double[] ToTenths(double[] gains) =>
        gains.Select(g => Math.Round(g, 1, MidpointRounding.AwayFromZero) + 0.0).ToArray();

    private static EqPreset ToPreset(double[] taste) => new(Genre.Flat, Array.AsReadOnly(ToTenths(Mix(taste))));

    private static double SumOfSquares(double[] values) => values.Sum(v => v * v);

    private static double SquaredDistance(double[] curve, IReadOnlyList<double> gains)
    {
        double sum = 0;
        for (var i = 0; i < curve.Length; i++) sum += (curve[i] - gains[i]) * (curve[i] - gains[i]);
        return sum;
    }

    /// <summary>A pair, and how much stronger A's setting of the tone in question is than B's (negative if weaker).</summary>
    private sealed record Question(PreferencePair Pair, double ExtraStrengthOfA);
}
