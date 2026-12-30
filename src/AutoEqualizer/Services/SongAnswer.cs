using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Services;

public enum SongAnswerKind
{
    /// <summary>Nothing is playing.</summary>
    NoSong,
    /// <summary>It's a podcast or an audiobook: there's no music to compare.</summary>
    Spoken,
    /// <summary>The user hasn't turned listening on.</summary>
    Off,
    /// <summary>It needs to hear more of the song, or its genre isn't known yet.</summary>
    Early,
    /// <summary>The same, but the music is paused.</summary>
    Paused,
    CantHear,
    Ready,
}

public enum KeepResult
{
    Failed,
    /// <summary>It's in use while the song plays, but it won't be there next time.</summary>
    OnlyNow,
    Remembered,
}

/// <summary>What the app can say to a question about the playing song.</summary>
public sealed record SongAnswer(SongAnswerKind Kind, SongTopic Topic)
{
    /// <summary>The song it's about. Another one may be playing by now.</summary>
    public string Track { get; init; } = "";
    public string Preset { get; init; } = "";

    /// <summary>The genre in the middle of a sentence, or null if it isn't known.</summary>
    public string? Songs { get; init; }

    /// <summary>Seconds of music heard so far.</summary>
    public double Seconds { get; init; }

    public SongReport? Report { get; init; }

    /// <summary>The report starts from the change that is already in use for this song.</summary>
    public bool Kept { get; init; }

    /// <summary>That change will be there the next time the song plays.</summary>
    public bool Remembered { get; init; }

    /// <summary>There's more in the sound than the preset.</summary>
    public bool HasMore { get; init; }

    /// <summary>The bands that play, with everything but the filters.</summary>
    public EqPreset Sound { get; init; } = DefaultPresets.For(Genre.Flat);

    /// <summary>The filters already in use for the other end of the sound.</summary>
    public IReadOnlyList<PeqFilter> Others { get; init; } = [];

    /// <summary>The correction of the headphones, under everything. It isn't part of how the song sounds, so the curve leaves it out.</summary>
    public IReadOnlyList<PeqFilter> Headphones { get; init; } = [];

    /// <summary>The highest pre-amp: without any change for the song.</summary>
    public double Ceiling { get; init; }

    /// <summary>Tells one playback from another.</summary>
    internal object? Playback { get; init; }

    internal ParametricEq Song(IReadOnlyList<PeqFilter> filters) => new([.. filters, .. Others]);

    /// <summary>Everything that plays on top of the bands.</summary>
    internal ParametricEq All(IReadOnlyList<PeqFilter> filters) => new([.. filters, .. Others, .. Headphones]);

    /// <summary>The pre-amp that plays with these filters, in dB. A cut never raises it.</summary>
    internal double Preamp(IReadOnlyList<PeqFilter> filters) => Math.Min(Sound.PreampWith(All(filters)), Ceiling);

    /// <summary>What plays with these filters, as text for Equalizer APO.</summary>
    internal string Copy(IReadOnlyList<PeqFilter> filters)
    {
        var all = All(filters);
        return ApoConfig.RenderCopy(Sound, $"{Track}, {Preset} preset", Math.Max(0, Sound.PreampWith(all) - Ceiling), all);
    }
}
