using System.IO;
using System.Text.Json;

namespace AutoEqualizer.Services;

/// <summary>User preferences, saved as JSON in %AppData%\AutoEqualizer.</summary>
public sealed class Settings
{
    public bool OverlayVisible { get; set; }
    public double? OverlayLeft { get; set; }
    public double? OverlayTop { get; set; }
    public double OverlayOpacity { get; set; } = 0.9;
    public bool OverlayClickThrough { get; set; }
    public bool AutoMode { get; set; } = true;
    public bool StartMinimized { get; set; }
    public string? SpotifyClientId { get; set; }

    /// <summary>Optional: your own Last.fm API key, used instead of the one built into the app.</summary>
    public string? LastFmApiKey { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoEqualizer", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception)
        {
            // A corrupt settings file shouldn't stop the app from starting.
        }
        return new Settings();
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
