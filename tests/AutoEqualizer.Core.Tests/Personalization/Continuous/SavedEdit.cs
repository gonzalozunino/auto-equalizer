using AutoEqualizer.Core;

namespace ContinuousLearning;

/// <summary>One saved EQ change: how far each band moved, and the genre being edited, or null if it wasn't a genre's preset.</summary>
internal sealed class SavedEdit
{
    /// <summary>The most one save may count for on a band, in dB. Bigger changes must be capped before they get here.</summary>
    public const double MaxDelta = 2;

    /// <summary>Checks and copies everything, so changing the list later has no effect.</summary>
    /// <exception cref="ArgumentException">The genre is unknown, or there aren't ten changes from -2 to +2 dB.</exception>
    public SavedEdit(Genre? source, IReadOnlyList<double> deltaDb)
    {
        ArgumentNullException.ThrowIfNull(deltaDb);
        if (source is { } genre && !Enum.IsDefined(genre))
            throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown genre.");
        var delta = deltaDb.ToArray();
        if (delta.Length != EqBands.Count)
            throw new ArgumentException($"Expected {EqBands.Count} values, got {delta.Length}.", nameof(deltaDb));
        foreach (var value in delta)
            if (!(value >= -MaxDelta && value <= MaxDelta)) // Written so that NaN fails too.
                throw new ArgumentOutOfRangeException(nameof(deltaDb), value, $"Expected values from {-MaxDelta} to {MaxDelta} dB.");
        Source = source;
        DeltaDb = Array.AsReadOnly(delta);
    }

    public Genre? Source { get; }

    /// <summary>Change in dB per <see cref="EqBands.Frequencies"/>. Zero means the band wasn't moved.</summary>
    public IReadOnlyList<double> DeltaDb { get; }
}
