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
        // Genre comes from the exact song's Last.fm tags. No tags with a genre means a flat EQ.
        var lastFm = new LastFmGenreSource(_http, () => string.IsNullOrWhiteSpace(_settings.LastFmApiKey) ? BuiltInLastFmKey : _settings.LastFmApiKey);
        _resolver = new GenreResolver([lastFm], cache);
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
            ? "No genre tag on Last.fm, EQ flat"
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
