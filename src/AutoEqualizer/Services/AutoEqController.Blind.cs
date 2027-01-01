using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Listening;

namespace AutoEqualizer.Services;

/// <summary>Blind tests: whether the user prefers a change without knowing which sound has it.</summary>
public sealed partial class AutoEqController
{
    private readonly BlindTests _blind;
    /// <summary>The test of easing is open, so songs are compared even if the user doesn't want suggestions.</summary>
    private bool _testingEasing;
    /// <summary>Songs whose pick the user asked to change, so there's nothing left to hide.</summary>
    private readonly HashSet<string> _shownPicks = [];

    private bool Suggests => _state.SuggestEasing || _testingEasing;

    private string? SongKey => _currentTrack is { } track ? SongMemory.Key(track) : null;

    /// <summary>The playing song had its round in a test that isn't over.</summary>
    private bool HidesPick => SongKey is { } song && !_shownPicks.Contains(song) && !_state.EasingTest.IsOver && _blind.Has(BlindTests.Easing, song);

    private void ShowPick()
    {
        if (SongKey is { } song && _state.Fit.Blind) _shownPicks.Add(song);
    }

    private void SyncEasingTest()
    {
        _state.EasingTest = _blind.For(BlindTests.Easing);
        _state.CanEaseAutomatically = _blind.Passed(BlindTests.Easing);
        if (!_state.CanEaseAutomatically) _state.EaseAutomatically = false; // It lost what allowed it.
    }

    /// <summary>The test's window opened or closed.</summary>
    public void SetTestingEasing(bool testing)
    {
        _testingEasing = testing;
        RefreshFit();
    }

    /// <summary>The playing song, if it can have a round: there's something to ease and it hasn't had one in this test.</summary>
    public string? EasingRound =>
        CanCalibrate && !_state.EasingTest.IsOver && SongKey is { } song && !_blind.Has(BlindTests.Easing, song) &&
        _state.Fit is { Ease: not null, Fix: "", Kind: FitKind.Offer or FitKind.Eased or FitKind.Kept } ? song : null;

    /// <summary>Songs the user already played that would have a round now, the latest first.</summary>
    public IReadOnlyList<SongName> SongsToCompare(int most) => !_state.RememberSongs ? [] :
        [.. _memory.Latest.Where(s => s.Key != SongKey && s.Song is { Name: not null, Fixes.Count: 0 } && s.Song.Reading.Seconds >= GenreRange.SecondsNeeded &&
                !_blind.Has(BlindTests.Easing, s.Key) &&
                GenreRange.Ease(s.Song.Name.Genre, _state.GenrePresets.GainsFor(s.Song.Name.Genre), s.Song.Reading.Zones) is not null)
            .Select(s => s.Song.Name!).Take(most)];

    /// <summary>
    /// Plays the song with the preset eased or as it is, both as loud as the quieter one in this very song. Nothing on
    /// screen says which one it is. False if it couldn't.
    /// </summary>
    public bool PlayEasingRound(bool eased)
    {
        if (EasingRound is null || _state.Fit.Ease is not { } ease) return false;
        var filters = WithHeadphones(null);
        EqPreset Bands(IReadOnlyList<double>? change) => EqPreset.Create(_state.Genre,
            [.. _profiles.Stack(CurrentPreset, _boost, LearnedGenre.HasValue, _state.SessionInUse, change, adjustment: _state.AdjustmentInUse)[^1].After]);
        var plain = Bands(null);
        var changed = Bands(ease.Change);
        var ceiling = plain.PreampWith(filters);
        BeginComparing();
        return PlayMatched(
            eased ? (changed, filters, Math.Min(changed.PreampWith(filters), ceiling)) : (plain, filters, ceiling),
            eased ? (plain, filters, ceiling) : (changed, filters, Math.Min(changed.PreampWith(filters), ceiling)), "Blind test");
    }

    /// <summary>Saves the round and leaves what the user picked for the song. False if it couldn't be saved.</summary>
    public bool AnswerEasingRound(BlindAnswer answer)
    {
        if (EasingRound is not { } song) return false;
        var genre = _state.Fit.Genre;
        if (!SaveBlind(() => _blind.Add(BlindTests.Easing, answer, song, _state.RememberSongs))) return false;
        _shownPicks.Remove(song);
        (_choice, _choiceBefore) = ((answer == BlindAnswer.Change ? EaseChoice.Ease : EaseChoice.Keep, genre), false);
        Remember();
        SyncEasingTest();
        RefreshFit(betweenSongs: false);
        return true;
    }

