using AutoEqualizer.Core.Personalization.Learning;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Personalization;
using Windows.Media.Devices;

namespace AutoEqualizer.Services;

/// <summary>Glue: song changes → genre lookup → state → Equalizer APO.</summary>
public sealed partial class AutoEqController : IDisposable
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
    private readonly DispatcherTimer _glideTimer;
    private readonly DispatcherTimer _volumeTimer;
    private readonly EqGlide _glide = new();
    private readonly System.Diagnostics.Stopwatch _glideClock = System.Diagnostics.Stopwatch.StartNew();
    private bool _hasWrittenApo;
    private Genre _glideGenre;
    private string _glideName = "";
    private double _glideExtraCut;
    private double _glideCeiling = double.PositiveInfinity;
    private IReadOnlyList<double>? _glideAppliedGains;
    private ParametricEq? _glideFilters;
    private readonly VolumeMemory _volume = new();
    private readonly OutputProfiles _profiles;
    private readonly LatestJob _outputCheck = new();
    private readonly LatestJob _sessionCheck = new();
    private readonly LatestJob _callCheck = new();
    private readonly DispatcherTimer _sessionTimer;
    private readonly DispatcherTimer _callTimer;
    private readonly DispatcherTimer _placeTimer;
    private string _player = "";
    private bool _watchingOutput;
    private bool _disposed;
    private bool _comparing;
    private bool _listening;
    private readonly DispatcherTimer _idleTimer;
    private double _boost; // How much of the low-volume boost is in use, 0 to 1.
    private CancellationTokenSource? _lookup;
    private bool _lookingUp;
    private readonly GenreChoices _choices;
    private Action? _undo;
    private string? _currentKey;
    private TrackInfo? _currentTrack;
    private readonly CallStateTracker _callTracker = new();
    private AudioContext? _callContext;
    private AudioContext? _spokenContext;
    private string? _statusBeforeCall;
    private string? _spokenSuppressedKey;
    private IReadOnlyList<GenreTag> _lastTags = [];

    internal Func<TimeSpan> GlideNow { get; set; }
    internal bool IsGlideActive => _glide.IsActive;
    internal bool HasUnappliedGlideTarget => _glide.HasUnappliedTarget;
    internal bool IsApplyRetryPending => _applyTimer.IsEnabled;
    internal void ApplyNowForTest(bool instant = false) => ApplyToApo(instant);
    internal void StepGlideForTest() => OnGlideTick();

    public AutoEqController(AppState state, Dispatcher ui, Settings settings)
        : this(state, ui, settings, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoEqualizer")) { }

    internal AutoEqController(AppState state, Dispatcher ui, Settings settings, string folder)
    {
        _state = state;
        _ui = ui;
        GlideNow = () => _glideClock.Elapsed;
        _glideTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(45), DispatcherPriority.Background,
            (_, _) => OnGlideTick(), ui) { IsEnabled = false };
        _sessionTimer = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background,
            (_, _) => RefreshSession(), ui) { IsEnabled = false };
        _callTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background,
            (_, _) => RefreshCallState(), ui) { IsEnabled = WatchesCalls };
        _placeTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Normal,
            (_, _) => CheckPlace(), ui) { IsEnabled = false };
        _silenceTimer = new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Background,
            (_, _) => ResetAdaptive(), ui) { IsEnabled = false };
        _idleTimer = new DispatcherTimer(SoundSession.IdleLimit, DispatcherPriority.Background,
            (_, _) => EndIdleSession(), ui) { IsEnabled = false };
        _settings = settings;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AutoEqualizer/0.1 (Windows desktop app)");

        _profiles = new OutputProfiles(Path.Combine(folder, "sound-profiles"), Path.Combine(folder, "learned-preferences"));
        Usual = new UsualStrengths(Path.Combine(folder, "usual-strengths.json"));
        _headphones = new HeadphoneOutputs(Path.Combine(folder, "headphones"));
        Learning.SoundChanged += (_, _) =>
        {
            if (!_selectingOutput) ApplyToApo();
        };
        var cache = Path.Combine(folder, "genre-cache.json");
        _choices = new GenreChoices(Path.Combine(folder, "genre-choices.json"));
        _state.GenrePresets = new GenrePresets(Path.Combine(folder, "genre-presets.json"));
        // Genre of the exact song from the free iTunes Search API. Not found means the user's Default preset.
        _resolver = new GenreResolver([new ITunesGenreSource(_http)], cache);
        _resolver.SourceFailed += (source, ex) => System.Diagnostics.Debug.WriteLine($"{source} failed: {ex.Message}");

        _memory = new SongMemory(Path.Combine(folder, "song-memory.json"));
        _state.RememberedSongs = _memory.Count;
        _blind = new BlindTests(Path.Combine(folder, "blind-tests.json"));
        SyncEasingTest();
        _presetStore = new CustomPresetStore(Path.Combine(folder, "presets.json"));
        foreach (var p in _presetStore.Load()) _state.Customs.Add(p);
        if (!_state.AutoMode) RestoreManualPick();

        // A change of song changes several things in a row: wait for the last one. ScheduleLiveApply is for dragging.
        _applyTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Input, (_, _) =>
        {
            _applyTimer!.Stop();
            ApplyToApo();
        }, ui) { IsEnabled = false };

        // One quick read a second, and only while the low-volume boost is on.
        _volumeTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            var volume = Volume;
            if (UpdateBoost()) ApplyToApo();
            else if (Volume != volume) LayersChanged?.Invoke(this, EventArgs.Empty);
        }, ui) { IsEnabled = _state.LowVolumeBoost };
        UpdateBoost();

        _state.PropertyChanged += OnStateChanged;
        _media.Changed += (track, playing, app) => _ui.BeginInvoke(() => OnMediaChanged(track, playing, app));
        _media.CoverChanged += bytes =>
        {
            var (cover, seed) = CoverImage.DecodeWithSeed(bytes);
            _ui.BeginInvoke(() =>
            {
                _state.Cover = cover;
                _state.CoverSeed = seed;
            });
        };
    }

    public ApoService Apo => _apo;

    public async Task StartAsync()
    {
        try
        {
            MediaDevice.DefaultAudioRenderDeviceChanged += OnOutputChanged;
            _watchingOutput = true;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Settings and Check again still refresh the output on demand.
        }
        CheckApo();
        RefreshCallState();
        try
        {
            await _media.StartAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            _state.Status = "Couldn't read Windows media information. Try restarting your player.";
        }
    }

    /// <summary>Re-checks Equalizer APO (after the user installs it or grants access) and applies the current preset.</summary>
    public void CheckApo()
    {
        RefreshOutput();
        _state.ApoState = _apo.Initialize();
        RefreshSession();
        if (_state.ApoState != ApoState.Ready) _state.Adaptive = false;
        ApplyToApo();
    }

    private void OnOutputChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args)
    {
        if (args.Role != AudioDeviceRole.Default) return;
        _ui.BeginInvoke(() =>
        {
            if (_disposed) return;
            // Don't wait for the device name and registry check before dropping the old volume.
            SelectOutput(OutputDevice.Unknown, resetVolume: true);
            RefreshOutput();
        });
    }

    public void RefreshOutput()
    {
        if (_disposed) return;
        _ = _outputCheck.Start(async ct =>
        {
            var device = await OutputProbe.ReadAsync(ct);
            await _ui.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || _disposed) return;
                SelectOutput(device, resetVolume: !_watchingOutput && device.EndpointId != _state.Output.EndpointId);
            });
        });
    }

    private void SelectOutput(OutputDevice device, bool resetVolume)
    {
        if (device == _state.Output && !resetVolume && !_profiles.LoadFailed && _profiles.Learning.Readable) return;
        var stopAdaptive = device.EndpointId != _state.Output.EndpointId || device.Status != OutputStatus.Registered;
        var restore = _profiles.IsCalibrating || _profiles.Intensity != null || _headphones.Current != null;
        // A global APO file would otherwise keep this correction after an undetected switch.
        _selectingOutput = true;
        try
        {
            if (!_profiles.Select(_watchingOutput ? device : OutputDevice.Unknown))
                _state.Status = "Couldn't load My Sound for this output. Using the base preset.";
            SelectHeadphones(_watchingOutput ? device : OutputDevice.Unknown);
            Usual.Select(_watchingOutput && device.Status == OutputStatus.Registered ? device.EndpointId : null, device.Name);
        }
        finally { _selectingOutput = false; }
        _state.PlayerOnDefaultOutput = false;
        _state.Output = device;
        SyncHeadphones();
        RefreshSession();
        _state.ProfileEnabled = _profiles.Enabled;
        _state.ProfileIntensity = _profiles.Intensity;
        if (resetVolume) _volume.Reset();
        var boostChanged = resetVolume && UpdateBoost();
        // ResetAdaptive can write a preset. It must already belong to the new endpoint.
        if (stopAdaptive) _state.Adaptive = false;
        if (stopAdaptive || boostChanged || restore || _profiles.Intensity != null || _headphones.Current != null || _state.InCall) ApplyToApo(instant: true);
    }

    public bool ProfileLoadFailed => _profiles.LoadFailed;
    internal bool CanEditProfile => !_disposed && _watchingOutput && _profiles.CanCalibrate && _state.ApoState == ApoState.Ready;
    public bool CanCalibrate => CanEditProfile && !_state.InCall;

    internal bool WatchingOutputForTesting { set => _watchingOutput = value; }
    internal void SelectOutputForTesting(OutputDevice device, bool resetVolume = false) => SelectOutput(device, resetVolume);
    internal void OnMediaChangedForTesting(TrackInfo? track, bool playing, string app) => OnMediaChanged(track, playing, app);
    internal Func<(TimeSpan Position, TimeSpan Duration)?>? TimelineForTesting { get; set; }

    /// <summary>Current playback position and duration for read-only display in Lounge Mode, or null when unavailable.</summary>
    internal (TimeSpan Position, TimeSpan Duration)? ReadTimeline() =>
        TimelineForTesting is not null ? TimelineForTesting() : _media.Timeline();

    private bool _selectingOutput;
    public LearningModel Learning => _profiles.Learning;

    /// <summary>How strong the user usually takes what Sound Assistant suggests.</summary>
    public UsualStrengths Usual { get; }

    /// <summary>The genre of what is playing, or of the preset it plays with. Null if it has none.</summary>
    public Genre? GenreInUse => LearnedGenre;

    /// <summary>The genre whose learned changes apply to what is playing. A draft in the editor already includes them.</summary>
    private Genre? LearnedGenre => _state.PreviewGains != null || _state.SpokenMode ? null
        : _state.ActiveCustom is { } custom ? custom.Source : _state.Genre;

    public Action<IReadOnlyList<double>>? BeginLearningEdit(Genre? genre, IReadOnlyList<double> gains)
    {
        if (!CanEditProfile || _profiles.BeginEdit(genre, gains) is not { } record) return null;
        return saved =>
        {
            if (CanEditProfile && !record(saved))
                _state.Status = "Preset saved. My Sound couldn't save this adjustment.";
        };
    }

    public PresetDraft Draft(Genre? genre, IReadOnlyList<double> gains) => _profiles.Draft(genre, gains);

    /// <summary>The sound in use, ready to edit.</summary>
    public PresetDraft DraftCurrent() => Draft(LearnedGenre, _state.Gains);

    private EqPreset CurrentPreset => new(LearnedGenre ?? _state.Genre, _state.Gains);

    // What was changed for the song goes with the basis it was given with.
    private (double[]? Basis, double Cut, ParametricEq? Filters) _heldBack;

    /// <summary>What plays without the session. The same array as the last time while nothing in it has changed.</summary>
    public double[] SessionBasis()
    {
        var basis = _profiles.SessionBasis(CurrentPreset, _boost, LearnedGenre.HasValue, EaseInUse, _state.AdjustmentInUse);
        var preset = EqPreset.Create(_state.Genre, basis);
        var filters = WithHeadphones(FixInUse);
        var cut = preset.PreampWith(filters) - PreampCeiling(preset, session: null);
        if (_heldBack.Basis is { } last && last.SequenceEqual(basis) && _heldBack.Cut == cut &&
            (_heldBack.Filters?.Filters ?? []).SequenceEqual(filters?.Filters ?? [])) return last;
        _heldBack = (basis, cut, filters);
        return basis;
    }

    internal void PrepareReadyForTest(string apoDir, OutputDevice? output = null)
    {
        _watchingOutput = true;
        _apo.UseConfigDirForTesting(apoDir);
        _state.ApoState = ApoState.Ready;
        SelectOutput(output ?? new OutputDevice(Guid.NewGuid(), "Test Headphones", OutputStatus.Registered), resetVolume: false);
    }

    public bool CompareSuggestion(double[] basis, double[] suggested, bool after)
    {
        if (!CanCalibrate) return false;
        BeginComparing();
        // Both curves already include My Sound and low-volume compensation.
        var original = EqPreset.Create(Genre.Flat, basis);
        var changed = EqPreset.Create(Genre.Flat, suggested);
        var (play, other) = after ? (changed, original) : (original, changed);
        // Both sides are as quiet as the eased sound that was playing, so only the tone changes.
        var (heldBack, filters) = ReferenceEquals(basis, _heldBack.Basis) ? (_heldBack.Cut, _heldBack.Filters) : (0, WithHeadphones(null));
        return PlayMatched((play, filters, play.PreampWith(filters) - heldBack), (other, filters, other.PreampWith(filters) - heldBack), "Sound assistant");
    }

    private void BeginComparing()
    {
        if (_comparing) return;
        _comparing = true;
        if (_state.Bypassed) _state.Bypassed = false;
        UpdateMonitor();
    }

    public void EndSuggestion()
    {
        if (!_comparing) return;
        _comparing = false;
        UpdateMonitor();
        ApplyToApo(instant: true);
    }

    /// <summary>How much quieter the music is while the microphone listens, in dB.</summary>
    internal const double ListeningCut = 20;

    /// <summary>Turns the music down while the user talks to Sound Assistant. Doesn't touch the Windows volume.</summary>
    public void SetListening(bool listening)
    {
        if (_listening == listening) return;
        _listening = listening;
        ApplyToApo();
        if (!listening) RefreshCallState();
    }

    /// <summary>Puts a suggestion on top of every preset until it ends. Auto stays as it is and nothing is saved.</summary>
    public void StartSession(SoundSession session)
    {
        ClearUndo();
        _state.Session = session;
        if (_state.Bypassed) _state.Bypassed = false;
        _state.Status = _state.AutoMode
            ? $"Session on: {session.Phrase}. Auto keeps changing the genre." : $"Session on: {session.Phrase}.";
    }

    public void EndSession()
    {
        if (_state.Session is not { } ended) return;
        ClearUndo();
        _state.Session = null;
        _state.Status = "Session ended.";
        OfferUndo(() => StartSession(ended));
    }

    /// <summary>The moment is over when nothing has played for a while, so the next one starts clean.</summary>
    internal void EndIdleSession()
    {
        if (_state.Session is null || _state.IsPlaying) return;
        _state.Session = null;
        _state.Status = $"Session ended after {SoundSession.IdleLimit.TotalMinutes:0} minutes without music.";
    }

    internal bool WaitingForMusic => _idleTimer.IsEnabled;

    private void RefreshIdle()
    {
        var waiting = _state.Session != null && !_state.IsPlaying;
        if (waiting != _idleTimer.IsEnabled) _idleTimer.IsEnabled = waiting;
    }

    private string PlusSession => _state.HasSession ? ", plus your session" : "";

    public void RemoveProfile(Guid confirmedOutput)
    {
        if (_disposed || !_profiles.Remove(confirmedOutput))
        {
            _state.Status = "Couldn't remove My Sound. Check the selected output and try again.";
            return;
        }
        _state.ProfileIntensity = null;
        _state.ProfileWaits = false;
        _state.ProfileCalibratedAt = null;
        _state.ProfileEnabled = false;
        _state.Status = "Removed My Sound for this output.";
        ApplyToApo();
    }

    /// <summary>The profile can't be read: keep its file as a copy and let the user calibrate again.</summary>
    public void StartOver(Guid confirmedOutput)
    {
        if (_disposed || !_profiles.StartOver(confirmedOutput))
        {
            _state.Status = "Couldn't start over. Check the selected output and try again.";
            return;
        }
        _state.ProfileWaits = _profiles.WaitsForCalibration;
        _state.ProfileCalibratedAt = OutdatedAmount;
        _state.ProfileEnabled = _profiles.Enabled;
        _state.ProfileIntensity = _profiles.Intensity;
        _state.Status = _profiles.Intensity.HasValue ? "My Sound could be read this time." : "You can calibrate this output again.";
        ApplyToApo();
    }

    public void SetProfilePlayback(bool enabled, double intensity)
    {
        if (!CanEditProfile || !_profiles.SetPlayback(enabled, intensity))
        {
            _state.Status = "Couldn't save My Sound changes. Previous settings kept.";
            return;
        }
        _state.ProfileWaits = _profiles.WaitsForCalibration;
        _state.ProfileCalibratedAt = OutdatedAmount;
        _state.ProfileEnabled = enabled;
        _state.ProfileIntensity = intensity;
        ApplyToApo();
    }

    /// <summary>The host displays a modal dialog and subscribes its Close to OutputChanged.</summary>
    public void RunCalibration(Action<OutputProfiles.Calibration> showDialog)
    {
        if (!CanCalibrate) return;
        var basis = EqPreset.Create(_state.Genre, _state.Gains.ToArray());
        var headphones = WithHeadphones(null);
        var session = _profiles.Begin(basis, _boost, (play, other) => !_disposed &&
            PlayMatched((play, headphones, play.PreampWith(headphones)), (other, headphones, other.PreampWith(headphones)), "My Sound"));
        if (_state.Bypassed) _state.Bypassed = false;
        UpdateMonitor();
        try
        {
            showDialog(session);
        }
        finally
        {
            session.Dispose();
            UpdateMonitor();
            _state.ProfileEnabled = _profiles.Enabled;
            _state.ProfileWaits = _profiles.WaitsForCalibration;
            _state.ProfileCalibratedAt = OutdatedAmount;
            _state.ProfileIntensity = _profiles.Intensity;
            if (!_disposed) ApplyToApo(instant: true);
        }
    }

    public void FixApoPermissions()
    {
        if (_apo.RequestWriteAccess()) CheckApo();
        else _state.Status = "Equalizer APO access wasn't granted.";
    }

    private void RefreshSession()
    {
        if (_disposed) return;
        var output = _state.Output;
        var player = _player;
        _sessionTimer.IsEnabled = _state.ApoState == ApoState.Ready && output.NeedsSetup &&
            _state.IsPlaying && player.Length > 0 && output.EndpointId.HasValue;
        if (!_sessionTimer.IsEnabled)
        {
            _sessionCheck.Cancel();
            _state.PlayerOnDefaultOutput = false;
            return;
        }
        _ = _sessionCheck.Start(async ct =>
        {
            bool active = OutputProbe.HasActiveSession(output.EndpointId!.Value, player);
            await _ui.InvokeAsync(() =>
            {
                if (!_disposed && !ct.IsCancellationRequested && output == _state.Output && _player == player)
                    _state.PlayerOnDefaultOutput = active;
            });
        });
    }

    /// <summary>The tests make up their calls, so the real ones on that computer must not mix in.</summary>
    internal bool IgnoresRealCallsForTesting { private get; set; }
    internal Func<AudioContext?> FindCallForTesting { private get; set; } = OutputProbe.FindActiveCallApp;

    private void RefreshCallState()
    {
        if (IgnoresRealCallsForTesting || _disposed || !WatchesCalls || (_listening && !_state.ListenToSongs)) return;
        _ = _callCheck.Start(async ct =>
        {
            var detected = await Task.Run(FindCallForTesting, ct);
            await _ui.InvokeAsync(() =>
            {
                if (_disposed || ct.IsCancellationRequested || !WatchesCalls || (_listening && !_state.ListenToSongs)) return;
                var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
                // While the user speaks to the app, the EQ waits but the song must not keep a call in its reading.
                if (_listening) PauseEarForCall(detected, now);
                else UpdateCallContext(detected, now);
            });
        });
    }

    internal void UpdateCallContext(AudioContext? detected, TimeSpan now)
    {
        PauseEarForCall(detected, now);
        if (!_state.PauseForCalls) return;
        var next = _callTracker.Update(detected, now);
        ApplyCallState(next, overridden: false);
    }

    /// <summary>Resumes normal EQ for the current call until it ends.</summary>
    public void OverrideCall()
    {
        if (!_state.InCall) return;
        // "Resume EQ" asks to hear the equalizer, not the original sound that A/B left on.
        _state.Bypassed = false;
        _callTracker.Override();
        ApplyCallState(_callTracker.Current, overridden: true);
    }

    private void ApplyCallState(AudioContext next, bool overridden)
    {
        var nextCall = next.Kind == AudioContextKind.Call ? next : null;
        if (_callContext == nextCall) return;
        var wasInCall = _callContext is not null;
        _callContext = nextCall;
        if (nextCall is not null && _comparing) _comparing = false;
        SyncAudioContext();
        if (nextCall is not null) _profiles.CancelCalibration();
        UpdateMonitor(applyOnReset: false);
        if (nextCall is not null)
        {
            if (!wasInCall) _statusBeforeCall = _state.Status;
            _state.Status = $"Paused for your call ({nextCall.Reason}). Music EQ resumes when it ends.";
        }
        else if (wasInCall)
        {
            _state.Status = overridden
                ? "Equalizer resumed for this call."
                : _state.Bypassed ? BypassStatusText
                : _spokenContext is not null
                    ? "Voice clarity active for spoken audio."
                    : _statusBeforeCall ?? "Call ended. Equalizer resumed.";
            _statusBeforeCall = null;
        }
        ApplyToApo(instant: true);
    }

    private void SyncAudioContext()
    {
        _state.AudioContext = _callContext
            ?? (_state.AutoMode && _state.VoiceModeForPodcasts ? _spokenContext : null)
            ?? AudioContext.None;
    }

    private void SetStatusUnlessInCall(string status)
    {
        if (_state.InCall) _statusBeforeCall = status;
        else _state.Status = status;
    }

    private bool TryApplySpokenStrong(TrackInfo track)
    {
        if (!_state.AutoMode || !_state.VoiceModeForPodcasts || _spokenSuppressedKey == track.CacheKey)
            return false;
        if (SpokenContentDetector.DetectStrong(track, _player) is not { } spoken)
            return false;
        ApplySpoken(spoken);
        return true;
    }

    private bool TryApplySpokenAfterLookup(TrackInfo track, IReadOnlyList<GenreTag>? tags)
    {
        if (!_state.AutoMode || !_state.VoiceModeForPodcasts || _spokenSuppressedKey == track.CacheKey)
            return false;
        if (SpokenContentDetector.DetectAfterLookup(track, _player, tags) is not { } spoken)
            return false;
        ApplySpoken(spoken);
        return true;
    }

    private void ApplySpoken(AudioContext spoken)
    {
        _spokenContext = spoken;
        SyncAudioContext();
        _state.GenreNotFound = false;
        SetStatusUnlessInCall("Voice clarity active for spoken audio.");
        ApplyToApo();
    }

    /// <summary>What <see cref="AppState.MusicSource"/> will be once the app has taken in the change.</summary>
    private string? _musicSource;

    private void OnMediaChanged(TrackInfo? track, bool playing, string app)
    {
        if (_disposed) return;
        _playing = playing && track is not null ? $"{app}\n{track.Title}\n{track.Artist}\n{track.Album}" : null;
        if (_playing is null || app != _player) _elsewhere = false; // Nobody knows yet.
        _musicSource = _elsewhere ? null : _playing;
        TakeIn(track, playing, app);
        PublishMusic();
    }

    private void TakeIn(TrackInfo? track, bool playing, string app)
    {
        var prevPlayer = _player;
        if (_player != app) _state.PlayerOnDefaultOutput = false;
        _player = app;
        _state.MeterPlayer = app;
        if (track?.CacheKey != _currentKey) Learning.Hide();
        if (_state.Adaptive && (track?.CacheKey != _currentKey || !playing)) ResetAdaptive();
        _state.IsPlaying = playing;
        RefreshSession();
        _state.HasTrack = track is not null;
        if (track is null)
        {
            _currentKey = null;
            _currentTrack = null;
            _spokenContext = null;
            _spokenSuppressedKey = null;
            _lastTags = [];
            SyncAudioContext();
            ClearUndo();
            _state.TrackTitle = "Nothing playing";
            _state.Artist = "Play a song in Spotify";
            _state.Album = "";
            RefreshEar();
            SetGenreKnown(false);
            return;
        }

        var sameKey = track.CacheKey == _currentKey;
        var samePlayer = string.Equals(app, prevPlayer, StringComparison.Ordinal);
        var sameAlbum = string.Equals(track.Album, _currentTrack?.Album, StringComparison.OrdinalIgnoreCase);
        if (sameKey && samePlayer && sameAlbum)
        {
            RefreshEar();
            return;
        }

        _currentKey = track.CacheKey;
        _currentTrack = track;
        _genreKnown = false;
        _spokenContext = null;
        if (!sameKey || !samePlayer) _spokenSuppressedKey = null;
        if (!sameKey)
        {
            _lastTags = [];
            ClearUndo();
        }
        SyncAudioContext();
        _state.TrackTitle = track.Title;
        _state.Artist = app == "Spotify" ? track.Artist : $"{track.Artist}  ·  {app}";
        _state.Album = track.Album;
        RefreshEar();

        StartLookup(track);
    }

    /// <summary>The online lookups never end, and nothing is sent.</summary>
    internal bool HoldsLookupsForTesting { private get; set; }

    private void StartLookup(TrackInfo track)
    {
        _lookup?.Cancel();
        _lookingUp = false;
        _genreKnown = false;
        if (_choices.For(track) is { } choice)
        {
            // The user already said what this is: nothing to look up.
            _spokenContext = null;
            SyncAudioContext();
            _state.DetectedGenre = choice.Genre;
            _state.GenreNotFound = false;
            if (_state.AutoMode)
            {
                SetStatusUnlessInCall($"Using {choice.Genre.DisplayName()}, the genre you chose for this {(choice.Scope == ChoiceScope.Song ? "song" : "artist")}{PlusSession}.");
                FollowDetected();
            }
            else SetStatusUnlessInCall(AutoOffStatus);
            SetGenreKnown(true);
            return;
        }
        if (TryApplySpokenStrong(track))
        {
            _state.DetectedGenre = null;
            SetGenreKnown(true);
            return;
        }
        if (!_state.OnlineLookup)
        {
            if (TryApplySpokenAfterLookup(track, tags: null))
            {
                _state.DetectedGenre = null;
                SetGenreKnown(true);
                return;
            }
            // Nothing leaves the PC: Auto uses Default for every song.
            _spokenContext = null;
            SyncAudioContext();
            _state.DetectedGenre = null;
            _state.GenreLookupFailed = false;
            _state.GenreNotFound = true;
            SetStatusUnlessInCall("Online lookup is off: nothing is sent. Auto uses Default for every song.");
            if (_state.AutoMode) FollowDetected();
            SetGenreKnown(true);
            return;
        }
        _lookup = new CancellationTokenSource();
        if (!HoldsLookupsForTesting) _ = LookUpAsync(track, _lookup.Token);
    }

    /// <summary>Forgets genres found so far; they are only stored on this PC.</summary>
    public void ClearGenreCache()
    {
        _resolver.ClearCache();
        _state.Status = "Genre cache cleared.";
    }

    private async Task LookUpAsync(TrackInfo track, CancellationToken ct)
    {
        _lookingUp = true;
        SetStatusUnlessInCall("Finding genre…");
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

        CompleteGenreLookup(track, result);
    }

    internal void CompleteGenreLookup(TrackInfo track, GenreResult result)
    {
        _lookingUp = false;
        _lastTags = result.Tags;
        _state.DetectedGenre = result.Genre;
        if (TryApplySpokenStrong(track) || TryApplySpokenAfterLookup(track, result.Tags))
        {
            SetGenreKnown(true);
            return;
        }

        _spokenContext = null;
        SyncAudioContext();
        _state.GenreLookupFailed = result.Failed;
        _state.GenreNotFound = result.Genre is null;
        SetStatusUnlessInCall(!_state.AutoMode ? AutoOffStatus : result.Genre is null
            ? result.Failed
                ? "Couldn't reach iTunes to find the genre. Using Default. Auto stays on and tries again on the next song."
                : "Genre not found on iTunes. Using Default. Auto stays on and switches again on the next song."
            : $"{result.Genre.Value.DisplayName()} ({result.Describe()}){PlusSession}");
        if (_state.AutoMode) FollowDetected();
        SetGenreKnown(true);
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

        _spokenSuppressedKey = _currentKey;
        _spokenContext = null;
        SyncAudioContext();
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
        _state.AdjustmentDone = AdjustmentDone.None;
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
            System.Diagnostics.Debug.WriteLine(ex);
            _state.Status = "Couldn't save your change. Check disk space and folder permissions.";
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
        _spokenSuppressedKey = _currentKey;
        _spokenContext = null;
        SyncAudioContext();
        _state.AutoMode = false;
        _state.ActiveCustom = null;
        _state.Genre = genre;
        _state.Status = $"Manual preset: {genre.DisplayName()}. Turn Auto on to follow the music again.";
    }

    /// <summary>Use one of the user's presets. Auto turns off.</summary>
    public void PickCustom(CustomPreset preset)
    {
        ClearUndo();
        _spokenSuppressedKey = _currentKey;
        _spokenContext = null;
        SyncAudioContext();
        _state.AutoMode = false;
        _state.ActiveCustom = preset;
        _state.Status = $"Using your preset \"{preset.Name}\". Turn Auto on to follow the music again.";
    }

    public string SuggestName() => CustomPresetStore.NextName(_state.Customs);

    /// <summary>Saves a new preset (original null) or replaces an existing one, then switches to it.
    /// Default keeps its name and doesn't turn Auto off, since Auto falls back to it.</summary>
    public string? SaveCustom(CustomPreset? original, string name, IReadOnlyList<double> gains, Genre? learnedFrom = null)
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

        var preset = new CustomPreset(name, gains.ToArray(), original?.LearnedFrom ?? learnedFrom?.ToString());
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
            System.Diagnostics.Debug.WriteLine(ex);
            _state.Status = SaveFailed;
            return false;
        }
    }

    /// <summary>True when bypass cannot be toggled because a call, an edit, calibration, comparison, or APO setup owns audio output.</summary>
    public bool IsBusyForBypass => !_state.CanBypass || _disposed || _comparing || _profiles.IsCalibrating;

    /// <summary>True when a call, a modal edit, comparison, calibration, or voice turn owns audio output so quick voice should wait.</summary>
    internal bool AssistantOpen { get; set; }
    internal bool QuickVoiceActive { get; set; }
    public bool IsBusyForQuickVoice => _state.InCall || AssistantOpen || _disposed || _comparing || _profiles.IsCalibrating || _listening || _state.PreviewGains != null;

    /// <summary>Toggles instant A/B bypass so the user can compare the original sound against AutoEqualizer.</summary>
    public bool ToggleBypass() => SetBypass(!_state.Bypassed);

    /// <summary>Turns instant A/B bypass on or off. Returns false when bypass is rejected or unchanged.</summary>
    public bool SetBypass(bool bypassed)
    {
        if (IsBusyForBypass) return false;
        if (_state.Bypassed == bypassed) return false;
        // Do not confirm a shortcut or queue a delayed switch if the file is locked.
        if (!TrySwitchPlayback(bypassed))
        {
            _state.Status = ApoErrorPrefix + "couldn't switch A/B. Try again.";
            return false;
        }
        _state.Bypassed = bypassed;
        return true;
    }

    private string BypassStatusText => _state.TrueBypass
        ? "True bypass (0 dB) — not level-matched. Select A/B to resume."
        : "Bypassed — hearing level-matched original sound. Select A/B to resume.";

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.IsPlaying):
            case nameof(AppState.Session):
                RefreshIdle();
                break;
            case nameof(AppState.Ear):
            case nameof(AppState.Genre):
            case nameof(AppState.ActiveCustom):
            case nameof(AppState.DetectedGenre):
            case nameof(AppState.GenreNotFound):
            case nameof(AppState.GenreLookupFailed):
            case nameof(AppState.GenrePresets):
            case nameof(AppState.SpokenMode):
            case nameof(AppState.SuggestEasing):
            case nameof(AppState.EaseAutomatically):
                // What was just saved or reset was another preset.
                if (e.PropertyName is nameof(AppState.Genre) or nameof(AppState.ActiveCustom) && _state.AdjustmentDone != AdjustmentDone.None) ClearUndo();
                RefreshFit();
                break;
            case nameof(AppState.RememberSongs):
                RefreshMemory();
                break;
            case nameof(AppState.Adaptive):
                UpdateMonitor();
                break;
            case nameof(AppState.PreviewGains):
                if (_state.PreviewGains != null && _state.Bypassed) _state.Bypassed = false;
                if (_state.Adaptive && (_monitor != null || _state.PreviewGains == null)) UpdateMonitor();
                break;
            case nameof(AppState.Gains):
            case nameof(AppState.Adjustment):
                if (_adjustingLive || _state.PreviewGains != null)
                {
                    ScheduleLiveApply();
                    break;
                }
                _applyLive = false;
                _applyTimer.Stop();
                _applyTimer.Interval = TimeSpan.FromMilliseconds(80);
                _applyTimer.Start();
                break;
            case nameof(AppState.Bypassed):
                if (_state.Adaptive) UpdateMonitor();
                LayersChanged?.Invoke(this, EventArgs.Empty);
                SetStatusUnlessInCall(_state.Bypassed ? BypassStatusText : "Equalizer active again.");
                break;
            case nameof(AppState.TrueBypass):
                if (_state.Bypassed)
                {
                    ApplyToApo(instant: true);
                    SetStatusUnlessInCall(BypassStatusText);
                }
                break;
            case nameof(AppState.SmoothTransitions):
                if (!_state.SmoothTransitions && _glide.IsActive) ApplyToApo(instant: true);
                break;
            case nameof(AppState.AutoMode):
                RefreshFit();
                ClearUndo();
                if (!_state.AutoMode)
                {
                    _spokenContext = null;
                    SyncAudioContext();
                    SetStatusUnlessInCall(AutoOffStatus);
                }
                else
                {
                    _spokenSuppressedKey = null;
                    if (_currentTrack is { } playing) StartLookup(playing); // Remembered, so usually instant.
                    else FollowDetected();
                }
                break;
            case nameof(AppState.ListenToSongs):
                WatchCalls();
                RefreshEar();
                break;
            case nameof(AppState.LowVolumeBoost):
                _volumeTimer.IsEnabled = _state.LowVolumeBoost;
                RefreshBoostForOutput();
                break;
            case nameof(AppState.OnlineLookup):
                if (_currentTrack is { } track) StartLookup(track);
                break;
            case nameof(AppState.PauseForCalls):
                WatchCalls();
                if (!_state.PauseForCalls)
                {
                    _callTracker.Reset();
                    ApplyCallState(AudioContext.None, overridden: false);
                }
                break;
            case nameof(AppState.VoiceModeForPodcasts):
                if (_state.VoiceModeForPodcasts)
                {
                    if (_currentTrack is { } spokenCandidate && _state.AutoMode && _choices.For(spokenCandidate) is null)
                    {
                        var applied = TryApplySpokenStrong(spokenCandidate)
                            || (!_lookingUp && TryApplySpokenAfterLookup(spokenCandidate, _lastTags.Count > 0 ? _lastTags : null));
                        if (!applied) ApplyToApo();
                    }
                }
                else if (_spokenContext is not null)
                {
                    _spokenContext = null;
                    SyncAudioContext();
                    if (_state.AutoMode && _currentTrack is { } current) StartLookup(current);
                    else ApplyToApo();
                }
                break;
        }
    }

    private void RefreshBoostForOutput()
    {
        _volume.Reset();
        if (UpdateBoost()) ApplyToApo();
    }

    /// <summary>Works out the low-volume boost again. True if it changed.</summary>
    private bool UpdateBoost()
    {
        if (_state.LowVolumeBoost) Volume = _volume.Update(SystemVolume.Read());
        var boost = _state.LowVolumeBoost ? LowVolumeBoost.AmountFor(Volume) : 0;
        if (boost == _boost) return false;
        _boost = boost;
        return true;
    }

    /// <summary>The ten bands that play. The filters of <see cref="FixInUse"/> go on top.</summary>
    private IReadOnlyList<SoundLayer> ActiveLayers() =>
        _profiles.Stack(CurrentPreset, _boost, LearnedGenre.HasValue, _state.SessionInUse, EaseInUse, adjustment: _state.AdjustmentInUse);

    /// <summary>What shapes the sound now, in the order it's applied. The last one's gains are what plays.</summary>
    public IReadOnlyList<SoundLayer> Layers()
    {
        if (_state.InCall || _state.Bypassed)
        {
            var flat = DefaultPresets.For(Genre.Flat).Gains;
            return [new SoundLayer(SoundLayerKind.Preset, flat, flat)];
        }
        return _profiles.Stack(CurrentPreset, _boost, LearnedGenre.HasValue, _state.SessionInUse, HidesEase ? null : EaseInUse, FixInUse, _state.AdjustmentInUse);
    }

    /// <summary><see cref="Layers"/> or <see cref="Volume"/> may be different now.</summary>
    public event EventHandler? LayersChanged;

    /// <summary>Windows volume, from 0 to 1. Only read while the low-volume boost is on.</summary>
    public double Volume { get; private set; } = 1;

    /// <summary>Why the preset in use is the one playing.</summary>
    public string PresetReason
    {
        get
        {
            if (_state.InCall || _state.SpokenMode) return _state.AudioContextDetail;
            var edited = _state.ActiveCustom is null && _state.GenrePresets.IsEdited(_state.Genre) ? ", with your edits" : "";
            if (!_state.AutoMode) return "Picked by you. Auto is off" + edited;
            if (!_state.HasTrack) return "Nothing is playing";
            if (_lookingUp) return "Finding this song's genre…";
            if (_state.GenreNotFound) return !_state.OnlineLookup ? "Online lookup is off"
                : _state.GenreLookupFailed ? "Couldn't reach iTunes" : "No genre found on iTunes";
            return CurrentChoice switch
            {
                { Scope: ChoiceScope.Song } => "You chose this genre for the song",
                { Scope: ChoiceScope.Artist } => "You chose this genre for the artist",
                _ => "Genre found on iTunes",
            } + edited;
        }
    }

    private const string ApoErrorPrefix = "Couldn't update Equalizer APO: ";

    private int _applyFailures;

    /// <summary>
    /// The highest pre-amp for the sound in use. What is lowered for a song leaves room that the pre-amp would use to play
    /// everything else louder, so it stays where it was before.
    /// </summary>
    /// <param name="mayFix">There may be a change for the song on top of this sound.</param>
    private double PreampCeiling(EqPreset active, SoundSession? session, bool mayFix = false) =>
        PreampCeiling(active, _headphones.Current?.Filters, session, mayFix);

    private double PreampCeiling(EqPreset active, ParametricEq? headphones, SoundSession? session, bool mayFix = false)
    {
        if (EaseInUse is null && FixInUse is null && !mayFix) return active.PreampWith(headphones);
        var before = _profiles.Stack(CurrentPreset, _boost, LearnedGenre.HasValue, session, adjustment: _state.AdjustmentInUse)[^1].After;
        return Math.Min(active.PreampWith(WithHeadphones(headphones, mayFix ? null : FixInUse)), new EqPreset(_state.Genre, before).PreampWith(headphones));
    }

    /// <summary>The gains to show as what plays, or null if the preset says it all.</summary>
    private IReadOnlyList<double>? Shown(EqPreset preset)
    {
        var gains = HidesEase && EaseInUse is { } ease ? preset.Gains.Zip(ease, (gain, change) => gain - change).ToArray() : preset.Gains;
        return FixInUse is { } fix ? fix.AtBands(gains)
            : _profiles.Intensity.HasValue || _state.Adaptive || _state.AdjustmentInUse != null || _state.SessionInUse != null || (EaseInUse != null && !HidesEase) ? gains : null;
    }

    /// <summary>What was eased is a pick of a blind test that isn't over, so nothing on screen may show it.</summary>
    private bool HidesEase => _state.Easing?.Blind == true;

    private bool TrySwitchPlayback(bool bypass)
    {
        var active = new EqPreset(_state.Genre, ActiveLayers()[^1].After);
        var preset = bypass ? DefaultPresets.For(Genre.Flat) : _correction.Apply(active);
        var filters = WithHeadphones(FixInUse);
        var ceiling = PreampCeiling(active, _state.SessionInUse);
        var match = Math.Max(0, preset.LoudnessChange + preset.Preamp - (active.LoudnessWith(filters) + ceiling));
        var listening = _listening ? ListeningCut : 0;
        var written = bypass && _state.TrueBypass
            ? _apo.ApplyBypass("Bypass (0 dB)", listening)
            : _apo.Apply(preset, bypass ? "A/B original (level-matched)" : PlayingName,
                listening + (bypass ? match : Math.Max(0, preset.PreampWith(filters) - ceiling)), bypass ? null : filters);
        if (!written) return false;
        _applyTimer.Stop();
        _glideTimer.Stop();
        _glide.Snap(preset.Gains);
        _hasWrittenApo = true;
        _state.AppliedGains = bypass ? preset.Gains : Shown(preset);
        ClearApplyFailure();
        return true;
    }

    /// <param name="over">Also while something is compared.</param>
    private void ApplyToApo(bool instant = false, bool over = false)
    {
        if (_disposed) return;
        LayersChanged?.Invoke(this, EventArgs.Empty);
        if ((!over && (_comparing || _profiles.IsCalibrating)) || _state.ApoState != ApoState.Ready)
        {
            _glideTimer.Stop();
            return;
        }
        _applyTimer.Stop();
        var live = _applyLive;
        _applyLive = false;
        _lastApply = Environment.TickCount64;

        // A call comes first. A/B stays remembered and returns when the call ends.
        if (_state.InCall)
        {
            WriteNow(VoiceMode.CallBypassPreset, "Call bypass", _listening ? ListeningCut : 0, appliedGains: null);
            return;
        }

        if (_state.Bypassed)
        {
            if (!TrySwitchPlayback(true)) ScheduleApplyRetry();
            return;
        }

        var basis = new EqPreset(_state.Genre, ActiveLayers()[^1].After);
        var preset = _correction.Apply(basis);
        // A cut must never raise the preamp to make up for lost energy.
        var filters = WithHeadphones(FixInUse);
        var ceiling = PreampCeiling(basis, _state.SessionInUse);
        var extraCut = Math.Max(0, preset.PreampWith(filters) - ceiling);
        if (_listening) extraCut += ListeningCut;
        var appliedGains = Shown(preset);

        var snap = instant || (!_glide.IsActive && _glide.HasUnappliedTarget) || !_state.SmoothTransitions || _state.PreviewGains != null || live || _listening || !_hasWrittenApo || _applyFailures > 0;
        if (snap)
        {
            WriteNow(preset, PlayingName, extraCut, appliedGains, filters);
            return;
        }

        _glideGenre = _state.Genre;
        _glideName = PlayingName;
        // Each step has its own pre-amp, so what easing holds back is worked out on the way.
        _glideExtraCut = Math.Max(0, preset.PreampWith(filters) - basis.PreampWith(filters));
        _glideCeiling = EaseInUse is null && FixInUse is null ? double.PositiveInfinity : ceiling;
        _glideFilters = filters; // From the first step: only the bands glide.
        _glideAppliedGains = appliedGains;
        if (!_glide.Start(preset.Gains, GlideNow()))
        {
            WriteNow(preset, PlayingName, extraCut, appliedGains, filters);
            return;
        }

        if (!_glideTimer.IsEnabled) _glideTimer.Start();
    }

    private string PlayingName => _state.SpokenMode ? "Voice clarity" : _state.GenreName;

    /// <summary>Writes a preset at once, without a glide, and retries if the file is in use.</summary>
    private void WriteNow(EqPreset preset, string name, double extraCut, IReadOnlyList<double>? appliedGains,
        ParametricEq? filters = null)
    {
        _glideTimer.Stop();
        _glide.Snap(preset.Gains, committed: false);
        if (!_apo.Apply(preset, name, extraCut, filters))
        {
            ScheduleApplyRetry();
            return;
        }
        _glide.Commit(preset.Gains);
        _hasWrittenApo = true;
        _state.AppliedGains = appliedGains;
        ClearApplyFailure();
    }

    private void OnGlideTick()
    {
        if (_disposed || _comparing || _profiles.IsCalibrating || _state.ApoState != ApoState.Ready || _state.Bypassed || _state.InCall)
        {
            _glideTimer.Stop();
            return;
        }

        var shouldWrite = _glide.Step(GlideNow(), out var gains);
        if (!_glide.IsActive) _glideTimer.Stop();

        if (shouldWrite)
        {
            var step = new EqPreset(_glideGenre, gains);
            if (_apo.Apply(step, _glideName, Math.Max(_glideExtraCut, step.PreampWith(_glideFilters) - _glideCeiling), _glideFilters))
            {
                _glide.Commit(gains);
                _hasWrittenApo = true;
                ClearApplyFailure();
                if (!_glide.IsActive && !_glide.HasUnappliedTarget)
                    _state.AppliedGains = _glideAppliedGains;
            }
            else if (!_glide.IsActive && _glide.HasUnappliedTarget)
            {
                ScheduleApplyRetry();
            }
        }
        else if (!_glide.IsActive && !_glide.HasUnappliedTarget)
        {
            _state.AppliedGains = _glideAppliedGains;
        }
    }

    private void ClearApplyFailure()
    {
        _applyFailures = 0;
        if (_state.Status.StartsWith(ApoErrorPrefix, StringComparison.Ordinal))
            _state.Status = "Equalizer APO updated."; // Don't leave a stale error on screen.
    }

    private void ScheduleApplyRetry()
    {
        // The old preset is still intact. Try again shortly; only report it if it keeps failing.
        if (++_applyFailures < 5)
        {
            _applyTimer.Stop();
            _applyTimer.Interval = TimeSpan.FromMilliseconds(250);
            _applyTimer.Start();
            return;
        }
        _applyTimer.Stop();
        _applyFailures = 0;
        System.Diagnostics.Debug.WriteLine(_apo.LastError);
        _state.Status = ApoErrorPrefix + "check write access in Settings.";
    }

    /// <summary>
    /// Leave the plain preset in APO when the app stops following volume and output changes.
    /// </summary>
    private void RemoveTemporaryEffects(bool pendingApply)
    {
        _glideTimer.Stop();
        var pendingWrite = _glide.IsActive || _glide.HasUnappliedTarget || pendingApply || _applyTimer.IsEnabled || _state.Bypassed || _applyFailures > 0;
        if ((!pendingWrite && _boost == 0 && !_comparing && !_listening && !_state.HasSession && _state.Adjustment == null && _state.Easing == null && _state.Fix == null && !_state.HasAudioContext && _profiles.Intensity == null && _headphones.Current == null && !_profiles.IsCalibrating && _correction == default)
            || _state.ApoState != ApoState.Ready) return;
        _boost = 0;
        var baseGains = (IReadOnlyList<double>?)_state.ActiveCustom?.Gains ?? _state.GenrePresets.GainsFor(_state.Genre);
        var preset = EqPreset.Create(_state.Genre, baseGains.ToArray());
        // The file can be in use for a moment. This is the last chance to write it, so wait up to half a second.
        for (var attempt = 0; attempt < 10 && !_apo.Apply(preset, _state.GenreName); attempt++) Thread.Sleep(50);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var pendingApply = _applyTimer.IsEnabled;
        _silenceTimer.Stop();
        _glideTimer.Stop();
        _monitor?.Dispose();
        _monitor = null;
        StopEar();
        if (_watchingOutput) MediaDevice.DefaultAudioRenderDeviceChanged -= OnOutputChanged;
        _outputCheck.Cancel();
        _sessionCheck.Cancel();
        _callCheck.Cancel();
        _sessionTimer.Stop();
        _callTimer.Stop();
        _placeTimer.Stop();
        _idleTimer.Stop();
        _volumeTimer.Stop();
        _applyTimer.Stop();
        RemoveTemporaryEffects(pendingApply);
        _lookup?.Cancel();
        _media.Dispose();
        _http.Dispose();
    }
}
