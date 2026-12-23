using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;

namespace ContinuousLearning;

/// <summary>
/// Adds what saved edits say about a listener's taste to their calibration. This experiment did not meet
/// its adoption rule, so it lives with the tests. The results are in docs/sound-dna-learning.md.
/// </summary>
internal static class ContinuousEstimator
{
    /// <summary>Only the most recent edits count.</summary>
    public const int Window = 12;

    /// <summary>The most a band may move from the calibration, in dB.</summary>
    public const double MaxShift = 1;

    private const int MinVotes = 3;

    /// <summary>The same edit saved over and over is one decision, or a slip, more often than many.</summary>
    private const int MaxCopies = 2;

    /// <summary>This many votes in a row for the same direction mean the taste has changed, so older ones are dropped.</summary>
    private const int NewTaste = 4;

    /// <summary>The calibration adjusted for one genre. Neither the calibration nor the history changes.</summary>
    /// <param name="history">Oldest first.</param>
    /// <exception cref="ArgumentException">The genre is unknown or an edit is missing.</exception>
    public static SoundProfile Estimate(SoundProfile calibration, Genre genre, IReadOnlyList<SavedEdit> history)
    {
        ArgumentNullException.ThrowIfNull(calibration);
        ArgumentNullException.ThrowIfNull(history);
        if (!Enum.IsDefined(genre)) throw new ArgumentOutOfRangeException(nameof(genre), genre, "Unknown genre.");
        if (history.Any(edit => edit is null)) throw new ArgumentException("An edit is missing.", nameof(history));

        var edits = WithoutCopies(history.TakeLast(Window));
        var shifts = Enumerable.Range(0, EqBands.Count).Select(band => Shift(edits, genre, band)).ToArray();
        return shifts.All(shift => shift == 0) ? calibration : Add(calibration, shifts);
    }

    private static List<SavedEdit> WithoutCopies(IEnumerable<SavedEdit> history)
    {
        var kept = new List<SavedEdit>();
        var copies = 0;
        foreach (var edit in history)
        {
            var same = kept.Count > 0 && kept[^1].Source == edit.Source && kept[^1].DeltaDb.SequenceEqual(edit.DeltaDb);
            copies = same ? copies + 1 : 1;
            if (copies <= MaxCopies) kept.Add(edit);
        }
        return kept;
    }

    private static double Shift(List<SavedEdit> edits, Genre genre, int band)
    {
        var all = edits.Where(edit => edit.DeltaDb[band] != 0).Select(edit => (edit.Source, Delta: edit.DeltaDb[band])).ToList();
        var own = all.Where(vote => vote.Source == genre).ToList();
        var isOwn = own.Count >= MinVotes;
        var votes = isOwn ? own : all;

        if (votes.Count == 0) return 0;
        var recent = votes.AsEnumerable().Reverse().TakeWhile(vote => Math.Sign(vote.Delta) == Math.Sign(votes[^1].Delta)).Count();
        if (recent >= NewTaste) votes = votes.TakeLast(recent).ToList();

        var balance = votes.Sum(vote => Math.Sign(vote.Delta));
        if (Math.Abs(balance) < MinVotes) return 0;
        if (!isOwn && !HoldsWithoutStrongestGenre(votes, Math.Sign(balance))) return 0;

        var mean = votes.Average(vote => vote.Delta);
        if (Math.Sign(mean) != Math.Sign(balance)) return 0;
        return Math.Clamp(mean * Math.Min(6, Math.Abs(balance)) / 12, -MaxShift, MaxShift);
    }

    /// <summary>
    /// One genre alone says nothing about the others, however often it was edited. The rest must lean the same way.
    /// Custom presets have no genre and count together as one more.
    /// </summary>
    private static bool HoldsWithoutStrongestGenre(List<(Genre? Source, double Delta)> votes, int direction)
    {
        var support = votes.GroupBy(vote => vote.Source)
            .Select(genre => genre.Sum(vote => Math.Sign(vote.Delta)) * direction).ToList();
        return support.Sum() - support.Max() > 0;
    }

    /// <summary>
    /// Moves every band as close to its goal as the profile's limits allow. A band can be held back by a neighbor that
    /// hasn't moved yet, so it goes over them until nothing changes.
    /// </summary>
    private static SoundProfile Add(SoundProfile calibration, double[] shifts)
    {
        var offsets = calibration.OffsetsDb.ToArray();
        var goals = offsets.Zip(shifts, (offset, shift) => offset + shift).ToArray();
        for (var pass = 0; pass < offsets.Length; pass++)
            for (var i = 0; i < offsets.Length; i++)
            {
                double min = -SoundProfile.MaxOffset, max = SoundProfile.MaxOffset;
                foreach (var neighbor in new[] { i - 1, i + 1 })
                    if (neighbor >= 0 && neighbor < offsets.Length)
                    {
                        min = Math.Max(min, offsets[neighbor] - SoundProfile.MaxNeighborJump);
                        max = Math.Min(max, offsets[neighbor] + SoundProfile.MaxNeighborJump);
                    }
                // Calibrations may exceed the neighbor limit by a rounding error, which can cross these.
                if (min <= max) offsets[i] = Math.Clamp(goals[i], min, max);
            }
        return new SoundProfile(calibration.Version, offsets);
    }
}
