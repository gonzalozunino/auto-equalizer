using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.Services;

/// <summary>Listens to the playing song to tell what it sounds like.</summary>
public sealed partial class AutoEqController
{
    /// <summary>Playing this long without a sound means that the song plays somewhere else.</summary>
    internal const double QuietLimit = 8;

    internal delegate IDisposable OpenEar(string player, SongListener listener, Action<SongMonitor.Report> report, Action failed);

    /// <summary>The tests hear made-up songs.</summary>
    internal OpenEar EarForTesting { private get; set; } =
        (player, listener, report, failed) => new SongMonitor(player, listener, report, failed);

    private SongListener? _song;
    private string? _songKey, _songAlbum;
    private IDisposable? _ear;
    private int _earGeneration;
    /// <summary>Apart from the one that pauses the EQ: it reacts at once, and "Resume EQ" doesn't change it.</summary>
    private readonly CallStateTracker _earCalls = new(enterDelay: TimeSpan.Zero);

    private bool WatchesCalls => _state.PauseForCalls || _state.ListenToSongs;

    /// <summary>Starts, continues or stops listening, whichever fits what is playing now.</summary>
    private void RefreshEar()
    {
        if (_disposed) return;
        var key = _currentKey is null ? null : $"{_player}\n{_currentKey}";
        if (!_state.ListenToSongs || key is null)
        {
            StopEar();
            _song = null;
            _songKey = null;
            (_judged, _choice) = (null, null);
            _state.Ear = new SongEar(_state.ListenToSongs ? EarStatus.Paused : EarStatus.Off);
            return;
        }
        // Another album is another recording. Some players send the album a moment after the title.
        var album = _currentTrack?.Album ?? "";
        var sameAlbum = album.Length == 0 || string.IsNullOrEmpty(_songAlbum) || album.Equals(_songAlbum, StringComparison.OrdinalIgnoreCase);
        if (_song is not null && key == _songKey && sameAlbum)
        {
            var recall = album.Length > 0 && string.IsNullOrEmpty(_songAlbum) && _judged is null;
            if (album.Length > 0) _songAlbum = album;
            if (recall && Recall() is { } known) _state.Ear = new SongEar(EarStatus.Ready, 1, known);
        }
        else
        {
            StopEar();
            _song = new SongListener();
            (_songKey, _songAlbum) = (key, album);
            _state.Ear = Recall() is { } known ? new SongEar(EarStatus.Ready, 1, known) : new SongEar(EarStatus.Paused);
        }
        var inCall = _earCalls.Current.Kind == AudioContextKind.Call;
        if (!_state.IsPlaying || inCall)
        {
            StopEar();
            // What was heard so far still counts when the song goes on.
            _state.Ear = UnlessRead(inCall ? EarStatus.InCall : EarStatus.Paused);
            return;
        }
        // After a failure it waits for the user, a pause or the next song instead of failing over and over.
        if (_ear != null || _song.IsDone || _state.Ear.Status is EarStatus.CantHear or EarStatus.Interrupted) return;
        _state.Ear = UnlessRead(EarStatus.Listening);
        var generation = ++_earGeneration;
        _ear = EarForTesting(_player, _song,
            report => _ui.BeginInvoke(() =>
            {
                if (!_disposed && generation == _earGeneration) OnHeard(report);
            }),
            () => _ui.BeginInvoke(() =>
            {
                if (_disposed || generation != _earGeneration) return;
                StopEar();
                // It may have worked for a while. The totals are kept, so trying again goes on from there.
                var heardBefore = _state.Ear.Progress > 0 || _state.Ear.Reading is not null;
                _state.Ear = new SongEar(heardBefore ? EarStatus.Interrupted : EarStatus.CantHear, _state.Ear.Progress, _state.Ear.Reading);
            }));
    }

    private void OnHeard(SongMonitor.Report heard)
    {
        if (heard.Reading is { } measured) Judge(measured);
        // A song heard before shows what is known of it until there is more.
        var known = _judged is { } judged && judged.Seconds > heard.Seconds ? judged : null;
        if ((known ?? heard.Reading) is { } reading)
        {
            var done = heard.Seconds >= SongListener.SecondsMax;
            _state.Ear = new SongEar(heard.Quiet >= QuietLimit && !done ? EarStatus.Interrupted : EarStatus.Ready, 1, reading);
            if (done) StopEar();
        }
        else
        {
            _state.Ear = new SongEar(heard.Quiet >= QuietLimit ? EarStatus.CantHear : EarStatus.Listening,
                Math.Min(1, heard.Seconds / SongListener.SecondsNeeded));
        }
    }

    /// <summary>Tries once more after the app couldn't hear the player.</summary>
    public void ListenAgain()
    {
        StopEar();
        _state.Ear = UnlessRead(EarStatus.Paused);
        RefreshEar();
    }

    /// <summary>A song that has a reading keeps showing it, whatever happens to the listening.</summary>
    private SongEar UnlessRead(EarStatus status) =>
        _state.Ear with { Status = _state.Ear.Reading is null ? status : EarStatus.Ready };

    private void WatchCalls()
    {
        _callTimer.IsEnabled = WatchesCalls;
        if (WatchesCalls) RefreshCallState();
        else _earCalls.Reset();
    }

    /// <summary>Stops listening while a call is on, whether or not the EQ pauses for it.</summary>
    private void PauseEarForCall(AudioContext? detected, TimeSpan now)
    {
        var before = _earCalls.Current.Kind;
        if (_earCalls.Update(detected, now).Kind != before) RefreshEar();
    }

    private void StopEar()
    {
        _earGeneration++;
        _ear?.Dispose();
        _ear = null;
    }
}
