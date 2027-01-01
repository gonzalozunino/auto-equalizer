using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Themes;

namespace AutoEqualizer.Services;

public enum AdjustmentDone { None, Saved, Reset }

/// <summary>Shared, observable state that every window binds to.</summary>
public sealed class AppState : INotifyPropertyChanged
{
    private Genre _genre = Genre.Flat;
    private string _trackTitle = "Nothing playing";
    private string _artist = "Play a song in Spotify";
    private string _album = "";
    private bool _isPlaying;
    private string? _musicSource;
    private bool _musicElsewhere;
    private bool _playerOnDefaultOutput;
    private bool _autoMode = true;
    private string _status = "Ready";
    private bool _overlayVisible;
    private bool _loungeMode;
    private bool _overlayClickThrough;
    private double _overlayOpacity = 0.5;
    private bool _lowVolumeBoost;
    private bool _adaptive;
    private string _adaptiveStatus = "Off";
    private Genre? _detectedGenre;
    private bool _genreNotFound;
    private bool _genreLookupFailed;
    private bool _onlineLookup = true;
    private ApoState _apoState = ApoState.NotInstalled;
    private OutputDevice _output = OutputDevice.Unknown;
    private double? _profileIntensity;
    private bool _profileEnabled;
    private bool _showDnaComparison = true;
    private IReadOnlyList<double>? _appliedGains;
    private CustomPreset? _activeCustom;
    private IReadOnlyList<double>? _previewGains;
    private ImageSource? _cover;
    private AlbumColorSeed? _coverSeed;
    private VisualTheme _theme = VisualTheme.Graphite;
    private AppearanceMode _appearance = AppearanceMode.System;
    private bool _albumTint;
    private MotionMode _motion = MotionMode.Full;
    private bool _hasTrack;
    private bool _canUndo;
    private SoundSession? _session;
    private EqAdjustment? _adjustment;
    private AdjustmentDone _adjustmentDone;
    private bool _smoothTransitions;
    private bool _bypassHotkey;
    private bool _voiceHotkey;
    private bool _trueBypass;
    private string? _hotkeyWarning;
    private bool _bypassed;
    private bool _quickVoiceListening;
    private bool _pauseForCalls;
    private bool _voiceModeForPodcasts;
    private AudioContext _audioContext = AudioContext.None;
    private bool _listenToSongs;
    private SongEar _ear = new(EarStatus.Off);
    private bool _suggestEasing = true;
    private BlindTest _easingTest = new([], BlindRules.Automate);
    private bool _canEaseAutomatically, _easeAutomatically;
    private bool _rememberSongs = true;
    private int _rememberedSongs;
    private SongFit _fit = SongFit.None;
    private SongFit? _easing;
    private SongFix? _songFix;
    private HeadphoneSetting? _headphones;
    private HeadphoneModel? _headphoneOffer;
    private bool _profileWaits;
    private double? _profileCalibratedAt;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Genre Genre
    {
        get => _genre;
        set
        {
            if (Set(ref _genre, value)) OnSoundChanged();
        }
    }

    /// <summary>The user's own preset in use, or null when a genre preset is in use.</summary>
    public CustomPreset? ActiveCustom
    {
        get => _activeCustom;
        set
        {
            if (Set(ref _activeCustom, value)) OnSoundChanged();
        }
    }

    /// <summary>Gains being edited in the preset editor; heard and shown live until saved or cancelled.</summary>
    public IReadOnlyList<double>? PreviewGains
    {
        get => _previewGains;
        set
        {
            var editing = _previewGains is not null;
            _previewGains = value;
            OnPropertyChanged();
            if (editing != value is not null) OnPropertyChanged(nameof(CanBypass));
            OnSoundChanged();
        }
    }

    /// <summary>Name shown in the genre pill and overlay: the custom preset's name, or the genre.</summary>
    public string GenreName => _activeCustom?.Name ?? _genre.DisplayName();

    public IReadOnlyList<double> Gains =>
        _previewGains
        ?? (SpokenMode ? VoiceMode.VoicePreset.Gains : null)
        ?? (IReadOnlyList<double>?)_activeCustom?.Gains
        ?? GenrePresets.GainsFor(_genre);

