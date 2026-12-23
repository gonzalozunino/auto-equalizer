using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;

namespace ContinuousLearning;

/// <summary>One saved change as the host stores it: the genre, if any, and ten changes in dB.</summary>
internal sealed record Saved(Genre? Source, double[] Delta);

/// <summary>
/// The learning rule in use when this comparison was made, copied without changes to its arithmetic. It exists only
/// to be compared against, so don't fix it here.
/// </summary>
internal static class ReferenceEstimator
{
    public const int Window = 12;
    private const int MinimumVotes = 3;

    /// <summary>What a save contributes, or null if it is only a volume change or too small.</summary>
    public static Saved? Measure(Genre? source, IReadOnlyList<double> change)
    {
        var delta = change.ToArray();
        if (delta.Max() - delta.Min() < 0.5) return null;
        for (var i = 0; i < delta.Length; i++)
            delta[i] = Math.Abs(delta[i]) < 0.5 ? 0 : Math.Clamp(delta[i], -2, 2);
        return delta.All(x => x == 0) ? null : new Saved(source, delta);
    }

    public static SoundProfile Estimate(SoundProfile original, Genre genre, IReadOnlyList<Saved> history)
    {
        if (history.Count < MinimumVotes) return original;
        var local = history.Where(edit => edit.Source == genre).ToArray();
        var offsets = original.OffsetsDb.ToArray();
        for (var i = 0; i < offsets.Length; i++)
        {
            var votes = local.Count(x => x.Delta[i] != 0) >= MinimumVotes ? local : history;
            var balance = votes.Sum(x => Math.Sign(x.Delta[i]));
            if (Math.Abs(balance) < MinimumVotes) continue;
            var mean = votes.Where(x => x.Delta[i] != 0).Average(x => x.Delta[i]);
            if (Math.Sign(mean) != Math.Sign(balance)) continue;
            var change = Math.Clamp(mean * Math.Min(6, Math.Abs(balance)) / 12, -1, 1);
            double min = -SoundProfile.MaxOffset, max = SoundProfile.MaxOffset;
            if (i > 0)
            {
                min = Math.Max(min, offsets[i - 1] - SoundProfile.MaxNeighborJump);
                max = Math.Min(max, offsets[i - 1] + SoundProfile.MaxNeighborJump);
            }
            if (i + 1 < offsets.Length)
            {
                min = Math.Max(min, offsets[i + 1] - SoundProfile.MaxNeighborJump);
                max = Math.Min(max, offsets[i + 1] + SoundProfile.MaxNeighborJump);
            }
            if (min <= max) offsets[i] = Math.Clamp(offsets[i] + change, min, max);
        }
        return new SoundProfile(original.Version, offsets);
    }
}
