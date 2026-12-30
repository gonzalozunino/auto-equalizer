using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Services;

/// <summary>Answers what the user asks Sound Assistant about the playing song, and keeps the change for that song only.</summary>
public sealed partial class AutoEqController
{
    /// <summary>
    /// What was changed for the playing song, by the preset it was made for. Null if the user took it back. Before: it comes
    /// from the memory, not from this playback.
    /// </summary>
    private readonly Dictionary<string, (SongFix? Fix, bool Before)> _fixes = [];

    private string PresetId => _state.ActiveCustom is { } custom ? $"custom:{custom.Name}" : _state.Genre.ToString();

    private SongFix? CurrentFix =>
        _state.ListenToSongs && _currentKey is not null && _genreKnown && !_state.SpokenMode ? _fixes.GetValueOrDefault(PresetId).Fix : null;

    /// <summary>Not while editing: the editor plays only what it shows.</summary>
    private SongFix? FixInUse => _state.PreviewGains is null ? _state.Fix : null;

    public SongAnswer Ask(SongTopic topic)
    {
        var answer = new SongAnswer(SongAnswerKind.NoSong, topic)
        {
            Track = _state.TrackTitle,
            Preset = _state.GenreName,
            Seconds = _liveSeconds,
            Playback = _song,
        };
        if (_currentKey is null) return answer;
        if (_state.SpokenMode) return answer with { Kind = SongAnswerKind.Spoken };
        if (!_state.ListenToSongs) return answer with { Kind = SongAnswerKind.Off };
        Genre? genre = _state.DetectedGenre is { } found && GenreRange.For(found) is not null ? found : null;
        if (_genreKnown) answer = answer with { Songs = genre?.InSentence() };
        if (_judged is null || !_genreKnown)
            return answer with
            {
                Kind = _judged is not null ? SongAnswerKind.Early
                    : _state.Ear.Status is EarStatus.CantHear or EarStatus.Interrupted ? SongAnswerKind.CantHear
                    : _state.IsPlaying ? SongAnswerKind.Early : SongAnswerKind.Paused,
            };

        var layers = ActiveLayers();
        var report = SongReport.Of(topic, _judged, genre, _state.GenreName, layers);
        var kept = CurrentFix?.For(topic) is { } part && part.Topic == topic ? part : null;
        var sound = new EqPreset(_state.Genre, layers[^1].After);
        return answer with
        {
            Kind = SongAnswerKind.Ready,
            Report = kept is null ? report : report.Using(kept),
            Kept = kept is not null,
            Remembered = kept is not null && _state.RememberSongs && _currentTrack is { } track &&
                _memory.For(track)?.Fixes.Any(f => f.SameAs(CurrentFix)) == true,
            HasMore = layers.Count > 1,
            Sound = sound,
            Others = CurrentFix?.With(topic, null)?.Filters.Filters ?? [],
            Headphones = WithHeadphones(null)?.Filters ?? [],
            Ceiling = PreampCeiling(sound, _state.SessionInUse, mayFix: true),
        };
    }

    /// <summary>The song of the answer is still the one that plays.</summary>
    public bool IsCurrent(SongAnswer answer) => ReferenceEquals(answer.Playback, _song) &&
        (answer.Kind != SongAnswerKind.Ready || answer.Preset == _state.GenreName);

    /// <summary>Plays the song with or without the filters, at the same loudness. False if it couldn't.</summary>
    public bool CompareFix(SongAnswer answer, IReadOnlyList<PeqFilter> filters, bool after)
    {
        if (!CanCalibrate || answer.Kind != SongAnswerKind.Ready || !IsCurrent(answer)) return false;
        BeginComparing();
        var (play, other) = after ? (filters, (IReadOnlyList<PeqFilter>)[]) : ([], filters);
        var all = answer.All(play);
        // Only the louder side goes down, and neither goes over what played before any change.
        double Loudness(IReadOnlyList<PeqFilter> side) => answer.Sound.LoudnessWith(answer.All(side)) + answer.Preamp(side);
        var cut = answer.Sound.PreampWith(all) - answer.Preamp(play) + Math.Max(0, Loudness(play) - Loudness(other));
        return _apo.Apply(answer.Sound, "Sound assistant", cut, all);
    }

    /// <summary>Uses the filters for this song, now and the next time it plays. Without filters, it takes them back.</summary>
    public KeepResult KeepFix(SongAnswer answer, IReadOnlyList<PeqFilter> filters)
    {
        if (answer.Kind != SongAnswerKind.Ready || !IsCurrent(answer)) return KeepResult.Failed;
        // The change was made on top of the eased sound, so that one stays from now on.
        if (_state.Fit is { Auto: true, Genre: var genre }) (_choice, _choiceBefore) = ((EaseChoice.Ease, genre), false);
        var part = filters.Count > 0 ? new SongFixPart(answer.Topic, filters) : null;
        _fixes[PresetId] = ((CurrentFix ?? new SongFix(PresetId)).With(answer.Topic, part), false);
        var saved = Remember();
        RefreshFit(betweenSongs: false);
        SetStatusUnlessInCall(part is null ? "Back to the preset for this song." : $"{part.Label}, only for this song.");
        return saved && _state.RememberSongs ? KeepResult.Remembered : KeepResult.OnlyNow;
    }
}
