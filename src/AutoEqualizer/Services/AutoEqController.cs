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
    private readonly DispatcherTimer _volumeTimer;
    private readonly VolumeMemory _volume = new();
    private double _boost; // How much of the low-volume boost is in use, 0 to 1.
    private CancellationTokenSource? _lookup;
    private readonly GenreChoices _choices;
    private Action? _undo;
    private string? _currentKey;
    private TrackInfo? _currentTrack;

    public AutoEqController(AppState state, Dispatcher ui, Settings settings)
    {
        _state = state;
        _ui = ui;
        _settings = settings;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AutoEqualizer/0.1 (Windows desktop app)");

        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoEqualizer");
        var cache = Path.Combine(folder, "genre-cache.json");
        _choices = new GenreChoices(Path.Combine(folder, "genre-choices.json"));
        _state.GenrePresets = new GenrePresets(Path.Combine(folder, "genre-presets.json"));
        // Genre of the exact song from the free iTunes Search API. Not found means the user's Default preset.
        _resolver = new GenreResolver([new ITunesGenreSource(_http)], cache);
        _resolver.SourceFailed += (source, ex) => System.Diagnostics.Debug.WriteLine($"{source} failed: {ex.Message}");

        _presetStore = new CustomPresetStore(Path.Combine(folder, "presets.json"));
        foreach (var p in _presetStore.Load()) _state.Customs.Add(p);
        if (!_state.AutoMode) RestoreManualPick();

        // Dragging a slider changes the sound many times a second; write to Equalizer APO at most ~12 times a second.
        _applyTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Background, (_, _) =>
        {
            _applyTimer!.Stop();
            ApplyToApo();
        }, ui) { IsEnabled = false };

        // One quick read a second, and only while the low-volume boost is on.
        _volumeTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            if (UpdateBoost()) ApplyToApo();
        }, ui) { IsEnabled = _state.LowVolumeBoost };
        UpdateBoost();

        _state.PropertyChanged += OnStateChanged;
        _media.Changed += (track, playing, app) => _ui.BeginInvoke(() => OnMediaChanged(track, playing, app));
        _media.CoverChanged += bytes =>
        {
            var cover = CoverImage.Decode(bytes);
            _ui.BeginInvoke(() => _state.Cover = cover);
        };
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
        _state.HasTrack = track is not null;
        if (track is null)
        {
            _currentKey = null;
            _currentTrack = null;
            ClearUndo();
            _state.TrackTitle = "Nothing playing";
            _state.Artist = "Play a song in Spotify";
            return;
        }

        if (track.CacheKey == _currentKey) return;
        _currentKey = track.CacheKey;
        _currentTrack = track;
        ClearUndo();
        _state.TrackTitle = track.Title;
        _state.Artist = app == "Spotify" ? track.Artist : $"{track.Artist}  ·  {app}";

        StartLookup(track);
    }

    private void StartLookup(TrackInfo track)
    {
        _lookup?.Cancel();
        if (_choices.For(track) is { } choice)
        {
            // The user already said what this is: nothing to look up.
            _state.DetectedGenre = choice.Genre;
            _state.GenreNotFound = false;
            if (_state.AutoMode)
            {
                _state.Status = $"Using {choice.Genre.DisplayName()}, the genre you chose for this {(choice.Scope == ChoiceScope.Song ? "song" : "artist")}.";
                FollowDetected();
            }
            else _state.Status = AutoOffStatus;
            return;
        }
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
        _state.Status = !_state.AutoMode ? AutoOffStatus : result.Genre is null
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

    private const string AutoOffStatus = "Auto is off. Turn it on to follow the music again.";

    /// <summary>The genre remembered for exactly the playing song, or for exactly its artist.</summary>
    public GenreChoice? ChoiceFor(ChoiceScope scope) => _currentTrack is { } track ? _choices.For(track, scope) : null;

    /// <summary>The remembered genre in effect: the song's own, else its artist's.</summary>
    public GenreChoice? CurrentChoice => _currentTrack is { } track ? _choices.For(track) : null;

    /// <summary>
    /// Changes the genre of the playing song or its artist and uses it now. Auto turns off until the user turns it
    /// back on; from then on, Auto uses the remembered genre whenever that song or artist plays.
    /// </summary>
    public void ChooseGenre(Genre genre, ChoiceScope scope)
    {
        if (_currentTrack is not { } track) return;
        var undo = CaptureUndo(track);
        if (!TrySave(() => _choices.Set(track, genre, scope))) return;

        _state.AutoMode = false;
        _state.ActiveCustom = null;
        _state.Genre = genre;
        StartLookup(track);
        var saved = _choices.For(track)!.Scope == ChoiceScope.Artist ? track.PrimaryArtist : "this song";
        _state.Status = $"{genre.DisplayName()} saved for {saved}. Auto is off until you turn it on.";
        OfferUndo(undo);
    }

    /// <summary>Forgets the genre set for the playing song or for its artist, not both. Doesn't turn Auto on or off.</summary>
    public void ForgetChoice(ChoiceScope scope)
    {
        if (_currentTrack is not { } track) return;
        var undo = CaptureUndo(track);
        if (!TrySave(() => _choices.Forget(track, scope))) return;
        StartLookup(track);
        if (!_state.AutoMode) _state.Status = $"Your choice for {(scope == ChoiceScope.Song ? "this song" : track.PrimaryArtist)} was forgotten. Auto is still off.";
        OfferUndo(undo);
    }

    public void Undo()
    {
        var undo = _undo;
        ClearUndo();
        undo?.Invoke();
    }

    private Action CaptureUndo(TrackInfo track)
    {
        var restoreChoices = _choices.Snapshot();
        var (auto, custom, genre) = (_state.AutoMode, _state.ActiveCustom, _state.Genre);
        return () =>
        {
            if (!TrySave(restoreChoices)) return;
            _state.Genre = genre;
            _state.ActiveCustom = custom;
            if (_state.AutoMode == auto) StartLookup(track);
            else _state.AutoMode = auto; // Looks the song up again too.
        };
    }

    private void OfferUndo(Action undo)
    {
        _undo = undo;
        _state.CanUndo = true;
    }

    public void ClearUndo()
    {
        _undo = null;
        _state.CanUndo = false;
    }

    private bool TrySave(Action save)
    {
        try
        {
            save();
            return true;
        }
        catch (Exception ex)
        {
            _state.Status = $"Couldn't save your change: {ex.Message}";
            return false;
        }
    }

    /// <summary>Saves the user's sound for a genre. Auto stays as it is. False if it couldn't be saved.</summary>
    public bool SaveGenrePreset(Genre genre, IReadOnlyList<double> gains)
    {
        if (!TrySave(() => _state.GenrePresets.Set(genre, gains))) return false;
        _state.OnGenrePresetsChanged();
        _state.Status = $"Saved {genre.DisplayName()}.";
        return true;
    }

    /// <summary>Auto was off when the app closed: go back to the preset that was in use.</summary>
    private void RestoreManualPick()
    {
        if (Enum.TryParse<Genre>(_settings.ManualGenre, out var genre) && Enum.IsDefined(genre)) _state.Genre = genre;
        if (_settings.ManualPreset is { } name)
            _state.ActiveCustom = _state.Customs.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Use a genre preset by hand. Auto turns off so the choice sticks.</summary>
    public void PickGenre(Genre genre)
    {
        ClearUndo();
        _state.AutoMode = false;
        _state.ActiveCustom = null;
        _state.Genre = genre;
        _state.Status = $"Manual preset: {genre.DisplayName()}. Turn Auto on to follow the music again.";
    }

    /// <summary>Use one of the user's presets. Auto turns off.</summary>
    public void PickCustom(CustomPreset preset)
    {
        ClearUndo();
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
            if (!PersistCustoms(_state.Customs.Select(p => ReferenceEquals(p, original) ? updated : p))) return SaveFailed;
            _state.Customs[_state.Customs.IndexOf(original)] = updated;
            if (ReferenceEquals(_state.ActiveCustom, original)) _state.ActiveCustom = updated;
            _state.Status = "Saved Default. It plays whenever a song has no genre.";
            return null;
        }

        name = name.Trim();
        if (name.Length == 0) return "Give the preset a name.";
        if (_state.Customs.Any(p => !ReferenceEquals(p, original) && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            return $"You already have a preset called \"{name}\".";

        var preset = new CustomPreset(name, gains.ToArray());
        var index = original is null ? -1 : _state.Customs.IndexOf(original);
        var next = _state.Customs.ToList();
        if (index >= 0) next[index] = preset; else next.Add(preset);
        if (!PersistCustoms(next)) return SaveFailed;
        if (index >= 0) _state.Customs[index] = preset; else _state.Customs.Add(preset);
        PickCustom(preset);
        return null;
    }

    public void DeleteCustom(CustomPreset preset)
    {
        if (preset.IsDefault) return; // Auto needs it when no genre is found.
        var wasActive = ReferenceEquals(_state.ActiveCustom, preset);
        if (!PersistCustoms(_state.Customs.Where(p => !ReferenceEquals(p, preset)))) return;
        _state.Customs.Remove(preset);
        if (wasActive)
        {
            _state.ActiveCustom = null;
            _state.AutoMode = true; // Goes back to following the music.
        }
        _state.Status = $"Deleted \"{preset.Name}\"";
    }

    private const string SaveFailed = "Couldn't save your presets to disk.";

    /// <summary>Writes the list to disk. Call it before changing the list in use, so a failure changes nothing.</summary>
    private bool PersistCustoms(IEnumerable<CustomPreset> presets)
    {
        try
        {
            _presetStore.Save(presets);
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
            case nameof(AppState.AutoMode):
                ClearUndo();
                if (!_state.AutoMode) _state.Status = AutoOffStatus;
                else if (_currentTrack is { } playing) StartLookup(playing); // Remembered, so usually instant.
                else FollowDetected();
                break;
            case nameof(AppState.LowVolumeBoost):
                _volumeTimer.IsEnabled = _state.LowVolumeBoost;
                if (UpdateBoost()) ApplyToApo();
                break;
            case nameof(AppState.OnlineLookup):
                if (_currentTrack is { } track) StartLookup(track);
                break;
        }
    }

    /// <summary>Works out the low-volume boost again. True if it changed.</summary>
    private bool UpdateBoost()
    {
        var boost = _state.LowVolumeBoost ? LowVolumeBoost.AmountFor(_volume.Update(SystemVolume.Read())) : 0;
        if (boost == _boost) return false;
        _boost = boost;
        return true;
    }

    private const string ApoErrorPrefix = "Couldn't update Equalizer APO: ";

    private int _applyFailures;

    private void ApplyToApo()
    {
        if (_state.ApoState != ApoState.Ready) return;
        var preset = EqPreset.Create(_state.Genre, LowVolumeBoost.Apply(_state.Gains, _boost));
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

    /// <summary>
    /// Leaves the plain preset in Equalizer APO, which keeps playing it after the app closes: with nobody following the
    /// volume, a boost meant for quiet listening would stay on when it goes up. The app adds it again if it keeps running.
    /// </summary>
    public void RemoveBoost()
    {
        if (_boost == 0 || _state.ApoState != ApoState.Ready) return;
        _boost = 0;
        var preset = EqPreset.Create(_state.Genre, _state.Gains.ToArray());
        // The file can be in use for a moment. This is the last chance to write it, so wait up to half a second.
        for (var attempt = 0; attempt < 10 && !_apo.Apply(preset, _state.GenreName); attempt++) Thread.Sleep(50);
    }

    public void Dispose()
    {
        _volumeTimer.Stop();
        _applyTimer.Stop();
        RemoveBoost();
        _lookup?.Cancel();
        _media.Dispose();
        _http.Dispose();
    }
}
