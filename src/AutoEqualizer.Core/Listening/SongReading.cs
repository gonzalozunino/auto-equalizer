namespace AutoEqualizer.Core.Listening;

/// <summary>What a song sounds like so far, compared with typical music. It holds only totals, never audio.</summary>
/// <param name="Bands">Difference from typical music in each equalizer band, in dB.</param>
/// <param name="Zones">The same for each <see cref="SongZone"/>.</param>
/// <param name="PeakOverLoudness">How far the peaks rise over the perceived loudness, in dB. It doesn't depend on the player's volume.</param>
/// <param name="Contrast">Difference between the loud and the quiet parts, in LU, or null until enough of the song has played.</param>
/// <param name="Seconds">How much music was heard, without silences.</param>
public sealed record SongReading(IReadOnlyList<double> Bands, IReadOnlyList<double> Zones, double PeakOverLoudness, double? Contrast, double Seconds)
{
    /// <summary>The frequencies of <see cref="Detail"/>: six per octave, from 25 Hz to 16 kHz.</summary>
    public static IReadOnlyList<double> DetailHz { get; } = [.. Enumerable.Range(0, 57).Select(i => 25 * Math.Pow(2, i / 6.0))];

    /// <summary>
    /// The difference from typical music around each of <see cref="DetailHz"/>, a third of an octave wide, or null if the
    /// reading was saved before it was measured. It tells where in a zone the song has the most.
    /// </summary>
    public IReadOnlyList<double>? Detail { get; init; }

    /// <summary>Where the song stands out most from typical music between two frequencies, in Hz.</summary>
    public double Strongest(double from, double to)
    {
        // Without the detail, the equalizer bands give a rougher answer.
        var (at, db) = Detail is { } detail ? (DetailHz, detail) : (EqBands.Frequencies.Select(hz => (double)hz).ToArray(), Bands);
        var inside = Enumerable.Range(0, at.Count).Where(i => at[i] >= from && at[i] <= to).ToArray();
        return inside.Length == 0 ? Math.Sqrt(from * to) : at[inside.MaxBy(i => db[i])];
    }

    /// <summary>The one or two things that stand out most.</summary>
    public string Headline
    {
        get
        {
            var picked = new List<int>();
            foreach (var i in Enumerable.Range(0, Zones.Count).Where(i => Math.Abs(Zones[i]) >= SongZone.Noticeable).OrderByDescending(i => Math.Abs(Zones[i])))
            {
                // Sub and bass going the same way is one thing to say, not two.
                if (i < 2 && picked.Any(p => p < 2 && Zones[p] > 0 == Zones[i] > 0)) continue;
                picked.Add(i);
                if (picked.Count == 2) break;
            }
            return picked.Count == 0 ? "Balanced"
                : string.Join(" · ", picked.Order().Select(i => Zones[i] > 0 ? SongZone.All[i].More : SongZone.All[i].Less));
        }
    }

    public string PeaksWord => PeakOverLoudness < 9 ? "Dense" : PeakOverLoudness < 14 ? "Moderate" : "Punchy";

    public string? ContrastWord => Contrast switch { null => null, < 5 => "Little", < 10 => "Some", _ => "Big" };
}
