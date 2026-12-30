using AutoEqualizer.Core;

namespace AutoEqualizer.Services;

/// <summary>
/// Whether the music sounds on this output. A player can send it to another device, as Spotify Connect does, and Windows still
/// says that it plays and that it can jump. Only checked while something is compared.
/// </summary>
public sealed partial class AutoEqController
{
    private string? _playing; // What the player says, wherever it sounds.
    private bool _elsewhere, _checkingPlace;
    private int _placeWatchers;

    internal Func<Guid, string, PlaybackPlace> FindPlaybackForTesting { private get; set; } = OutputProbe.FindPlayback;

    /// <summary>Keeps <see cref="AppState.MusicElsewhere"/> up to date until it's disposed. It's right when this returns.</summary>
    public IDisposable WatchPlayback()
    {
        if (_placeWatchers++ == 0)
        {
            CheckPlaceNow();
            _placeTimer.Start();
        }
        return new PlaceWatch(this);
    }

    private sealed class PlaceWatch(AutoEqController owner) : IDisposable
    {
        private bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (--owner._placeWatchers > 0) return;
            owner._placeTimer.Stop();
            owner.SetPlace(PlaybackPlace.Unknown);
        }
    }

    internal void CheckPlaceNow()
    {
        if (_playing is not null && _state.Output.EndpointId is { } output) SetPlace(FindPlaybackForTesting(output, _player));
    }

    private async void CheckPlace()
    {
        if (_checkingPlace || _playing is null || _state.Output is not { EndpointId: { } id } output) return;
        _checkingPlace = true;
        try
        {
            var (player, find) = (_player, FindPlaybackForTesting);
            var place = await Task.Run(() => find(id, player));
            if (_placeWatchers > 0 && _playing is not null && player == _player && output == _state.Output) SetPlace(place);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex); // The next one may work.
        }
        finally { _checkingPlace = false; }
    }

    private void SetPlace(PlaybackPlace place)
    {
        var elsewhere = _playing is not null && place == PlaybackPlace.Elsewhere;
        if (_disposed || elsewhere == _elsewhere) return;
        _elsewhere = elsewhere;
        _musicSource = elsewhere ? null : _playing;
        // It couldn't be heard while it was away.
        if (!elsewhere && !_repeating && _state.Ear.Status is EarStatus.CantHear or EarStatus.Interrupted) ListenAgain();
        PublishMusic();
    }

    private void PublishMusic()
    {
        _state.MusicElsewhere = _elsewhere;
        _state.MusicSource = _musicSource;
    }
}