    /// <summary>What Sound Assistant adds on top of every preset until it ends, or null.</summary>
    public SoundSession? Session
    {
        get => _session;
        set
        {
            if (!Set(ref _session, value)) return;
            OnPropertyChanged(nameof(HasSession));
            OnPropertyChanged(nameof(ShowOverlayContext));
            OnPropertyChanged(nameof(ShowOverlaySession));
            OnSoundChanged();
        }
    }

    public bool HasSession => _session != null;

    /// <summary>The session, unless a preset is being edited: the editor plays only what it shows.</summary>
    public SoundSession? SessionInUse => _previewGains == null ? _session : null;

    /// <summary>What the user moved on the curve. It stays on top of every preset until Reset, or null.</summary>
    public EqAdjustment? Adjustment
    {
        get => _adjustment;
        set
        {
            if (!Set(ref _adjustment, value)) return;
            OnPropertyChanged(nameof(SessionGains));
            OnAdjustmentChanged();
        }
    }

    /// <summary>The adjustment, unless a preset is being edited or speech plays with its own sound.</summary>
    public EqAdjustment? AdjustmentInUse => _previewGains is null && !SpokenMode ? _adjustment : null;

    public bool HasAdjustment => AdjustmentInUse is not null;

    /// <summary>The preset in use with the adjustment and nothing else, or null without one.</summary>
    public IReadOnlyList<double>? AdjustedGains => AdjustmentInUse?.Apply(Gains);

    /// <summary>The original sound of the preset in use, where Reset goes: as shipped, or as saved if the user made it.</summary>
    public IReadOnlyList<double> DefaultGains =>
        _previewGains is not null || SpokenMode ? Gains
        : _activeCustom is null ? DefaultPresets.For(_genre).Gains
        : _activeCustom.IsDefault ? CustomPreset.NewDefault().Gains
        : _activeCustom.Gains;

    /// <summary>The curve can be moved now: not during a call, with speech or while editing a preset.</summary>
    public bool CanAdjust => _previewGains is null && !HasAudioContext;

    /// <summary>What plays isn't the preset's original sound, because of the adjustment or of an edit saved in it.</summary>
    public bool CanReset => CanAdjust && (HasAdjustment || !DefaultGains.SequenceEqual(Gains));

    public bool CanSaveAdjustment => CanAdjust && HasAdjustment;
    public string SaveAdjustmentText => $"Save to {GenreName}";

    /// <summary>What was just done with the adjustment, while it can be undone.</summary>
    public AdjustmentDone AdjustmentDone
    {
        get => _adjustmentDone;
        set
        {
            if (Set(ref _adjustmentDone, value)) OnAdjustmentChanged();
        }
    }

    public bool CanUndoAdjustment => CanAdjust && _adjustmentDone != AdjustmentDone.None;

    /// <summary>There's something to say about the adjustment or to do with it.</summary>
    public bool ShowAdjustment => CanReset || CanUndoAdjustment;

    public string AdjustmentText => !ShowAdjustment ? ""
        : HasAdjustment ? "Your adjustment stays on with every song"
        : _adjustmentDone == AdjustmentDone.Saved ? $"Saved to {GenreName}"
        : _adjustmentDone == AdjustmentDone.Reset ? HasOwnDefault ? $"{GenreName} is back to its default" : $"{GenreName} is back to how you saved it"
        : $"{GenreName} has your saved changes";

    /// <summary>The same for the overlay, which has little room.</summary>
    public string AdjustmentLabel => !ShowAdjustment ? ""
        : HasAdjustment ? "Adjusted"
        : _adjustmentDone == AdjustmentDone.Saved ? "Saved"
        : _adjustmentDone == AdjustmentDone.Reset ? HasOwnDefault ? "Back to default" : "Back to saved"
        : "Your version";

    private bool HasOwnDefault => _activeCustom is null or { IsDefault: true };

    /// <summary>A session or a call matters more in the overlay's only line.</summary>
    public bool ShowOverlayAdjustment => ShowAdjustment && !ShowOverlaySession && !ShowOverlayContext;
    public bool ShowOverlayOutput => !ShowAdjustment && !ShowOverlaySession && !ShowOverlayContext;

