using System.Globalization;
using System.Text;

namespace AutoEqualizer.Core;

/// <summary>Builds the text files Equalizer APO reads. APO reloads them as soon as they change.</summary>
public static class ApoConfig
{
    public const string PresetFileName = "AutoEqualizer.txt";
    public const string BackupFileName = "config.before-autoequalizer.txt";
    public const string IncludeLine = "Include: " + PresetFileName;

    /// <summary>The preset file: a pre-amp cut equal to the biggest boost (so loud songs don't clip) and a graphic EQ.</summary>
    public static string RenderPreset(EqPreset preset, string? name = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"# Written by AutoEqualizer. Preset: {name ?? preset.Genre.DisplayName()}. Changes here are overwritten.");
        sb.AppendLine(string.Create(inv, $"Preamp: {(preset.Headroom > 0 ? -preset.Headroom : 0):0.0} dB"));
        var bands = EqBands.Frequencies.Select((hz, i) => string.Create(inv, $"{hz} {preset.Gains[i]:0.0}"));
        sb.AppendLine("GraphicEQ: " + string.Join("; ", bands));
        return sb.ToString();
    }

    /// <summary>True if config.txt already loads our preset file.</summary>
    public static bool IsInstalled(string configTxt) =>
        configTxt.Split('\n').Any(l => l.Trim().Equals(IncludeLine, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The config.txt AutoEqualizer uses. It only loads our preset, so other EQ settings don't stack on top.
    /// The user's previous config.txt is kept as a backup next to it.
    /// </summary>
    public static string RenderMainConfig() =>
        "# Managed by AutoEqualizer. Your previous settings are saved in " + BackupFileName + "\r\n" +
        "# To go back, replace this file's contents with that file's.\r\n" +
        IncludeLine + "\r\n";
}
