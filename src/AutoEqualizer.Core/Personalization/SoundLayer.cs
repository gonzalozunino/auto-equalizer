namespace AutoEqualizer.Core.Personalization;

public enum SoundLayerKind { Preset, MySound, LowVolume, Song, Adjustment, Session, SongFix }

/// <summary>One of the things that shape the sound, with the gains before and after it. See <see cref="OutputProfiles.Stack"/>.</summary>
public sealed record SoundLayer(SoundLayerKind Kind, IReadOnlyList<double> Before, IReadOnlyList<double> After);

/// <summary>Says in a few words how a change in the bands sounds.</summary>
public static class SoundChange
{
    /// <summary>A part of the sound that changes less than this, in dB, isn't mentioned.</summary>
    private const double Noticeable = 0.4;

    /// <summary>From this many dB on, it's no longer "a little".</summary>
    private const double Clear = 1.25;

    // The words Sound Assistant uses for the same changes.
    private static readonly (int[] Bands, string Up, string Down)[] Parts =
    [
        ([0, 1, 2], "More bass", "Less bass"),
        ([5, 6], "Clearer vocals", "Softer vocals"),
        ([8, 9], "More treble", "Softer highs"),
    ];

    /// <summary>The two biggest changes, from low to high: "More bass · A little more treble".</summary>
    public static string Describe(IReadOnlyList<double> before, IReadOnlyList<double> after)
    {
        var changes = Parts.Select((part, order) => (part, order, Db: part.Bands.Average(b => after[b] - before[b])))
            .Where(c => Math.Abs(c.Db) >= Noticeable)
            .OrderByDescending(c => Math.Abs(c.Db)).Take(2).OrderBy(c => c.order)
            .Select(c =>
            {
                var words = c.Db > 0 ? c.part.Up : c.part.Down;
                return Math.Abs(c.Db) < Clear ? "A little " + words.ToLowerInvariant() : words;
            }).ToArray();
        if (changes.Length > 0) return string.Join(" · ", changes);
        return after.Where((gain, b) => Math.Abs(gain - before[b]) >= Noticeable).Any() ? "Small changes" : "No change";
    }
}
