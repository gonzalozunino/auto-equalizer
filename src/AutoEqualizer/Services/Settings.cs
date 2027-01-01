using System.IO;
using System.Text.Json;
using AutoEqualizer.Core.Themes;

namespace AutoEqualizer.Services;

/// <summary>User preferences, saved as JSON in %AppData%\AutoEqualizer.</summary>
public sealed class Settings
{
    // Empty survives a setup restart before the first window. Null means a pre-tour installation.
    public string? LastTourVersion { get; set; }
    public bool OverlayVisible { get; set; }
    /// <summary>Distraction-free Listening Room view inside the main window.</summary>
    public bool LoungeMode { get; set; }
    public double? OverlayLeft { get; set; }
    public double? OverlayTop { get; set; }
    public double OverlayOpacity { get; set; } = 0.5;
    public bool OverlayClickThrough { get; set; }
    public bool AutoMode { get; set; } = true;
    /// <summary>What was picked by hand, so it's still in use after a restart while Auto is off.</summary>
    public string? ManualGenre { get; set; }
    public string? ManualPreset { get; set; }

    /// <summary>What the user moved on the curve, in dB per band. It stays until Reset, also after a restart.</summary>
    public double[]? Adjustment { get; set; }

    public bool StartMinimized { get; set; }

    /// <summary>Visual workspace theme: Studio Graphite (default), Warm Silver, or Pressing.</summary>
    public VisualTheme Theme { get; set; } = VisualTheme.Graphite;
    /// <summary>Surface polarity: follows Windows by default, or fixed Light / Dark.</summary>
    public AppearanceMode Appearance { get; set; } = AppearanceMode.System;
    /// <summary>Subtly tint the window from the playing album's artwork locally (Album Glow). Off by default.</summary>
    public bool AlbumTint { get; set; }
    /// <summary>Decorative motion level (Full, Reduced, or Off), further bounded by Windows animation settings.</summary>
    public MotionMode Motion { get; set; } = MotionMode.Full;

    /// <summary>Raise bass and treble a little when Windows volume is low. Off until the user turns it on.</summary>
    public bool LowVolumeBoost { get; set; }
    public bool ShowDnaComparison { get; set; } = true;
    /// <summary>Glide smoothly between EQ curves when songs or sessions change instead of jumping (experimental).</summary>
    public bool SmoothTransitions { get; set; }
    /// <summary>Register Ctrl+Shift+F9 (A/B bypass) system-wide.</summary>
    public bool BypassHotkey { get; set; }
    /// <summary>Register Ctrl+Shift+F10 (quick voice) system-wide. Explicit opt-in since it opens the microphone globally.</summary>
    public bool VoiceHotkey { get; set; }
    /// <summary>Diagnostic mode: remove preamp loudness matching during A/B bypass (true 0 dB preamp).</summary>
    public bool TrueBypass { get; set; }

    /// <summary>Temporarily bypasses the equalizer while on a voice or video call. Off until the user turns it on.</summary>
    public bool PauseForCalls { get; set; }

    /// <summary>Automatically switches to a clearer voice curve for podcasts and audiobooks while Auto is on. Off until the user turns it on.</summary>
    public bool VoiceModeForPodcasts { get; set; }

    /// <summary>Listen to the music app to tell what each song sounds like. Off until the user turns it on.</summary>
    public bool ListenToSongs { get; set; }

    /// <summary>While listening, offer to ease the preset when a song already has a lot of what it adds.</summary>
    public bool SuggestEasing { get; set; } = true;

    /// <summary>Ease it without asking. The app only does it if the eased sound won the user's blind test.</summary>
    public bool EaseAutomatically { get; set; }

    /// <summary>
    /// While listening, keep what was measured in each song on this PC. <see cref="Load()"/> fills it in: on, except for
    /// those who turned listening on before the app told them about this.
    /// </summary>
    public bool? RememberSongs { get; set; }

    /// <summary>The user restarted Windows from the setup screen, so it reopens at sign-in to finish.</summary>
    public bool SetupPending { get; set; }

    /// <summary>Send the playing song's title and artist to Apple's iTunes Search API to find its genre.
    /// Null until the user decides in the app; then the installer's choice (or on) applies.</summary>
    public bool? OnlineLookup { get; set; }

    /// <summary>The user's choice, else what they picked in the installer, else on.</summary>
    public bool EffectiveOnlineLookup => OnlineLookup ?? InstallerOnlineLookup() ?? true;

    private static bool? InstallerOnlineLookup()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\AutoEqualizer");
            return key?.GetValue("OnlineLookup") is int v ? v != 0 : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoEqualizer", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Settings Load() => Load(FilePath);

    internal static Settings Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) is { } settings)
            {
                settings.RememberSongs ??= !settings.ListenToSongs;
                return settings;
            }
        }
        catch (Exception)
        {
            // A corrupt settings file shouldn't stop the app from starting.
        }
        return new Settings { LastTourVersion = "", RememberSongs = true };
    }

    public void Save() => Save(FilePath);

    internal void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception)
        {
            // Not being able to save preferences is not fatal.
        }
    }
}