    public bool RestartEasingTest()
    {
        if (!SaveBlind(() => _blind.Restart(BlindTests.Easing))) return false;
        _shownPicks.Clear();
        SyncEasingTest();
        RefreshFit(betweenSongs: false);
        return true;
    }

    // ---------- Headphones ----------

    /// <summary>Another amount is another sound.</summary>
    private static string TestOf(HeadphoneSetting setting) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"headphones:{setting.Correction.Id}:{setting.Amount * 100:0}");

    public BlindTest HeadphoneTest(HeadphoneSetting candidate) => _blind.For(TestOf(candidate));

    public bool PlayHeadphoneRound(HeadphoneSetting candidate, bool corrected)
    {
        if (!CanCorrectHeadphones) return false;
        BeginComparing();
        return PlayMatched(Side(corrected ? candidate : null), Side(corrected ? null : candidate), "Blind test");
    }

    public bool AnswerHeadphoneRound(HeadphoneSetting candidate, BlindAnswer answer) => SaveBlind(() => _blind.Add(TestOf(candidate), answer));

    public bool RestartHeadphoneTest(HeadphoneSetting candidate) => SaveBlind(() => _blind.Restart(TestOf(candidate)));

    // ---------- The preset editor ----------

    /// <summary>
    /// Plays the preset being edited or what it was before, at the same loudness. Everything else about this output, such as My
    /// Sound, is on both. False if it couldn't.
    /// </summary>
    public bool CompareDraft(IReadOnlyList<double> original, IReadOnlyList<double> edited, bool after)
    {
        if (!CanCalibrate || _state.PreviewGains is null) return false;
        BeginComparing();
        var filters = WithHeadphones(null);
        (EqPreset Bands, ParametricEq?, double) Side(IReadOnlyList<double> gains)
        {
            // The draft already has what was learned, and the editor leaves the session out.
            var bands = new EqPreset(_state.Genre, _profiles.Stack(new EqPreset(_state.Genre, gains), _boost, false, null)[^1].After);
            return (bands, filters, bands.PreampWith(filters));
        }
        var (was, now) = (Side(original), Side(edited));
        if (!PlayMatched(after ? now : was, after ? was : now, "Preset editor")) return false;
        _state.AppliedGains = Shown(now.Bands); // The screen shows the preset being edited, whichever plays.
        return true;
    }

    // ---------- All ----------

    private bool _repeating, _playsSample;

    /// <summary>What was measured of the passage that repeats: the four seconds heard just before. From the next round on, others play.</summary>
    private sealed class PassageTone(string? source, IReadOnlyList<double> bands)
    {
        public string? Source { get; } = source;
        public IReadOnlyList<double> Bands { get; } = bands;
        public bool Moved { get; set; }
    }

    /// <summary>Stays until something else plays, so that both sides of a round are matched with the same measurement.</summary>
    private PassageTone? _tone;
    private (IReadOnlyList<double> Bands, long At)? _justHeard;

    /// <summary>Tells when a comparison goes on to a passage that wasn't measured.</summary>
    private sealed class MeasuredPassage(IPassage passage, PassageTone tone) : IPassage
    {
        public TimeSpan Delay => passage.Delay;
        public bool Failed => passage.Failed;
        public TimeSpan? Start => passage.Start;
        public bool Restart() => passage.Restart();
        public void Next()
        {
            tone.Moved = true;
            passage.Next();
        }
        public void Dispose() => passage.Dispose();
    }

    /// <summary>
    /// What is known of the music in a comparison, against typical music. The passage itself if it was heard, and if not,
    /// halfway between the one before and the whole song, which was closer than either. Null if the app doesn't listen.
    /// </summary>
    private IReadOnlyList<double>? ComparedMusic()
    {
        if (_playsSample) return SampleReading.Value?.Bands;
        var song = _state.Ear.Reading?.Bands;
        if (_tone is not { } tone || tone.Source != _musicSource) return song;
        return tone.Moved && song is not null ? MeasuredMusic.Between(tone.Bands, song) : tone.Bands;
    }

    private IReadOnlyList<double>? RecentlyHeard()
    {
        if (_ear is null || _song is not { } song) return null;
        lock (song) return song.Recent(); // It's being fed from another thread.
    }

    private IPassage? OpenPassage(bool music)
    {
        var heard = _justHeard;
        (_playsSample, _tone, _justHeard) = (!music, null, null);
        var passage = PassageForTesting is { } open ? open(music)
            : music ? SongPassage.Of(_media) : _state.Output.EndpointId is { } output ? new SamplePassage(output) : null;
        LogPassage(passage, heard?.At);
        // Later on, the last seconds heard aren't the ones that repeat.
        if (!music || passage is null || heard is not { } last || System.Diagnostics.Stopwatch.GetElapsedTime(last.At).TotalSeconds > 0.5) return passage;
        _tone = new PassageTone(_musicSource, last.Bands);
        return new MeasuredPassage(passage, _tone);
    }

    /// <summary>What the app's own sample has, for its loudness.</summary>
    internal static readonly Lazy<SongReading?> SampleReading = new(() =>
    {
        var (loop, listener, buffer) = (new SoundDna.ReferenceLoop(), new SongListener(), new float[SongListener.Rate / 5]);
        loop.Restart();
        for (var i = 0; i < 300 && !listener.IsReady; i++) // A minute at most.
        {
            loop.Read(buffer, 0, buffer.Length);
            listener.Push(buffer);
        }
        return listener.Read();
    });

    /// <summary>For tests: what repeats four seconds of the music (true) or of the app's own sample.</summary>
    internal Func<bool, IPassage?>? PassageForTesting { private get; set; }
    internal Func<TimeSpan>? ClockForTesting { private get; set; }

    /// <summary>
    /// The engine for a comparison: it repeats the same four seconds on both sides and changes sides. Dispose it and call
    /// <see cref="EndSuggestion"/> when it's over.
    /// </summary>
    /// <param name="needsMusic">It's about the playing song. Otherwise, with nothing playing, the app plays its own sample.</param>
    /// <param name="sample">The app's own sample even if music plays.</param>
    public ComparisonPlayer Compare(bool needsMusic, bool sample = false)
    {
        var watching = WatchPlayback(); // Before the player asks what plays.
        return new(needsMusic && !sample,
        () => sample ? null : _musicSource,
        OpenPassage,
        on =>
        {
            if (!on)
            {
                LogEnd();
                (_playsSample, _tone, _justHeard) = (false, null, null);
            }
            if (_repeating == on) return;
            _repeating = on;
            if (on && RecentlyHeard() is { } bands) _justHeard = (bands, System.Diagnostics.Stopwatch.GetTimestamp());
            RefreshEar();
        })
        {
            ClockForTesting = ClockForTesting,
            SampleChosen = sample,
            Elsewhere = () => !sample && _elsewhere,
            Left = () =>
            {
                _comparing = false;
                UpdateMonitor();
                ApplyToApo(instant: true, over: true); // My Sound's test is still open.
            },
            Closed = watching.Dispose,
        };
    }

    /// <summary>
    /// Plays one side of a comparison as loud as the quieter one. Neither goes over what it plays with outside the comparison.
    /// If the app listens to the music, the loudness is this music's and not typical music's.
    /// </summary>
    private bool PlayMatched((EqPreset Bands, ParametricEq? Filters, double Preamp) play, (EqPreset Bands, ParametricEq? Filters, double Preamp) other, string name)
    {
        var song = ComparedMusic();
        double Loudness((EqPreset Bands, ParametricEq? Filters, double Preamp) side) => side.Bands.LoudnessWith(side.Filters, song) + side.Preamp;
        var cut = Math.Max(0, Loudness(play) - Loudness(other));
        LogSide(play, other, song, cut);
        return _apo.Apply(play.Bands, name, play.Bands.PreampWith(play.Filters) - play.Preamp + cut, play.Filters);
    }

    private static bool SaveBlind(Action change)
    {
        try
        {
            change();
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return false;
        }
    }
}
