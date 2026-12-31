using System.IO;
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
    /// <summary>The last song that a player said it had, and that player.</summary>
    private volatile Song? _song;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    /// <summary>One song in one player. The next one is another object, even with the same name.</summary>
    internal sealed record Song(GlobalSystemMediaTransportControlsSession Session, TrackInfo Track)
    {
        public bool Is(GlobalSystemMediaTransportControlsSession session, TrackInfo track) => ReferenceEquals(Session, session) && Track == track;
    }

    /// <summary>Raised on a background thread with the current track (null if nothing) and whether it is playing.</summary>
    public event Action<TrackInfo?, bool, string>? Changed;

    /// <summary>Raised on a background thread when the picture for the current song changes. Null means it has none.</summary>
    public event Action<byte[]?>? CoverChanged;

    private const int MaxCoverBytes = 8 * 1024 * 1024;
    private byte[]? _lastCover;
    private readonly LatestJob _coverJob = new();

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

    /// <summary>
    /// Which song it is, where it is and how long it lasts, or null if the player doesn't say or can't jump to a point.
    /// </summary>
    internal (Song Song, TimeSpan Position, TimeSpan End)? Position()
    {
        try
        {
            if (_song is not { } song || song.Session is not { } session || !ReferenceEquals(session, _session) || session.GetPlaybackInfo() is not { } info || !info.Controls.IsPlaybackPositionEnabled) return null;
            var line = session.GetTimelineProperties();
            if (line is null || line.EndTime <= TimeSpan.Zero) return null;
            // Players say it now and then, not all the time.
            var since = DateTimeOffset.Now - line.LastUpdatedTime;
            var playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var now = playing && since > TimeSpan.Zero && since < line.EndTime ? line.Position + since : line.Position;
            return (song, now < line.EndTime ? now : line.EndTime, line.EndTime);
        }
        catch (Exception)
        {
            return null; // The player closed.
        }
    }

    /// <summary>
    /// Read-only playback progress for display in Lounge Mode, or null if the player does not report a valid timeline.
    /// Does not require seek permission.
    /// </summary>
    internal (TimeSpan Position, TimeSpan Duration)? Timeline()
    {
        try
        {
            if (_song is not { } song || song.Session is not { } session || !ReferenceEquals(session, _session)) return null;
            var line = session.GetTimelineProperties();
            if (line is null || line.EndTime <= TimeSpan.Zero) return null;
            var info = session.GetPlaybackInfo();
            var playing = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var since = DateTimeOffset.Now - line.LastUpdatedTime;
            var raw = playing && since > TimeSpan.Zero && since < line.EndTime ? line.Position + since : line.Position;
            var clamped = raw < TimeSpan.Zero ? TimeSpan.Zero : raw > line.EndTime ? line.EndTime : raw;
            return (clamped, line.EndTime);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Asks the player to go to a moment of the song. Null, without asking, if that isn't the last song that a player said it
    /// has: this thread knows before the rest of the app. The player gets the order before this returns.
    /// </summary>
    internal Task<bool>? JumpAsync(Song song, TimeSpan position)
    {
        return ReferenceEquals(song, _song) && ReferenceEquals(song.Session, _session) ? Jump() : null;

        async Task<bool> Jump()
        {
            try { return await song.Session.TryChangePlaybackPositionAsync(position.Ticks); }
            catch (Exception) { return false; }
        }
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
                _song = null;
                Changed?.Invoke(null, false, "");
                LoadCover(null);
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var playing = session.GetPlaybackInfo()?.PlaybackStatus ==
                          GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var app = IsSpotify(session) ? "Spotify" : FriendlyAppName(session.SourceAppUserModelId);
            var track = props is null ? null : new TrackInfo(props.Title ?? "", props.Artist ?? "", props.AlbumTitle ?? "");
            if (track is null or { IsEmpty: true }) _song = null;
            else if (_song?.Is(session, track) != true) _song = new Song(session, track);
            Changed?.Invoke(track is { IsEmpty: false } ? track : null, playing, app);
            LoadCover(track is { IsEmpty: false } ? props?.Thumbnail : null);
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

    /// <summary>
    /// Loads the picture on its own, so a slow one never delays the song or its genre. A newer request replaces it.
    /// Players often send the picture a moment after the title, so this also runs without a song change.
    /// </summary>
    private void LoadCover(Windows.Storage.Streams.IRandomAccessStreamReference? thumbnail) => _coverJob.Start(async ct =>
    {
        var cover = await ReadCoverAsync(thumbnail, ct);
        if (!ct.IsCancellationRequested) PublishCover(cover);
    });

    private void PublishCover(byte[]? cover)
    {
        if (cover is null ? _lastCover is null : _lastCover is not null && cover.AsSpan().SequenceEqual(_lastCover)) return;
        _lastCover = cover;
        CoverChanged?.Invoke(cover);
    }

    private static async Task<byte[]?> ReadCoverAsync(Windows.Storage.Streams.IRandomAccessStreamReference? thumbnail, CancellationToken ct)
    {
        if (thumbnail is null) return null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            using var source = await thumbnail.OpenReadAsync().AsTask(timeout.Token);
            if (source.Size is 0 or > MaxCoverBytes) return null;
            using var memory = new MemoryStream();
            await source.AsStreamForRead().CopyToAsync(memory, timeout.Token);
            return memory.ToArray();
        }
        catch (Exception)
        {
            return null; // The note icon is shown instead.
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
        _coverJob.Cancel();
        _refreshLock.Dispose();
    }
}
