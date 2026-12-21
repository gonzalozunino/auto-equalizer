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

    public AutoEqController(AppState state, Dispatcher ui, Settings settings)
    {
        _state = state;
        _ui = ui;
        _settings = settings;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AutoEqualizer/0.1 (Windows desktop app)");

        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AutoEqualizer", "genre-cache.json");
        // Genre of the exact song from the free iTunes Search API. Not found means a flat EQ.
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
            _state.TrackTitle = "Nothing playing";
            _state.Artist = "Play a song in Spotify";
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
            ? "Genre not found, EQ flat"
            : $"{result.Genre.Value.DisplayName()} ({result.Describe()})";
        if (_state.AutoMode) _state.Genre = _state.DetectedGenre.Value;
    }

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

    /// <summary>Saves a new preset (original null) or replaces an existing one, then switches to it.</summary>
    public string? SaveCustom(CustomPreset? original, string name, IReadOnlyList<double> gains)
    {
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
        var wasActive = ReferenceEquals(_state.ActiveCustom, preset);
        _state.Customs.Remove(preset);
        PersistCustoms();
        if (wasActive)
        {
            _state.AutoMode = true; // Goes back to following the music.
            _state.ActiveCustom = null;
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
                _applyTimer.Start();
                break;
            case nameof(AppState.AutoMode) when _state.AutoMode:
                _state.ActiveCustom = null;
                if (_state.DetectedGenre is { } g) _state.Genre = g;
                break;
        }
    }

    private void ApplyToApo()
    {
        if (_state.ApoState != ApoState.Ready) return;
        var preset = EqPreset.Create(_state.Genre, _state.Gains.ToArray());
        if (!_apo.Apply(preset, _state.GenreName))
            _state.Status = $"Couldn't update Equalizer APO: {_apo.LastError}";
    }

    public void Dispose()
    {
        _lookup?.Cancel();
        _media.Dispose();
        _http.Dispose();
    }
}
