using System.Globalization;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.Core.Listening;

/// <summary>One line of the answer: who has a part in the sound, and what it does.</summary>
public sealed record SongReason(string Who, string What);

/// <param name="Hz">Where the filter goes.</param>
/// <param name="Cut">What it takes off at full strength, in dB.</param>
/// <param name="Why">What the filter does, in words.</param>
public sealed record SongCut(double Hz, double Cut, double Q, string Why);

/// <summary>
/// The answer to "why does this sound boomy?": where the song itself has more than others of its genre, what the equalizer
/// adds there, and the filters that take it down. It never tells what the speaker does, because it can't hear it.
/// </summary>
public sealed record SongReport
{
    /// <summary>The song has more than usual, so <see cref="Cuts"/> are proposed. Otherwise they are only on offer.</summary>
    public bool Explains { get; private init; }
    public required SongTopic Topic { get; init; }
    public required string Headline { get; init; }
    public required IReadOnlyList<SongReason> Reasons { get; init; }
    public required IReadOnlyList<SongCut> Cuts { get; init; }

    /// <summary>What the change does, in a few words.</summary>
    public string Plan => Topic switch
    {
        SongTopic.Boomy => "Lower the boom, keep the punch",
        SongTopic.Muddy => "Clear the mud, keep the body",
        _ => "Lower the harsh part, keep the detail",
    };

    /// <summary>The part of the graph to point out.</summary>
    public (double From, double To, string Name) Spot => (Cuts[0].Hz / 1.5, Math.Min(Cuts[0].Hz * 1.5, 20000),
        !Explains ? Topic switch { SongTopic.Boomy => "Bass", SongTopic.Muddy => "Low mids", _ => "Highs" }
            : Topic switch { SongTopic.Boomy => "Boom", SongTopic.Muddy => "Mud", _ => "Harsh" });

    /// <summary>How far the follow-ups can move the change, in steps each way.</summary>
    public const int MaxLevel = 2;

    private static readonly double[] Sizes = [0.4, 0.65, 1, 1.35, 1.8];

    /// <summary>The filters at a size and an intensity. Those that would do nothing are left out.</summary>
    /// <param name="level">Steps up or down that the user asked for, within <see cref="MaxLevel"/>.</param>
    /// <param name="intensity">From 0 to 1.</param>
    public IReadOnlyList<(SongCut Cut, PeqFilter Filter)> Filters(int level, double intensity)
    {
        if (Math.Abs(level) > MaxLevel) throw new ArgumentOutOfRangeException(nameof(level));
        if (!(intensity >= 0 && intensity <= 1)) throw new ArgumentOutOfRangeException(nameof(intensity));
        return Cuts.Select(c => (c, new PeqFilter(FilterType.Peak, c.Hz,
            -Math.Round(Math.Min(c.Cut * Sizes[level + MaxLevel], SongFix.MaxCut) * intensity, 1), c.Q))).Where(f => f.Item2.GainDb < 0).ToArray();
    }

    /// <summary>The same answer, starting from filters that are already in use.</summary>
    public SongReport Using(SongFixPart part) =>
        this with { Cuts = [.. part.Filters.Select((f, i) => new SongCut(f.Fc, -f.GainDb, f.Q, i < Cuts.Count ? Cuts[i].Why : Cuts[^1].Why))] };

    /// <summary>What to say when the user moves the change up or down.</summary>
    public static string Moved(SongTopic topic, bool stronger) => (topic, stronger) switch
    {
        (SongTopic.Boomy, true) => "Took a bit more off the bass",
        (SongTopic.Boomy, false) => "Brought some bass back",
        (SongTopic.Muddy, true) => "Took a bit more off the low mids",
        (SongTopic.Muddy, false) => "Brought some body back",
        (_, true) => "Softened it a bit more",
        _ => "Brought some detail back",
    };

