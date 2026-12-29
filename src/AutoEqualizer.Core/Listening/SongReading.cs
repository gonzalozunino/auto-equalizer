namespace AutoEqualizer.Core.Listening;

/// <summary>What a song sounds like so far, compared with typical music. It holds only totals, never audio.</summary>
/// <param name="Bands">Difference from typical music in each equalizer band, in dB.</param>
/// <param name="Zones">The same for each <see cref="SongZone"/>.</param>
/// <param name="PeakOverLoudness">How far the peaks rise over the perceived loudness, in dB. It doesn't depend on the player's volume.</param>
/// <param name="Contrast">Difference between the loud and the quiet parts, in LU, or null until enough of the song has played.</param>
/// <param name="Seconds">How much music was heard, without silences.</param>
public sealed record SongReading(IReadOnlyList<double> Bands, IReadOnlyList<double> Zones, double PeakOverLoudness, double? Contrast, double Seconds)
{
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
