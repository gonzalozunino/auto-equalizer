using System.IO;
using System.Text.Json;

namespace AutoEqualizer.Services;

/// <summary>User preferences, saved as JSON in %AppData%\AutoEqualizer.</summary>
public sealed class Settings
{
    // Empty survives a setup restart before the first window. Null means a pre-tour installation.
    public string? LastTourVersion { get; set; }
    public bool OverlayVisible { get; set; }
    public double? OverlayLeft { get; set; }
    public double? OverlayTop { get; set; }
    public double OverlayOpacity { get; set; } = 0.5;
    public bool OverlayClickThrough { get; set; }
    public bool AutoMode { get; set; } = true;
    /// <summary>What was picked by hand, so it's still in use after a restart while Auto is off.</summary>
    public string? ManualGenre { get; set; }
    public string? ManualPreset { get; set; }

    public bool StartMinimized { get; set; }

    /// <summary>Raise bass and treble a little when Windows volume is low. Off until the user turns it on.</summary>
    public bool LowVolumeBoost { get; set; }
    public bool ShowDnaComparison { get; set; } = true;
    /// <summary>Glide smoothly between EQ curves when songs or sessions change instead of jumping (experimental).</summary>
    public bool SmoothTransitions { get; set; }
    /// <summary>Register Ctrl+Alt+B (A/B bypass) system-wide.</summary>
    public bool BypassHotkey { get; set; } = true;
    /// <summary>Register Ctrl+Alt+S (quick voice) system-wide. Explicit opt-in since it opens the microphone globally.</summary>
    public bool VoiceHotkey { get; set; }
    /// <summary>Diagnostic mode: remove preamp loudness matching during A/B bypass (true 0 dB preamp).</summary>
    public bool TrueBypass { get; set; }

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
                return settings;
        }
        catch (Exception)
        {
            // A corrupt settings file shouldn't stop the app from starting.
        }
        return new Settings { LastTourVersion = "" };
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception)
        {
            // Not being able to save preferences is not fatal.
        }
    }
}
