using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using AutoEqualizer.Core;

namespace AutoEqualizer.Services;

/// <summary>Glue: song changes → genre lookup → state → Equalizer APO.</summary>
public sealed class AutoEqController : IDisposable
{
    private readonly AppState _state;
    private readonly Dispatcher _ui;
    private readonly MediaWatcher _media = new();
    private readonly ApoService _apo = new();
    private readonly GenreResolver _resolver;
    private readonly HttpClient _http;
    private readonly Settings _settings;
    private readonly ProtectedTokenStore _tokens = new();
    private SpotifyAuth? _spotify;
    private CancellationTokenSource? _lookup;
    private string? _currentKey;

    public AutoEqController(AppState state, Dispatcher ui, Settings settings)
    {
        _state = state;
        _ui = ui;
        _settings = settings;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AutoEqualizer/0.1 (Windows desktop app)");

        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AutoEqualizer", "genre-cache.json");
        if (!string.IsNullOrWhiteSpace(settings.SpotifyClientId))
            _spotify = new SpotifyAuth(_http, settings.SpotifyClientId, _tokens);
        _state.SpotifyConnected = _spotify?.IsConnected == true;

        // First the exact song's tags on Last.fm. If they don't name a genre, fall back to the artist level:
        // Spotify's artist genres combined with MusicBrainz (free, no account).
        var lastFm = new LastFmGenreSource(_http, () => string.IsNullOrWhiteSpace(_settings.LastFmApiKey) ? BuiltInLastFmKey : _settings.LastFmApiKey);
        var spotifySource = new SpotifyGenreSource(_http, ct => _spotify is { } s ? s.GetAccessTokenAsync(ct) : Task.FromResult<string?>(null));
        _resolver = new GenreResolver([[lastFm], [spotifySource, new MusicBrainzGenreSource(_http)]], cache);
        _resolver.SourceFailed += (source, ex) => System.Diagnostics.Debug.WriteLine($"{source} failed: {ex.Message}");

        _state.PropertyChanged += OnStateChanged;
        _media.Changed += (track, playing, app) => _ui.BeginInvoke(() => OnMediaChanged(track, playing, app));
    }

    public ApoService Apo => _apo;

    private static readonly string? BuiltInLastFmKey = typeof(AutoEqController).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .OfType<System.Reflection.AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "LastFmApiKey")?.Value is { Length: > 0 } k ? k : null;

    public async Task StartAsync()
    {
        CheckApo();
        try
        {
            await _media.StartAsync();
        }
        catch (Exception ex)
        {
            _state.Status = $"Couldn't read Windows media info: {ex.Message}";
        }
    }

    /// <summary>Re-checks Equalizer APO (after the user installs it or grants access) and applies the current preset.</summary>
    public void CheckApo()
    {
        _state.ApoState = _apo.Initialize();
        ApplyToApo();
    }

    public void FixApoPermissions()
    {
        if (_apo.RequestWriteAccess()) CheckApo();
        else _state.Status = "Equalizer APO access wasn't granted.";
    }

    public string? SpotifyClientId => _settings.SpotifyClientId;

    /// <summary>Saves the Client ID and opens the Spotify login page in the browser.</summary>
    public async Task ConnectSpotifyAsync(string clientId)
    {
        clientId = clientId.Trim();
        if (clientId.Length < 16)
        {
            _state.Status = "That doesn't look like a Spotify Client ID.";
            return;
        }
        _settings.SpotifyClientId = clientId;
        _settings.Save();
        _spotify = new SpotifyAuth(_http, clientId, _tokens);
        _state.Status = "Waiting for you to approve in the browser…";
        try
        {
            await _spotify.ConnectAsync(url =>
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }),
                CancellationToken.None);
            _state.SpotifyConnected = true;
            _state.Status = "Spotify connected";
            _currentKey = null; // Look the current song up again with Spotify's genres.
        }
        catch (Exception ex)
        {
            _state.SpotifyConnected = false;
            _state.Status = $"Spotify connection failed: {ex.Message}";
        }
    }

    public void DisconnectSpotify()
    {
        _spotify?.Disconnect();
        _state.SpotifyConnected = false;
        _state.Status = "Spotify disconnected";
    }

    private void OnMediaChanged(TrackInfo? track, bool playing, string app)
    {
        _state.IsPlaying = playing;
        if (track is null)
        {
            _currentKey = null;
            _state.TrackTitle = "Nothing playing";
            _state.Artist = "Start a song in Spotify";
            return;
        }

        if (track.CacheKey == _currentKey) return;
        _currentKey = track.CacheKey;
        _state.TrackTitle = track.Title;
        _state.Artist = app == "Spotify" ? track.Artist : $"{track.Artist}  ·  {app}";

        _lookup?.Cancel();
        _lookup = new CancellationTokenSource();
        _ = LookUpAsync(track, _lookup.Token);
    }

    private async Task LookUpAsync(TrackInfo track, CancellationToken ct)
    {
        _state.Status = "Finding genre…";
        GenreResult result;
        try
        {
            result = await _resolver.ResolveAsync(track, ct);
        }
        catch (OperationCanceledException)
        {
            return; // A newer song took over.
        }
        if (ct.IsCancellationRequested) return;

        _state.DetectedGenre = result.Genre ?? Genre.Flat;
        _state.Status = result.Genre is null
            ? "Genre not found, using Flat"
            : $"{result.Genre.Value.DisplayName()} ({result.Describe()})";
        if (_state.AutoMode) _state.Genre = _state.DetectedGenre.Value;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.Genre):
                ApplyToApo();
                break;
            case nameof(AppState.AutoMode) when _state.AutoMode && _state.DetectedGenre is { } g:
                _state.Genre = g;
                break;
        }
    }

    private void ApplyToApo()
    {
        if (_state.ApoState != ApoState.Ready) return;
        if (!_apo.Apply(DefaultPresets.For(_state.Genre)))
            _state.Status = $"Couldn't update Equalizer APO: {_apo.LastError}";
    }

    public void Dispose()
    {
        _lookup?.Cancel();
        _media.Dispose();
        _http.Dispose();
    }
}
