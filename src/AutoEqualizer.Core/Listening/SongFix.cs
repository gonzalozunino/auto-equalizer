using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core.Listening;

/// <summary>What bothers the user about how a song sounds.</summary>
public enum SongTopic { Boomy, Muddy, Harsh }

public static class SongTopics
{
    /// <summary>Boomy and muddy are next to each other, so a song has a change for one or the other.</summary>
    public static bool IsLow(this SongTopic topic) => topic != SongTopic.Harsh;
}

/// <summary>The filters that answer one question about a song.</summary>
public sealed record SongFixPart(SongTopic Topic, IReadOnlyList<PeqFilter> Filters)
{
    public string Label => Topic switch { SongTopic.Boomy => "Less boom", SongTopic.Muddy => "Less mud", _ => "Less harsh" };

    public bool SameAs(SongFixPart? other) => other is not null && Topic == other.Topic && Filters.SequenceEqual(other.Filters);
}

/// <summary>What Sound Assistant changes in one song, on top of everything else. It only lowers.</summary>
/// <param name="Preset">The preset it was made for. With another one it isn't used.</param>
public sealed record SongFix(string Preset, SongFixPart? Low = null, SongFixPart? High = null)
{
    /// <summary>The most that a filter takes off, in dB.</summary>
    public const double MaxCut = 6;

    /// <summary>In each part.</summary>
    public const int MaxFilters = 2;

    public SongFixPart? For(SongTopic topic) => topic.IsLow() ? Low : High;

    /// <summary>Replaces what was changed for the same end of the sound. Null if nothing is left.</summary>
    public SongFix? With(SongTopic topic, SongFixPart? part)
    {
        var fix = topic.IsLow() ? this with { Low = part } : this with { High = part };
        return fix is { Low: null, High: null } ? null : fix;
    }

    public ParametricEq Filters => new([.. Low?.Filters ?? [], .. High?.Filters ?? []]);

    public string Label => string.Join(" · ", new[] { Low?.Label, High?.Label }.Where(l => l is not null));

    /// <summary>What the filters do to ten bands, for the curves that only draw those.</summary>
    public double[] AtBands(IReadOnlyList<double> gains)
    {
        var filters = Filters;
        return gains.Select((g, i) => Math.Round(g + filters.ResponseDb(EqBands.Frequencies[i]), 1)).ToArray();
    }

    public bool SameAs(SongFix? other) => other is not null && Preset == other.Preset &&
        (Low is null ? other.Low is null : Low.SameAs(other.Low)) && (High is null ? other.High is null : High.SameAs(other.High));
}
