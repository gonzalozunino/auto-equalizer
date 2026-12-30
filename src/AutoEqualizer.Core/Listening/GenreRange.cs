namespace AutoEqualizer.Core.Listening;

/// <summary>
/// Where most songs of a genre are in each <see cref="SongZone"/>, and how much of a preset to take back when a song
/// already has more than that. The ranges come from 1,356 free-licensed songs; docs/playback.md tells how.
/// </summary>
public static class GenreRange
{
    /// <summary>How much of a song it takes to compare it. Earlier readings asked for changes that the whole song didn't.</summary>
    public const double SecondsNeeded = 60;

    /// <summary>The most that is taken back from a zone, in dB.</summary>
    public const double MaxCut = 2;

    /// <summary>If no zone gets at least this, in dB, the preset stays as it is.</summary>
    public const double MinCut = 1;

    /// <summary>A zone that would get less than this, in dB, is left alone: nobody would notice it.</summary>
    public const double MinZoneCut = 0.5;

    // Eight of every ten songs are inside, in dB against typical music. Genres with few songs lean on the rest.
    private static readonly Dictionary<Genre, (double Low, double High)[]> Ranges = new()
    {
        [Genre.Rock] = [(-16.5, 1.4), (-4.5, 2.0), (-3.0, 3.8), (-1.4, 5.4), (-1.7, 5.4), (-5.3, 4.9)],
        [Genre.Metal] = [(-14.9, 2.2), (-3.7, 2.7), (-3.8, 3.7), (-2.0, 4.9), (-1.6, 5.3), (-6.6, 5.0)],
        [Genre.Pop] = [(-19.4, 3.8), (-4.4, 3.2), (-2.7, 6.5), (-1.7, 6.1), (-4.6, 3.9), (-6.7, 5.2)],
        [Genre.HipHop] = [(-8.6, 7.5), (-5.1, 2.8), (-4.3, 2.9), (-3.1, 3.4), (-3.5, 2.4), (-3.9, 7.4)],
        [Genre.Electronic] = [(-10.8, 7.9), (-4.9, 3.7), (-5.2, 5.3), (-3.9, 5.3), (-4.9, 3.1), (-7.4, 7.7)],
        [Genre.Jazz] = [(-27.8, 2.1), (-5.0, 4.2), (-2.1, 8.7), (-1.2, 7.9), (-5.8, 5.2), (-15.9, 4.9)],
        [Genre.Classical] = [(-26.5, -0.4), (-6.4, 4.1), (0.2, 12.9), (1.9, 13.6), (-5.4, 4.9), (-21.7, 0.3)],
        [Genre.Acoustic] = [(-28.3, 1.0), (-4.9, 5.7), (-1.1, 8.7), (-1.1, 7.4), (-5.0, 3.1), (-8.2, 3.9)],
        [Genre.Latin] = [(-22.0, 1.8), (-4.4, 2.4), (-3.0, 5.4), (-1.2, 6.7), (-3.0, 4.6), (-6.8, 5.7)],
        [Genre.RnB] = [(-14.2, 5.1), (-3.5, 3.4), (-3.2, 5.2), (-2.7, 5.2), (-4.6, 3.2), (-5.8, 7.2)],
    };

    // The bands of each zone. 500 Hz and 2 kHz are on the edge of two.
    internal static readonly int[][] Bands = [[0], [1, 2], [3, 4], [4, 5, 6], [6, 7], [8, 9]];

    /// <summary>The usual range of each zone, or null if the genre has none.</summary>
    public static IReadOnlyList<(double Low, double High)>? For(Genre genre) => Ranges.GetValueOrDefault(genre);

    /// <summary>
    /// What to take back from a genre's preset for a song, or null if it fits as it is. It only lowers what the preset
    /// raises, never past zero, and never raises anything.
    /// </summary>
    public static PresetEase? Ease(Genre genre, IReadOnlyList<double> gains, IReadOnlyList<double> zones)
    {
        if (For(genre) is not { } ranges) return null;
        var added = Bands.Select(bands => bands.Average(b => gains[b])).ToArray();
        var cuts = ranges.Select((range, i) =>
        {
            // Rounded as in SongMemory, so a remembered song gets the same answer.
            var cut = Math.Round(Math.Min(Math.Min((Math.Round(zones[i], 1) - range.High) / 2, added[i]), MaxCut), 2);
            return cut < MinZoneCut ? 0 : cut;
        }).ToArray();
        if (cuts.Max() < MinCut) return null;
        var change = gains.Select((gain, band) =>
        {
            var cut = Enumerable.Range(0, Bands.Length).Where(z => Bands[z].Contains(band)).Average(z => cuts[z]);
            return gain <= 0 ? 0 : -Math.Round(Math.Min(cut, gain), 1);
        }).ToArray();
        return new PresetEase(change, cuts, added);
    }
}

/// <param name="Change">What changes in each equalizer band, in dB. Never above zero.</param>
/// <param name="Cuts">What is taken back from each <see cref="SongZone"/>, in dB. Zero or more.</param>
/// <param name="Added">What the preset adds to each zone, in dB.</param>
public sealed record PresetEase(IReadOnlyList<double> Change, IReadOnlyList<double> Cuts, IReadOnlyList<double> Added);