    private void OnAdjustmentChanged()
    {
        OnPropertyChanged(nameof(HasAdjustment));
        OnPropertyChanged(nameof(AdjustedGains));
        OnPropertyChanged(nameof(DefaultGains));
        OnPropertyChanged(nameof(CanAdjust));
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(CanSaveAdjustment));
        OnPropertyChanged(nameof(SaveAdjustmentText));
        OnPropertyChanged(nameof(CanUndoAdjustment));
        OnPropertyChanged(nameof(ShowAdjustment));
        OnPropertyChanged(nameof(AdjustmentText));
        OnPropertyChanged(nameof(AdjustmentLabel));
        OnPropertyChanged(nameof(ShowOverlayAdjustment));
        OnPropertyChanged(nameof(ShowOverlayOutput));
    }

    /// <summary>
    /// The preset in use, eased for the song, adjusted by the user and with the session on top. <see cref="AppliedGains"/> also has this output's
    /// own changes.
    /// </summary>
    public IReadOnlyList<double> SessionGains
    {
        get
        {
            var gains = _previewGains is null && _easing is { Blind: false, Ease: { } ease } ? Gains.Zip(ease.Change, (gain, change) => gain + change).ToArray() : Gains;
            gains = AdjustmentInUse?.Apply(gains) ?? gains;
            gains = SessionInUse?.Apply(gains) ?? gains;
            return _previewGains is null && _songFix is { } fix ? fix.AtBands(gains) : gains;
        }
    }

    /// <summary>The sound of each genre, with the user's edits. Set once at startup.</summary>
    public GenrePresets GenrePresets { get; set; } = new();

    /// <summary>A genre's sound was edited: windows redraw its card, and the new sound is applied if it's in use.</summary>
    public void OnGenrePresetsChanged()
    {
        OnPropertyChanged(nameof(GenrePresets));
        OnSoundChanged();
    }

    public ObservableCollection<CustomPreset> Customs { get; } = [];

    private void OnSoundChanged()
    {
        OnPropertyChanged(nameof(GenreName));
        OnPropertyChanged(nameof(Gains));
        OnPropertyChanged(nameof(SessionGains));
        OnAdjustmentChanged();
    }

    public string TrackTitle { get => _trackTitle; set => Set(ref _trackTitle, value); }

    public string Artist { get => _artist; set => Set(ref _artist, value); }

    /// <summary>Album title reported by the player, or empty when unavailable.</summary>
    public string Album { get => _album; set => Set(ref _album, value); }

    /// <summary>The song's cover as sent by the player, or null to show the note icon.</summary>
    public ImageSource? Cover { get => _cover; set => Set(ref _cover, value); }

    /// <summary>Dominant perceptual color extracted locally from <see cref="Cover"/> for optional Album Glow tinting.</summary>
    public AlbumColorSeed? CoverSeed { get => _coverSeed; set => Set(ref _coverSeed, value); }

    /// <summary>Visual workspace theme: Studio Graphite, Warm Silver, or Pressing.</summary>
    public VisualTheme Theme { get => _theme; set => Set(ref _theme, value); }

    /// <summary>Surface polarity: System (follows Windows), Light, or Dark.</summary>
    public AppearanceMode Appearance { get => _appearance; set => Set(ref _appearance, value); }

    /// <summary>Optional Album Glow artwork tint modifier. Off by default.</summary>
    public bool AlbumTint { get => _albumTint; set => Set(ref _albumTint, value); }

    /// <summary>Decorative motion level: Full, Reduced, or Off.</summary>
    public MotionMode Motion { get => _motion; set => Set(ref _motion, value); }

    /// <summary>A song is loaded in a player, so its genre can be changed.</summary>
    public bool HasTrack { get => _hasTrack; set => Set(ref _hasTrack, value); }

    /// <summary>The last genre change can still be undone; shows Undo beside the status.</summary>
    public bool CanUndo { get => _canUndo; set => Set(ref _canUndo, value); }

    internal AutoEqualizer.Core.Listening.SongListener? SpectrumSource { get; set; }
    private string _meterPlayer = "";
    internal string MeterPlayer { get => _meterPlayer; set => Set(ref _meterPlayer, value); }
    public bool IsPlaying { get => _isPlaying; set => Set(ref _isPlaying, value); }

    /// <summary>
    /// The song that sounds and the player it sounds in, or null while nothing does here. It changes last, once, when everything
    /// else already says the same. The title alone doesn't tell one song from another.
    /// </summary>
    public string? MusicSource { get => _musicSource; set => Set(ref _musicSource, value); }

    /// <summary>
    /// A song plays, but not on this output: Spotify can play on another device and still say here that it's playing. Only
    /// known while something is compared.
    /// </summary>
    public bool MusicElsewhere { get => _musicElsewhere; set => Set(ref _musicElsewhere, value); }

    /// <summary>When on, the genre follows the playing song. When off, the user's manual pick sticks.</summary>
    public bool AutoMode
    {
        get => _autoMode;
        set
        {
            if (Set(ref _autoMode, value)) OnPropertyChanged(nameof(ShowNotFound));
        }
    }

    public string Status { get => _status; set => Set(ref _status, value); }

    /// <summary>The genre found for the playing song, even when a manual pick is active.</summary>
    public Genre? DetectedGenre { get => _detectedGenre; set => Set(ref _detectedGenre, value); }

    /// <summary>The last lookup found no genre for the playing song, so Auto falls back to the Default preset.</summary>
    public bool GenreNotFound
    {
        get => _genreNotFound;
        set
        {
            if (Set(ref _genreNotFound, value)) OnPropertyChanged(nameof(ShowNotFound));
        }
    }

    /// <summary>iTunes couldn't be asked, so nobody knows whether the song has a genre. Only with <see cref="GenreNotFound"/>.</summary>
    public bool GenreLookupFailed
    {
        get => _genreLookupFailed;
        set
        {
            if (Set(ref _genreLookupFailed, value)) OnPropertyChanged(nameof(NotFoundText));
        }
    }

    public string NotFoundText => _genreLookupFailed
        ? "Couldn't reach iTunes. Click Default to choose a genre."
        : "Genre not found. Click Default to choose one.";

    /// <summary>When off, nothing is sent over the network and Auto uses Default for every song.</summary>
    public bool OnlineLookup
    {
        get => _onlineLookup;
        set
        {
            if (Set(ref _onlineLookup, value)) OnPropertyChanged(nameof(ShowNotFoundText));
        }
    }

    /// <summary>Auto is using Default because no genre was found: drives the message and the amber highlight.</summary>
    public bool ShowNotFound => _genreNotFound && _autoMode && !SpokenMode && !InCall;

    /// <summary>With the online lookup off this is how every song plays, and the status line already says so.</summary>
    public bool ShowNotFoundText => ShowNotFound && _onlineLookup;

    public ApoState ApoState
    {
        get => _apoState;
        set
        {
            if (!Set(ref _apoState, value)) return;
            OnPropertyChanged(nameof(ApoNeedsAttention));
            OnPropertyChanged(nameof(CanBypass));
        }
    }

    public OutputDevice Output
    {
        get => _output;
        set
        {
            if (Set(ref _output, value)) OnPropertyChanged(nameof(ApoNeedsAttention));
        }
    }

    public bool PlayerOnDefaultOutput
    {
        get => _playerOnDefaultOutput;
        set
        {
            if (Set(ref _playerOnDefaultOutput, value)) OnPropertyChanged(nameof(ApoNeedsAttention));
        }
    }

    public bool ApoNeedsAttention => _apoState != ApoState.Ready || (Output.NeedsSetup && PlayerOnDefaultOutput);

    public double? ProfileIntensity { get => _profileIntensity; set => Set(ref _profileIntensity, value); }
    public bool ProfileEnabled { get => _profileEnabled; set => Set(ref _profileEnabled, value); }
    /// <summary>My Sound is on, but it was calibrated with another headphone correction than the one in use, or with none.</summary>
    public bool ProfileWaits { get => _profileWaits; set => Set(ref _profileWaits, value); }

    /// <summary>
    /// The amount of the headphone correction, from 0 to 1, that My Sound was calibrated with, when the one in use sounds clearly
    /// different. Null when there's nothing to recommend.
    /// </summary>
    public double? ProfileCalibratedAt { get => _profileCalibratedAt; set => Set(ref _profileCalibratedAt, value); }

    /// <summary>The headphone correction chosen for this output, on or off, or null.</summary>
    public HeadphoneSetting? Headphones { get => _headphones; set => Set(ref _headphones, value); }

    /// <summary>These headphones were recognized and there's a correction to try, until the user answers.</summary>
    public HeadphoneModel? HeadphoneOffer { get => _headphoneOffer; set => Set(ref _headphoneOffer, value); }

    public bool ShowDnaComparison { get => _showDnaComparison; set => Set(ref _showDnaComparison, value); }
    public IReadOnlyList<double>? AppliedGains { get => _appliedGains; set => Set(ref _appliedGains, value); }

    /// <summary>Overlay mode: the whole app shrinks to a small always-on-top panel.</summary>
    public bool OverlayVisible { get => _overlayVisible; set => Set(ref _overlayVisible, value); }

    /// <summary>Lounge mode: calm distraction-free listening room view inside the main window.</summary>
    public bool LoungeMode { get => _loungeMode; set => Set(ref _loungeMode, value); }

    /// <summary>When on, the overlay ignores the mouse so it can sit over games or videos.</summary>
    public bool OverlayClickThrough { get => _overlayClickThrough; set => Set(ref _overlayClickThrough, value); }

    /// <summary>Raise bass and treble a little when Windows volume is low.</summary>
    public bool LowVolumeBoost { get => _lowVolumeBoost; set => Set(ref _lowVolumeBoost, value); }
    public bool Adaptive { get => _adaptive; set => Set(ref _adaptive, value); }
    public string AdaptiveStatus { get => _adaptiveStatus; set => Set(ref _adaptiveStatus, value); }

    /// <summary>Glide smoothly between EQ curves when songs or sessions change instead of jumping (experimental).</summary>
    public bool SmoothTransitions { get => _smoothTransitions; set => Set(ref _smoothTransitions, value); }

    /// <summary>System-wide A/B bypass shortcut (Ctrl+Shift+F9).</summary>
    public bool BypassHotkey { get => _bypassHotkey; set => Set(ref _bypassHotkey, value); }

    /// <summary>System-wide quick voice shortcut (Ctrl+Shift+F10). Explicit opt-in.</summary>
    public bool VoiceHotkey { get => _voiceHotkey; set => Set(ref _voiceHotkey, value); }

    /// <summary>Diagnostic mode: remove preamp loudness matching during A/B bypass (true 0 dB preamp).</summary>
    public bool TrueBypass { get => _trueBypass; set => Set(ref _trueBypass, value); }

    /// <summary>Non-null when Windows reported a conflict registering one of the global shortcuts.</summary>
    public string? HotkeyWarning
    {
        get => _hotkeyWarning;
        set
        {
            if (Set(ref _hotkeyWarning, value)) OnPropertyChanged(nameof(HasHotkeyWarning));
        }
    }

    public bool HasHotkeyWarning => !string.IsNullOrEmpty(_hotkeyWarning);

    /// <summary>Instant A/B bypass: active preset stays visible, while Equalizer APO plays flat (original sound).</summary>
    public bool Bypassed
    {
        get => _bypassed;
        set
        {
            if (Set(ref _bypassed, value)) OnPropertyChanged(nameof(HearingBypass));
        }
    }

    /// <summary>A/B is what plays now. A call takes over without forgetting <see cref="Bypassed"/>, so it returns afterwards.</summary>
    public bool HearingBypass => _bypassed && !InCall;

    /// <summary>A/B can be switched now: not during a call, while editing a preset or before Equalizer APO is ready.</summary>
    public bool CanBypass => _apoState == ApoState.Ready && !InCall && _previewGains is null;

    /// <summary>True while background quick voice (Ctrl+Shift+F10) is recording.</summary>
    public bool QuickVoiceListening { get => _quickVoiceListening; set => Set(ref _quickVoiceListening, value); }

    /// <summary>Temporarily bypass the equalizer while on a voice or video call.</summary>
    public bool PauseForCalls { get => _pauseForCalls; set => Set(ref _pauseForCalls, value); }

    /// <summary>Automatically switch to voice clarity for podcasts and audiobooks while Auto is on.</summary>
    public bool VoiceModeForPodcasts { get => _voiceModeForPodcasts; set => Set(ref _voiceModeForPodcasts, value); }

    /// <summary>Listen to the music app to tell what each song sounds like.</summary>
    public bool ListenToSongs { get => _listenToSongs; set => Set(ref _listenToSongs, value); }

    /// <summary>What the playing song sounds like, as far as the app heard it.</summary>
    public SongEar Ear { get => _ear; set => Set(ref _ear, value); }

    /// <summary>How that compares with other songs of its genre.</summary>
    public SongFit Fit { get => _fit; set => Set(ref _fit, value); }

    /// <summary>What the preset gives back in the sound that plays. Between songs it's still the previous one's.</summary>
    public SongFit? Easing
    {
        get => _easing;
        set
        {
            if (Set(ref _easing, value)) OnPropertyChanged(nameof(SessionGains));
        }
    }

    /// <summary>What Sound Assistant changed for a song, in the sound that plays. Between songs it's still the previous one's.</summary>
    public SongFix? Fix
    {
        get => _songFix;
        set
        {
            if (Set(ref _songFix, value)) OnPropertyChanged(nameof(SessionGains));
        }
    }

    /// <summary>The genre of the playing song isn't known yet, so the sound still has the previous song's change.</summary>
    public bool EasingIsPrevious => _easing is not null && _fit.Kind != FitKind.Eased;

    /// <summary>The same for <see cref="Fix"/>.</summary>
    public bool FixIsPrevious => _songFix is not null && _fit.Fix.Length == 0;

    /// <summary>What the line under the artist says about the song.</summary>
    public string SongLabel => _fit.Label ?? _ear.Label;

    /// <summary>Offer to ease the preset when a song already has a lot of what it adds. Only while listening to songs.</summary>
    public bool SuggestEasing { get => _suggestEasing; set => Set(ref _suggestEasing, value); }

    /// <summary>Keep what was measured in each song, and the user's answers, on this PC.</summary>
    public bool RememberSongs { get => _rememberSongs; set => Set(ref _rememberSongs, value); }

    /// <summary>The blind test of easing the preset, as far as it got.</summary>
    public BlindTest EasingTest { get => _easingTest; set => Set(ref _easingTest, value); }

    /// <summary>The eased sound won this user's last blind test, so the app may do it without asking.</summary>
    public bool CanEaseAutomatically { get => _canEaseAutomatically; set => Set(ref _canEaseAutomatically, value); }

    /// <summary>The user turned that on. It counts only with <see cref="CanEaseAutomatically"/>.</summary>
    public bool EaseAutomatically { get => _easeAutomatically; set => Set(ref _easeAutomatically, value); }

    public int RememberedSongs
    {
        get => _rememberedSongs;
        set
        {
            if (!Set(ref _rememberedSongs, value)) return;
            OnPropertyChanged(nameof(RememberedSongsText));
            OnPropertyChanged(nameof(HasRememberedSongs));
        }
    }

    public string RememberedSongsText => _rememberedSongs switch { 0 => "No songs remembered", 1 => "1 song remembered", _ => $"{_rememberedSongs} songs remembered" };
    public bool HasRememberedSongs => _rememberedSongs > 0;

    /// <summary>The line under the artist holds one chip. A session or a call matters more.</summary>
    public bool ShowEarChip => _hasTrack && !HasSession && !HasAudioContext;

    /// <summary>Active call bypass or spoken-word voice mode, or <see cref="AudioContext.None"/>.</summary>
    public AudioContext AudioContext
    {
        get => _audioContext;
        set
        {
            if (!Set(ref _audioContext, value ?? AudioContext.None)) return;
            OnPropertyChanged(nameof(InCall));
            OnPropertyChanged(nameof(HearingBypass));
            OnPropertyChanged(nameof(CanBypass));
            OnPropertyChanged(nameof(SpokenMode));
            OnPropertyChanged(nameof(HasAudioContext));
            OnPropertyChanged(nameof(AudioContextLabel));
            OnPropertyChanged(nameof(AudioContextDetail));
            OnPropertyChanged(nameof(ShowOverlayContext));
            OnPropertyChanged(nameof(ShowOverlaySession));
            OnPropertyChanged(nameof(ShowNotFound));
            OnSoundChanged();
        }
    }

    public bool InCall => _audioContext.Kind == AudioContextKind.Call;
    public bool SpokenMode => _audioContext.Kind == AudioContextKind.Spoken;
    public bool HasAudioContext => _audioContext.Kind != AudioContextKind.None;
    public bool ShowOverlaySession => HasSession && !InCall;
    public bool ShowOverlayContext => HasAudioContext && !ShowOverlaySession;

    public string AudioContextLabel => _audioContext.Kind switch
    {
        AudioContextKind.Call => "EQ paused for call",
        AudioContextKind.Spoken => "Voice clarity",
        _ => "",
    };

    public string AudioContextDetail => _audioContext.Reason;

    public double OverlayOpacity
    {
        get => _overlayOpacity;
        set => Set(ref _overlayOpacity, Math.Clamp(value, 0.3, 1));
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        if (name is nameof(HasTrack) or nameof(HasSession) or nameof(HasAudioContext))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowEarChip)));
        if (name is nameof(Ear) or nameof(Fit))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SongLabel)));
        if (name is nameof(ShowNotFound))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowNotFoundText)));
    }
}