    // How each zone is called in the middle of a sentence.
    private static readonly string[] Names = ["deep bass", "bass", "low mids", "mids", "upper mids", "treble"];

    /// <param name="genre">The song's genre, or null if it isn't known. Then it's compared with typical music.</param>
    /// <param name="preset">The name of the preset in use.</param>
    /// <param name="layers">What shapes the sound now, without the change that this answer may already have made.</param>
    public static SongReport Of(SongTopic topic, SongReading reading, Genre? genre, string preset, IReadOnlyList<SoundLayer> layers)
    {
        var ranges = genre is { } known ? GenreRange.For(known) : null;
        var songs = ranges is null ? null : genre!.Value.InSentence();
        double Above(int zone) => Math.Round(reading.Zones[zone], 1) - (ranges?[zone].High ?? SongZone.Noticeable);
        double Below(int zone) => (ranges?[zone].Low ?? -SongZone.Noticeable) - Math.Round(reading.Zones[zone], 1);

        // The first zone is the usual cause. The other one only counts if it stands out more.
        int[] zones = topic switch { SongTopic.Boomy => [1, 0], SongTopic.Muddy => [2], _ => [4, 5] };
        var zone = zones.MaxBy(Above);
        if (Above(zone) < 0.5) zone = zones[0];
        var (above, below) = (Above(zone), Below(zone));
        var heavy = above >= 0.5;
        var name = Names[zone];

        double[] Added(SoundLayer layer) => [.. GenreRange.Bands[zone].Select(b => layer.After[b] - layer.Before[b])];
        var own = layers.Where(l => l.Kind is SoundLayerKind.Preset or SoundLayerKind.Song).Select(Added)
            .Aggregate((a, b) => [.. a.Zip(b, (x, y) => x + y)]);
        var eased = layers.Any(l => l.Kind == SoundLayerKind.Song && Added(l).Min() < 0);
        var session = layers.Where(l => l.Kind == SoundLayerKind.Session).Sum(l => Added(l).Average());

        var (from, to) = zone switch { 0 => (35.0, 60.0), 1 => (60, 200), 2 => (250, 500), 4 => (2000, 6000), _ => (6000, 12000) };
        var main = Round(reading.Strongest(from, to));

        var reasons = new List<SongReason> { new("This song", Song()) };
        reasons.Add(new($"{preset} preset", Describe(own, heavy ? "in the same place" : $"of {name}") + (eased ? " It’s already eased for this song." : "")));
        foreach (var layer in layers)
            if (layer.Kind is SoundLayerKind.MySound or SoundLayerKind.LowVolume or SoundLayerKind.Adjustment or SoundLayerKind.Session && Added(layer).Average() >= 0.5)
                reasons.Add(new(layer.Kind switch
                {
                    SoundLayerKind.MySound => "My Sound",
                    SoundLayerKind.LowVolume => "Low volume",
                    SoundLayerKind.Adjustment => "Your adjustment",
                    _ => "Your session",
                }, Describe(Added(layer), "there too")));
        reasons.Add(new("Your speaker", heavy ? "I can’t hear it. If every song sounds this way, tune it with My Sound."
            : topic == SongTopic.Harsh ? "It could be this. I can’t hear it, but some speakers and headphones push this part."
            : "It could be this. I can’t hear it, but a speaker near a wall or a corner gets boomier."));

        return new SongReport
        {
            Explains = heavy,
            Topic = topic,
            Headline = Title(),
            Reasons = reasons,
            Cuts = Solve(),
        };

        string Title()
        {
            if (heavy)
            {
                var more = own.Average() >= 0.5 ? ", and the preset adds more" : "";
                return zone is 4 or 5 ? $"The song is strong in the {name}{more}" : $"The song is heavy on {name}{more}";
            }
            if (below >= 0.5) return $"This song has less {name} than most {songs ?? "music"}";
            var verb = name.EndsWith('s') && name != "bass" ? "are" : "is";
            return songs is null ? $"The {name} in this song {verb} typical" : $"The {name} in this song {verb} normal for {songs}";
        }

        string Song()
        {
            var subject = zone == 4 ? "From 2 to 6 kHz it’s" : zone == 2 ? "Its low mids are" : $"Its {name} is";
            var usual = songs is null ? "typical music" : $"the usual range for {songs}";
            if (heavy)
            {
                // Without a range, the distance is to typical music itself.
                var db = songs is null ? reading.Zones[zone] : above;
                return $"{subject} {Whole(db)} dB above {usual}, strongest near {Hz(main)}.";
            }
            if (below >= 0.5) return $"{subject} {Whole(songs is null ? -reading.Zones[zone] : below)} dB below {usual}.";
            return songs is null ? $"{subject} close to {usual}." : $"{subject} in {usual}.";
        }

        IReadOnlyList<SongCut> Solve()
        {
            // Half of what the song has over the usual and of what the app adds. What My Sound and the low-volume boost add
            // makes up for the speaker and the ear, so it isn't too much.
            var cut = heavy ? Math.Clamp((above + Math.Max(0, own.Average() + session)) / 2, 1.5, 4) : 2;
            var cuts = new List<SongCut>
            {
                new(main, Math.Round(cut, 1), 1.4, topic switch
                {
                    SongTopic.Boomy => heavy ? "Takes down the boom" : "Takes some bass off",
                    SongTopic.Muddy => "Clears the mud",
                    _ => zone == 5 ? "Eases the sharp “s” sounds" : "Softens the harsh part",
                }),
            };
            // A smaller one beside it, wherever the song has the most there. Not if the song is already thin there.
            var (next, low, high) = zone switch { 0 => (1, 1.8, 3.2), 1 => (2, 1.8, 3.2), 2 => (1, 1 / 3.2, 1 / 1.8), 4 => (5, 1.8, 3.2), _ => (4, 1 / 3.2, 1 / 1.8) };
            var middle = ranges is null ? 0 : (ranges[next].Low + ranges[next].High) / 2;
            if (reading.Zones[next] >= middle)
                cuts.Add(new(Round(reading.Strongest(main * low, Math.Min(main * high, 12000))), Math.Round(cut / 3, 1), 1, zone switch
                {
                    0 => "Eases the bass next to it",
                    1 => "Clears the mud next to it",
                    2 => "Eases the bass next to it",
                    4 => "Eases the sharp “s” sounds",
                    _ => "Softens the harsh part next to it",
                }));
            return cuts;
        }
    }

