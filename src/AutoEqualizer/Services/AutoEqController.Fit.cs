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

    /// <summary>What was measured the last time this song played.</summary>
    private SongReading? Recall()
    {
        (_judged, _choice) = (null, null);
        if (!_state.RememberSongs || _currentTrack is not { } track || _memory.For(track) is not { } known) return null;
        if (known.Reading.Seconds >= GenreRange.SecondsNeeded) _judged = known.Reading;
        if (known is { Choice: { } choice, Genre: { } genre }) _choice = (choice, genre);
        return known.Reading;
    }

    /// <summary>Compares again each time twice as much was heard, until the user answers.</summary>
    private void Judge(SongReading reading)
    {
        if (_choice is not null || reading.Seconds < Math.Max(GenreRange.SecondsNeeded, 2 * (_judged?.Seconds ?? 0))) return;
        _judged = reading;
        Remember();
        RefreshFit();
    }

    private bool Remember()
    {
        if (!_state.RememberSongs || _judged is null || _currentTrack is not { } track) return true;
        try
        {
            _memory.Set(track, new RememberedSong(_judged, _choice?.Choice, _choice?.Genre));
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
        RefreshFit();
    }

    private void RefreshFit()
    {
        if (_disposed) return;
        var fit = CurrentFit();
        if (!fit.SameAs(_state.Fit)) _state.Fit = fit;
        // Between songs, the previous sound stays until the new genre is known: one change instead of two.
        if (!_genreKnown && _currentKey != null && _state.ListenToSongs && _state.ActiveCustom is null && _state.Easing?.Genre == _state.Genre) return;
        var easing = _state.Fit.Kind == FitKind.Eased ? _state.Fit : null;
        if (easing is null ? _state.Easing is null : _state.Easing is { } now && easing.SameAs(now)) return;
        _state.Easing = easing;
        ApplyToApo();
    }

    private SongFit CurrentFit()
    {
        if (!_state.ListenToSongs || _currentKey is null || !_genreKnown || _state.SpokenMode || _state.Ear.Reading is null) return SongFit.None;
        if (_state is { GenreNotFound: true, AutoMode: true }) return _state.SuggestEasing ? new SongFit(FitKind.NoGenre) : SongFit.None;
        var genre = _state.Genre;
        if (_state.ActiveCustom is not null || _state.DetectedGenre != genre || GenreRange.For(genre) is null) return SongFit.None;
        if (_judged is null) return _state.SuggestEasing ? new SongFit(FitKind.Early, genre) : SongFit.None;
        var fit = SongFit.Of(genre, _state.GenrePresets.GainsFor(genre), _judged, _choice is { } c && c.Genre == genre ? c.Choice : null);
        // Without suggestions, what was accepted before stays.
        return _state.SuggestEasing || fit.Kind == FitKind.Eased ? fit : SongFit.None;
    }

    /// <summary>The user's answer to the offer, or null to take it back.</summary>
    public void AnswerOffer(EaseChoice? choice)
    {
        if (_state.Fit is not { Ease: not null, Genre: var genre }) return;
        _choice = choice is { } c ? (c, genre) : null;
        var saved = Remember();
        RefreshFit();
        if (!saved) SetStatusUnlessInCall("Couldn't save this for next time. It works for now.");
        else SetStatusUnlessInCall(choice switch
        {
            EaseChoice.Ease => $"{genre.DisplayName()} preset, eased for this song.",
            _ => $"{genre.DisplayName()} preset, as it is.",
        });
    }

    /// <summary>Forgets what was measured in every song and the changes that were accepted.</summary>
    public bool ForgetSongs()
    {
        try
        {
            _memory.Clear();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return false;
        }
        _state.RememberedSongs = 0;
        _choice = null;
        RefreshFit();
        return true;
    }

    /// <summary>What the playing song changes in the preset. Not while editing: the editor plays only what it shows.</summary>
    private IReadOnlyList<double>? EaseInUse => _state.PreviewGains is null ? _state.Easing?.Ease?.Change : null;
}
