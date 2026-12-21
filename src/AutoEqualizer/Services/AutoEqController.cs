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
    private readonly CustomPresetStore _presetStore;
    private readonly DispatcherTimer _applyTimer;
    private CancellationTokenSource? _lookup;
    private string? _currentKey;
    private TrackInfo? _currentTrack;

    public AutoEqController(AppState state, Dispatcher ui, Settings settings)
    {
        _state = state;
        _ui = ui;
        _settings = settings;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AutoEqualizer/0.1 (Windows desktop app)");

        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AutoEqualizer", "genre-cache.json");
        // Genre of the exact song from the free iTunes Search API. Not found means the user's Default preset.
        _resolver = new GenreResolver([new ITunesGenreSource(_http)], cache);
        _resolver.SourceFailed += (source, ex) => System.Diagnostics.Debug.WriteLine($"{source} failed: {ex.Message}");

        _presetStore = new CustomPresetStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AutoEqualizer", "presets.json"));
        foreach (var p in _presetStore.Load()) _state.Customs.Add(p);

        // Dragging a slider changes the sound many times a second; write to Equalizer APO at most ~12 times a second.
        _applyTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Background, (_, _) =>
        {
            _applyTimer!.Stop();
            ApplyToApo();
        }, ui) { IsEnabled = false };

        _state.PropertyChanged += OnStateChanged;
        _media.Changed += (track, playing, app) => _ui.BeginInvoke(() => OnMediaChanged(track, playing, app));
    }

    public ApoService Apo => _apo;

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
            _currentTrack = null;
            _state.TrackTitle = "Nothing playing";
            _state.Artist = "Play a song in Spotify";
            return;
        }

        if (track.CacheKey == _currentKey) return;
        _currentKey = track.CacheKey;
        _currentTrack = track;
        _state.TrackTitle = track.Title;
        _state.Artist = app == "Spotify" ? track.Artist : $"{track.Artist}  ·  {app}";

        StartLookup(track);
    }

    private void StartLookup(TrackInfo track)
    {
        _lookup?.Cancel();
        if (!_state.OnlineLookup)
        {
            // Nothing leaves the PC: Auto uses Default for every song.
            _state.DetectedGenre = null;
            _state.GenreNotFound = true;
            _state.Status = "Online lookup is off: nothing is sent. Auto uses Default for every song.";
            if (_state.AutoMode) FollowDetected();
            return;
        }
        _lookup = new CancellationTokenSource();
        _ = LookUpAsync(track, _lookup.Token);
    }

    /// <summary>Forgets genres found so far; they are only stored on this PC.</summary>
    public void ClearGenreCache()
    {
        _resolver.ClearCache();
        _state.Status = "Genre cache cleared.";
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

        _state.DetectedGenre = result.Genre;
        _state.GenreNotFound = result.Genre is null;
        _state.Status = result.Genre is null
            ? "Genre not found on iTunes. Using Default. Auto stays on and switches again on the next song."
            : $"{result.Genre.Value.DisplayName()} ({result.Describe()})";
        if (_state.AutoMode) FollowDetected();
    }

    /// <summary>Auto mode: the detected genre's preset, or the Default preset when no genre was found.</summary>
    private void FollowDetected()
    {
        if (_state.GenreNotFound)
        {
            _state.ActiveCustom = DefaultPreset;
            return;
        }
        _state.ActiveCustom = null;
        if (_state.DetectedGenre is { } g) _state.Genre = g;
    }

    private CustomPreset DefaultPreset => _state.Customs.First(p => p.IsDefault);

    /// <summary>Use a genre preset by hand. Auto turns off so the choice sticks.</summary>
    public void PickGenre(Genre genre)
    {
        _state.AutoMode = false;
        _state.ActiveCustom = null;
        _state.Genre = genre;
        _state.Status = $"Manual preset: {genre.DisplayName()}. Turn Auto on to follow the music again.";
    }

    /// <summary>Use one of the user's presets. Auto turns off.</summary>
    public void PickCustom(CustomPreset preset)
    {
        _state.AutoMode = false;
        _state.ActiveCustom = preset;
        _state.Status = $"Using your preset \"{preset.Name}\". Turn Auto on to follow the music again.";
    }

    public string SuggestName() => CustomPresetStore.NextName(_state.Customs);

    /// <summary>Saves a new preset (original null) or replaces an existing one, then switches to it.
    /// Default keeps its name and doesn't turn Auto off, since Auto falls back to it.</summary>
    public string? SaveCustom(CustomPreset? original, string name, IReadOnlyList<double> gains)
    {
        if (original is { IsDefault: true })
        {
            var updated = original with { Gains = gains.ToArray() };
            _state.Customs[_state.Customs.IndexOf(original)] = updated;
            if (ReferenceEquals(_state.ActiveCustom, original)) _state.ActiveCustom = updated;
            if (!PersistCustoms()) return "Couldn't save your presets to disk.";
            _state.Status = "Saved Default. It plays whenever a song has no genre.";
            return null;
        }

        name = name.Trim();
        if (name.Length == 0) return "Give the preset a name.";
        if (_state.Customs.Any(p => !ReferenceEquals(p, original) && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            return $"You already have a preset called \"{name}\".";

        var preset = new CustomPreset(name, gains.ToArray());
        var index = original is null ? -1 : _state.Customs.IndexOf(original);
        if (index >= 0) _state.Customs[index] = preset; else _state.Customs.Add(preset);
        if (!PersistCustoms()) return "Couldn't save your presets to disk.";
        PickCustom(preset);
        return null;
    }

    public void DeleteCustom(CustomPreset preset)
    {
        if (preset.IsDefault) return; // Auto needs it when no genre is found.
        var wasActive = ReferenceEquals(_state.ActiveCustom, preset);
        _state.Customs.Remove(preset);
        PersistCustoms();
        if (wasActive)
        {
            _state.ActiveCustom = null;
            _state.AutoMode = true; // Goes back to following the music.
        }
        _state.Status = $"Deleted \"{preset.Name}\"";
    }

    private bool PersistCustoms()
    {
        try
        {
            _presetStore.Save(_state.Customs);
            return true;
        }
        catch (Exception ex)
        {
            _state.Status = $"Couldn't save presets: {ex.Message}";
            return false;
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.Gains):
                _applyTimer.Stop();
                _applyTimer.Interval = TimeSpan.FromMilliseconds(80);
                _applyTimer.Start();
                break;
            case nameof(AppState.AutoMode) when _state.AutoMode:
                FollowDetected();
                break;
            case nameof(AppState.OnlineLookup):
                if (_currentTrack is { } track) StartLookup(track);
                break;
        }
    }

    private const string ApoErrorPrefix = "Couldn't update Equalizer APO: ";

    private int _applyFailures;

    private void ApplyToApo()
    {
        if (_state.ApoState != ApoState.Ready) return;
        var preset = EqPreset.Create(_state.Genre, _state.Gains.ToArray());
        if (_apo.Apply(preset, _state.GenreName))
        {
            _applyFailures = 0;
            if (_state.Status.StartsWith(ApoErrorPrefix, StringComparison.Ordinal))
                _state.Status = "Equalizer APO updated."; // Don't leave a stale error on screen.
            return;
        }
        // The old preset is still intact. Try again shortly; only report it if it keeps failing.
        if (++_applyFailures < 5)
        {
            _applyTimer.Stop();
            _applyTimer.Interval = TimeSpan.FromMilliseconds(250);
            _applyTimer.Start();
            return;
        }
        _applyFailures = 0;
        _state.Status = $"{ApoErrorPrefix}{_apo.LastError}";
    }

    public void Dispose()
    {
        _lookup?.Cancel();
        _media.Dispose();
        _http.Dispose();
    }
}
