namespace AutoEqualizer.Core;

/// <summary>
/// One vertical scale for every preset card, so their curves can be compared. It only gets smaller, for all of
/// them at once, when some preset wouldn't fit. All values are shares of the card's height.
/// </summary>
public static class CardScale
{
    /// <summary>Where 0 dB sits, from the top. The preset's name goes over the bottom part.</summary>
    public const double Zero = 0.42;

    /// <summary>Height of 1 dB while every preset fits.</summary>
    public const double Normal = 0.052;

    private const double RoomAbove = 0.36;
    private const double RoomBelow = 0.28;

    /// <summary>Height of 1 dB that makes all these presets fit.</summary>
    public static double HeightPerDb(IEnumerable<IReadOnlyList<double>> presets)
    {
        var scale = Normal;
        foreach (var gains in presets)
        {
            var (max, min) = (gains.Max(), gains.Min());
            if (max > 0) scale = Math.Min(scale, RoomAbove / max);
            if (min < 0) scale = Math.Min(scale, RoomBelow / -min);
        }
        return scale;
    }
}