    private static string Describe(double[] added, string where)
    {
        var (low, high) = (added.Min(), added.Max());
        if (added.Average() is > -0.5 and < 0.5) return where.StartsWith("of ") ? $"Leaves the {where[3..]} as {(where.EndsWith("mids") ? "they are" : "it is")}." : "Adds almost nothing there.";
        if (added.Average() < 0) return $"Takes {Span(-high, -low)} dB off {(where.StartsWith("of ") ? $"the {where[3..]}" : "there")}.";
        return $"Adds {Span(low, high)} dB {where}.";
    }

    private static string Span(double low, double high)
    {
        var (a, b) = (Number(Math.Max(0, low)), Number(high));
        return a == b ? a : a == "0" ? $"up to {b}" : $"{a} to {b}";
    }

    private static string Number(double db) => db.ToString("0.#", CultureInfo.InvariantCulture);

    private static int Whole(double db) => (int)Math.Max(1, Math.Round(db, MidpointRounding.AwayFromZero));

    private static double Round(double hz)
    {
        var step = hz < 100 ? 5 : hz < 1000 ? 10 : 100;
        return Math.Round(hz / step) * step;
    }

    /// <summary>A frequency as people write it: "90 Hz", "3.4 kHz".</summary>
    public static string Hz(double hz) => hz < 1000 ? $"{Number(hz)} Hz" : $"{Number(hz / 1000)} kHz";
}
