using AutoEqualizer.Core;
using Windows.Media.Control;

namespace AutoEqualizer.Services;

/// <summary>
/// Follows what's playing through Windows' media controls (the same info as the volume flyout).
/// Prefers Spotify; falls back to whatever app Windows considers current. Needs no Spotify login.
/// </summary>
public sealed class MediaWatcher : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    /// <summary>Raised on a background thread with the current track (null if nothing) and whether it is playing.</summary>
    public event Action<TrackInfo?, bool, string>? Changed;

    public async Task StartAsync()
    {
        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _manager.SessionsChanged += (_, _) => PickSession();
        _manager.CurrentSessionChanged += (_, _) => PickSession();
        PickSession();
    }

    private void PickSession()
    {
        if (_manager is null) return;
        GlobalSystemMediaTransportControlsSession? best = null;
        try
        {
            best = _manager.GetSessions().FirstOrDefault(IsSpotify) ?? _manager.GetCurrentSession();
        }
        catch (Exception)
        {
            // The session list can change while we read it; the next event will retry.
        }

        if (!ReferenceEquals(best, _session))
        {
            if (_session is not null)
            {
                _session.MediaPropertiesChanged -= OnSessionChanged;
                _session.PlaybackInfoChanged -= OnSessionChanged;
            }
            _session = best;
            if (_session is not null)
            {
                _session.MediaPropertiesChanged += OnSessionChanged;
                _session.PlaybackInfoChanged += OnSessionChanged;
            }
        }
        _ = RefreshAsync();
    }

    private static bool IsSpotify(GlobalSystemMediaTransportControlsSession s) =>
        s.SourceAppUserModelId?.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true;

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args) => _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        await _refreshLock.WaitAsync();
        try
        {
            var session = _session;
            if (session is null)
            {
                Changed?.Invoke(null, false, "");
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var playing = session.GetPlaybackInfo()?.PlaybackStatus ==
                          GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var app = IsSpotify(session) ? "Spotify" : FriendlyAppName(session.SourceAppUserModelId);
            var track = props is null ? null : new TrackInfo(props.Title ?? "", props.Artist ?? "", props.AlbumTitle ?? "");
            Changed?.Invoke(track is { IsEmpty: false } ? track : null, playing, app);
        }
        catch (Exception)
        {
            // Players sometimes refuse media info for a moment while switching songs; the next event retries.
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static string FriendlyAppName(string? id)
    {
        if (string.IsNullOrEmpty(id)) return "media player";
        var name = id.Split('!')[^1];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name;
    }

    public void Dispose()
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnSessionChanged;
            _session.PlaybackInfoChanged -= OnSessionChanged;
        }
        _refreshLock.Dispose();
    }
}
