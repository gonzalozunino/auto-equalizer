using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.Services;

/// <summary>Offers to ease the preset when the playing song already has more of something than others of its genre.</summary>
public sealed partial class AutoEqController
{
    private readonly SongMemory _memory;
    /// <summary>The reading that is compared. It changes a few times per song, so an offer doesn't come and go.</summary>
    private SongReading? _judged;
    private (EaseChoice Choice, Genre Genre)? _choice;
    /// <summary>The playing song's genre was looked up. Until then the state still has the previous song's.</summary>
    private bool _genreKnown;

    /// <summary>They come from the memory, not from this playback.</summary>
    private bool _judgedBefore, _choiceBefore;
    /// <summary>What this playback has heard so far.</summary>
    private SongReading? _live;
    private double _liveSeconds;

    /// <summary>The user already answered for the preset in use.</summary>
    private bool Answered => _choice is { } choice && (!_genreKnown || choice.Genre == _state.Genre);

    /// <summary>The user let the app ease the preset by itself, and the eased sound won their blind test.</summary>
    private bool EasesByItself => _state is { EaseAutomatically: true, CanEaseAutomatically: true };

    private void ForgetPlayback()
    {
        (_judged, _choice, _live) = (null, null, null);
        _judgedBefore = _choiceBefore = false;
        _fixes.Clear();
        _liveSeconds = 0;
    }

    /// <summary>
    /// Starts from what is remembered of the playing song, or only from this playback if there's nothing or it can't be used.
    /// What the user answered in this playback wins.
    /// </summary>
    private void Recall()
    {
        if (_judgedBefore) (_judged, _judgedBefore) = (null, false);
        if (_choiceBefore) (_choice, _choiceBefore) = (null, false);
        foreach (var (preset, _) in _fixes.Where(f => f.Value.Before).ToList()) _fixes.Remove(preset);
        var known = _state.RememberSongs && _currentTrack is { } track ? _memory.For(track) : null;
        foreach (var fix in known?.Fixes ?? []) _fixes.TryAdd(fix.Preset, (fix, true));
        if (known is not null && known.Reading.Seconds >= GenreRange.SecondsNeeded && _choice is null)
        {
            if (known is { Choice: { } choice, Genre: { } genre }) (_choice, _choiceBefore) = ((choice, genre), true);
            if (_choiceBefore || _judged is null || known.Reading.Seconds > _judged.Seconds) (_judged, _judgedBefore) = (known.Reading, true);
        }
        if (_judged is null && _live is { } live && live.Seconds >= GenreRange.SecondsNeeded) _judged = live;

        var reading = _judged ?? _live;
        var failed = _state.Ear.Status is EarStatus.CantHear or EarStatus.Interrupted;
        _state.Ear = new SongEar(failed ? _state.Ear.Status : reading is not null ? EarStatus.Ready : _ear is null ? EarStatus.Paused : EarStatus.Listening,
            reading is not null ? 1 : Math.Min(1, _liveSeconds / SongListener.SecondsNeeded), reading);
    }

    /// <summary>What may be remembered changed while a song plays.</summary>
    private void RefreshMemory()
    {
        if (_song is not null)
        {
            Recall();
            Remember();
            RefreshEar();
        }
        RefreshFit(betweenSongs: false);
    }

    /// <summary>
    /// Compares again each time twice as much was heard, until the user answers. The view shows the same reading, so the bars
    /// and the offer always agree.
    /// </summary>
    private void Judge(SongReading reading)
    {
        if (_comparing) return; // What is being compared must stay the same.
        if (reading.Seconds < GenreRange.SecondsNeeded || (_judged is not null && (Answered || _state.Fit.Auto || reading.Seconds < 2 * _judged.Seconds))) return;
        (_judged, _judgedBefore) = (reading, false);
        Remember();
        RefreshFit();
    }

    private bool Remember()
    {
        if (!_state.RememberSongs || _judged is null || _currentTrack is not { } track) return true;
        try
        {
            _memory.Set(track, new RememberedSong(_judged, _choice?.Choice, _choice?.Genre)
            {
                Fixes = [.. _fixes.Values.Select(f => f.Fix).OfType<SongFix>()],
                // Only the genre that was found: the preset in use may be another one.
                Name = _genreKnown && _state.DetectedGenre is { } genre ? new SongName(track.Title, track.Artist, genre) : _memory.For(track)?.Name,
            });
            _state.RememberedSongs = _memory.Count;
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return false;
        }
    }

    private void SetGenreKnown(bool known)
    {
        _genreKnown = known;
        // Its genre came after the song was measured.
        if (known && _state.RememberSongs && _state.DetectedGenre is { } genre && _currentTrack is { } track &&
            _memory.For(track) is { } song && song.Name?.Genre != genre) Remember();
        RefreshFit();
        GenreChecked?.Invoke();
    }

