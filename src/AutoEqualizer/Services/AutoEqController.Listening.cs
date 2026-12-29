using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.Services;

/// <summary>Listens to the playing song to tell what it sounds like. It never changes the sound.</summary>
public sealed partial class AutoEqController
{
    /// <summary>Playing this long without a sound means that the song plays somewhere else.</summary>
    internal const double QuietLimit = 8;

    internal delegate IDisposable OpenEar(string player, SongListener listener, Action<SongMonitor.Report> report, Action failed);

    /// <summary>The tests hear made-up songs.</summary>
    internal OpenEar EarForTesting { private get; set; } =
        (player, listener, report, failed) => new SongMonitor(player, listener, report, failed);

    private SongListener? _song;
    private string? _songKey;
    private IDisposable? _ear;
    private int _earGeneration;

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
            _state.Ear = new SongEar(_state.ListenToSongs ? EarStatus.Paused : EarStatus.Off);
            return;
        }
        if (_song is null || key != _songKey)
        {
            StopEar();
            _song = new SongListener();
            _songKey = key;
            _state.Ear = new SongEar(EarStatus.Paused);
        }
        if (!_state.IsPlaying)
        {
            StopEar();
            // What was heard so far still counts when the song goes on.
            if (_state.Ear.Status != EarStatus.Ready) _state.Ear = _state.Ear with { Status = EarStatus.Paused };
            return;
        }
        if (_ear != null || _song.IsDone) return;
        if (_state.Ear.Status != EarStatus.Ready) _state.Ear = _state.Ear with { Status = EarStatus.Listening };
        var generation = ++_earGeneration;
        _ear = EarForTesting(_player, _song,
            report => _ui.BeginInvoke(() =>
            {
                if (!_disposed && generation == _earGeneration) OnHeard(report);
            }),
            () => _ui.BeginInvoke(() =>
            {
                if (_disposed || generation != _earGeneration) return;
                if (_state.Ear.Status != EarStatus.Ready) _state.Ear = _state.Ear with { Status = EarStatus.CantHear };
            }));
    }

    private void OnHeard(SongMonitor.Report heard)
    {
        if (heard.Reading is { } reading)
        {
            _state.Ear = new SongEar(EarStatus.Ready, 1, reading);
            if (heard.Seconds >= SongListener.SecondsMax) StopEar();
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
        RefreshEar();
    }

    private void StopEar()
    {
        _earGeneration++;
        _ear?.Dispose();
        _ear = null;
    }
}
