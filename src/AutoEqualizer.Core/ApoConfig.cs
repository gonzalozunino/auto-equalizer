using System.Globalization;
using System.Text;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core;

/// <summary>Builds the text files Equalizer APO reads. APO reloads them as soon as they change.</summary>
public static class ApoConfig
{
    public const string PresetFileName = "AutoEqualizer.txt";
    public const string BackupFileName = "config.before-autoequalizer.txt";
    public const string IncludeLine = "Include: " + PresetFileName;

    /// <summary>APO reloads filters on file changes. Skip identical updates, including slider moves
    /// that quantize to the same tenths of a dB. Always check the file in case it was edited externally.</summary>
    public static Exception? WritePreset(string path, EqPreset preset, string? name = null, double extraCutDb = 0, ParametricEq? filters = null) =>
        WriteText(path, RenderPreset(preset, name, extraCutDb, filters));

    /// <summary>Writes a true 0 dB bypass (0.0 dB preamp, minus any extra cut, and flat 0.0 dB bands).</summary>
    public static Exception? WriteBypass(string path, string label, double extraCutDb = 0) =>
        WriteText(path, RenderBypass(label, extraCutDb));

    private static Exception? WriteText(string path, string text)
    {
        try
        {
            if (File.Exists(path) && File.ReadAllText(path) == text) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The reader can be busy even when atomic replacement is available.
        }
        return SafeFileWriter.Write(path, text);
    }

    /// <summary>
    /// The preset file: a pre-amp cut (same loudness for every preset, no clipping), a graphic EQ and, if given,
    /// parametric filters on top of it.
    /// </summary>
    public static string RenderPreset(EqPreset preset, string? name = null, double extraCutDb = 0, ParametricEq? filters = null) =>
        Render(preset, extraCutDb, filters, $"Written by AutoEqualizer. Preset: {name ?? preset.Genre.DisplayName()}. Changes here are overwritten.");

    /// <summary>The same as text to paste in another Equalizer APO file.</summary>
    public static string RenderCopy(EqPreset preset, string name, double extraCutDb, ParametricEq? filters) =>
        Render(preset, extraCutDb, filters, $"From AutoEqualizer: {name.ReplaceLineEndings(" ")}");

    private static string Render(EqPreset preset, double extraCutDb, ParametricEq? filters, string comment)
    {
        if (!double.IsFinite(extraCutDb) || extraCutDb < 0) throw new ArgumentOutOfRangeException(nameof(extraCutDb));
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"# {comment}");
        sb.AppendLine(string.Create(inv, $"Preamp: {preset.PreampWith(filters) - extraCutDb:0.0} dB"));
        var bands = EqBands.Frequencies.Select((hz, i) => string.Create(inv, $"{hz} {preset.Gains[i]:0.0}"));
        sb.AppendLine("GraphicEQ: " + string.Join("; ", bands));
        foreach (var filter in filters?.Filters ?? []) sb.AppendLine(filter.Render());
        return sb.ToString();
    }

    /// <summary>True 0 dB bypass file: 0.0 dB preamp (minus any extra cut) and 0.0 dB on every band.</summary>
    public static string RenderBypass(string label, double extraCutDb = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (!double.IsFinite(extraCutDb) || extraCutDb < 0) throw new ArgumentOutOfRangeException(nameof(extraCutDb));
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"# Written by AutoEqualizer. Preset: {label}. Changes here are overwritten.");
        sb.AppendLine(string.Create(inv, $"Preamp: {(extraCutDb == 0 ? 0.0 : -extraCutDb):0.0} dB"));
        var bands = EqBands.Frequencies.Select(hz => string.Create(inv, $"{hz} 0.0"));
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