    /// <summary>The lookup of the playing song's genre ended, whether or not it found one.</summary>
    public event Action? GenreChecked;

    /// <param name="betweenSongs">The previous song's change may stay while the genre of the new one is looked up.</param>
    private void RefreshFit(bool betweenSongs = true)
    {
        if (_disposed) return;
        var fit = CurrentFit();
        if (!fit.SameAs(_state.Fit)) _state.Fit = fit;
        // Between songs, the previous sound stays until the new genre is known: one change instead of two.
        if (betweenSongs && !_genreKnown && _currentKey != null && _state.ListenToSongs && _state.ActiveCustom is null &&
            (_state.Easing?.Genre == _state.Genre || _state.Fix?.Preset == PresetId)) return;
        var easing = _state.Fit.Kind == FitKind.Eased ? _state.Fit : null;
        var fix = CurrentFix;
        var sameEasing = easing is null ? _state.Easing is null : _state.Easing is { } now && easing.SameAs(now);
        var sameFix = fix is null ? _state.Fix is null : fix.SameAs(_state.Fix);
        if (sameEasing && sameFix) return;
        if (!sameEasing) _state.Easing = easing;
        if (!sameFix) _state.Fix = fix;
        ApplyToApo();
    }

    private SongFit CurrentFit()
    {
        var fit = ComparedFit();
        if (CurrentFix is not { } fix) return fit;
        // On top of a change that the user asked for, easing would take the same thing back twice. If it was there first, it stays.
        return fit is { Kind: FitKind.Eased, Auto: false } ? fit with { Fix = fix.Label }
            : fit with { Kind = FitKind.Changed, Ease = null, Fix = fix.Label, Auto = false, Blind = false };
    }

    private SongFit ComparedFit()
    {
        if (!_state.ListenToSongs || _currentKey is null || !_genreKnown || _state.SpokenMode || _state.Ear.Reading is null) return SongFit.None;
        if (_state is { GenreNotFound: true, AutoMode: true }) return Suggests ? new SongFit(FitKind.NoGenre) { LookupFailed = _state.GenreLookupFailed } : SongFit.None;
        var genre = _state.Genre;
        if (_state.ActiveCustom is not null || _state.DetectedGenre != genre || GenreRange.For(genre) is null) return SongFit.None;
        if (_judged is null) return Suggests ? new SongFit(FitKind.Early, genre) : SongFit.None;
        EaseChoice? answer = _choice is { } c && c.Genre == genre ? c.Choice : null;
        var fit = SongFit.Of(genre, _state.GenrePresets.GainsFor(genre), _judged, answer ?? (EasesByItself ? EaseChoice.Ease : null));
        fit = fit with
        {
            Auto = answer is null && fit.Kind == FitKind.Eased,
            Blind = answer is not null && fit.Kind is FitKind.Eased or FitKind.Kept && HidesPick,
        };
        // Without suggestions, what was accepted before stays.
        return Suggests || fit.Kind == FitKind.Eased ? fit : SongFit.None;
    }

    /// <summary>The user's answer to the offer, or null to take it back.</summary>
    public void AnswerOffer(EaseChoice? choice)
    {
        if (_state.Fit is not { Ease: not null, Genre: var genre }) return;
        // Taking back what the app did by itself keeps the preset. Otherwise it would do it again.
        if (choice is null && _state.Fit.Auto) choice = EaseChoice.Keep;
        ShowPick();
        (_choice, _choiceBefore) = (choice is { } c ? (c, genre) : null, false);
        var saved = Remember();
        RefreshFit();
        // To hear it. If it can't be written now, A/B stays on and the status says why.
        if (choice == EaseChoice.Ease && _state.Bypassed && !SetBypass(false)) return;
        if (!saved) SetStatusUnlessInCall("Couldn't save this for next time. It works for now.");
        else SetStatusUnlessInCall(_state.Fit.Kind switch
        {
            FitKind.Eased => $"{genre.DisplayName()} preset, eased for this song.",
            _ => $"{genre.DisplayName()} preset, as it is.",
        });
    }

    /// <summary>Forgets what was measured in every song and the changes that were accepted.</summary>
    public bool ForgetSongs()
    {
        try
        {
            _blind.ForgetSongs();
            _memory.Clear();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return false;
        }
        _state.RememberedSongs = 0;
        // What this playback heard isn't from the memory. It's saved again only if the song goes on for long enough.
        (_judged, _choice) = (null, null);
        _judgedBefore = _choiceBefore = false;
        _fixes.Clear();
        if (_song is not null)
        {
            Recall();
            RefreshEar();
        }
        RefreshFit(betweenSongs: false);
        return true;
    }

    /// <summary>What the playing song changes in the preset. Not while editing: the editor plays only what it shows.</summary>
    private IReadOnlyList<double>? EaseInUse => _state.PreviewGains is null ? _state.Easing?.Ease?.Change : null;
}
