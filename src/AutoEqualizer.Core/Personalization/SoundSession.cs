namespace AutoEqualizer.Core.Personalization;

/// <summary>A suggestion that stays on top of whatever preset is playing until it ends. Nothing is saved.</summary>
/// <param name="Phrase">What the user asked for, in their words.</param>
/// <param name="Intensity">From 0 to 1.</param>
public sealed record SoundSession(string Phrase, SoundSuggestion Suggestion, double Intensity)
{
    /// <summary>With no music for this long, the moment is over.</summary>
    public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(30);

    public double[] Apply(IReadOnlyList<double> gains) => Suggestion.Apply(gains, Intensity);
}
