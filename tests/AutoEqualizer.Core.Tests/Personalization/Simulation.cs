using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;

/// <summary>Made-up listeners that answer a whole session. They know nothing about how the engine works.</summary>
internal static class Simulation
{
    public static (List<PreferencePair> Pairs, SoundProfile Profile) Run(int seed, Func<PreferencePair, int, PreferenceVote> voter)
    {
        var session = new PreferenceSession(seed);
        var pairs = new List<PreferencePair>();
        while (!session.IsComplete)
        {
            pairs.Add(session.NextPair());
            session.Vote(voter(pairs[^1], pairs.Count - 1));
        }
        return (pairs, session.Finish());
    }

    /// <summary>Votes for the option with the higher score, or for neither if they are within <paramref name="tie"/>.</summary>
    public static PreferenceVote Prefer(PreferencePair pair, Func<EqPreset, double> score, double tie = 1e-9)
    {
        var difference = score(pair.A) - score(pair.B);
        if (Math.Abs(difference) <= tie) return PreferenceVote.NoDifference;
        return difference > 0 ? PreferenceVote.A : PreferenceVote.B;
    }

    /// <summary>
    /// RMS difference in dB between two curves as heard, that is after each one's volume is evened out: raising
    /// every band alike is not a different tone.
    /// </summary>
    public static double Distance(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        double[] x = Even(a), y = Even(b);
        return Math.Sqrt(x.Zip(y, (p, q) => (p - q) * (p - q)).Average());
    }

    private static double[] Even(IReadOnlyList<double> gains)
    {
        var loudness = EqPreset.Create(Genre.Flat, gains.ToArray()).LoudnessChange;
        return gains.Select(g => g - loudness).ToArray();
    }
}
