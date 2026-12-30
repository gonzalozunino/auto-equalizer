using System.Diagnostics;
using System.IO;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Parametric;
using Microsoft.Win32;

namespace AutoEqualizer.Services;

public enum ApoState
{
    NotInstalled,
    NeedsPermission,
    Ready,
}

/// <summary>Finds Equalizer APO, points its config at our preset file, and rewrites that file on every change.</summary>
public sealed class ApoService
{
    public const string DownloadUrl = "https://sourceforge.net/projects/equalizerapo/";

    public string? ConfigDir { get; private set; }
    public ApoState State { get; private set; } = ApoState.NotInstalled;
    public string? LastError { get; private set; }

    /// <summary>When Equalizer APO's folder was created, i.e. when it was installed.</summary>
    public DateTime? InstalledAtUtc
    {
        get
        {
            try
            {
                var dir = ConfigDir is null ? null : Directory.GetParent(ConfigDir);
                return dir is { Exists: true } ? dir.CreationTimeUtc : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public static DateTime LastBootUtc => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>Which step of the first-run setup screen applies right now.</summary>
    public ApoSetupStep SetupStep =>
        ApoSetup.StepFor(State != ApoState.NotInstalled, State == ApoState.Ready, InstalledAtUtc, LastBootUtc);

    internal static void ProbePreset(string path)
    {
        try
        {
            using var probe = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
        {
            // A sharing or lock violation says nothing about permissions. The normal apply loop retries.
        }
    }

    /// <summary>Looks for APO and, if found, makes sure config.txt loads our preset (backing up the old one once).</summary>
    public ApoState Initialize()
    {
        ConfigDir = FindDirectory("ConfigPath", "config");
        if (ConfigDir is null) return State = ApoState.NotInstalled;

        try
        {
            var configTxt = Path.Combine(ConfigDir, "config.txt");
            var current = File.Exists(configTxt) ? File.ReadAllText(configTxt) : "";
            if (!ApoConfig.IsInstalled(current))
            {
                var backup = Path.Combine(ConfigDir, ApoConfig.BackupFileName);
                if (!File.Exists(backup) && current.Length > 0) File.WriteAllText(backup, current);
                File.WriteAllText(configTxt, ApoConfig.RenderMainConfig());
            }
            // Probe that we can write the preset file too.
            var presetPath = Path.Combine(ConfigDir, ApoConfig.PresetFileName);
            if (!File.Exists(presetPath)) File.WriteAllText(presetPath, ApoConfig.RenderPreset(DefaultPresets.For(Genre.Flat)));
            else ProbePreset(presetPath);
            LastError = null;
            return State = ApoState.Ready;
        }
        catch (UnauthorizedAccessException ex)
        {
            LastError = ex.Message;
            return State = ApoState.NeedsPermission;
        }
        catch (IOException ex)
        {
            LastError = ex.Message;
            return State = ApoState.NeedsPermission;
        }
    }

    internal Func<bool>? WriteFilter { get; set; }

    internal void UseConfigDirForTesting(string configDir)
    {
        ConfigDir = configDir;
        State = ApoState.Ready;
        LastError = null;
    }

    /// <summary>
    /// Writes the preset. APO picks the change up within a moment, no restart needed. False means the file
    /// couldn't be replaced right now (APO had it open): the previous preset stays intact, so just try again.
    /// </summary>
    public bool Apply(EqPreset preset, string? name = null, double extraCutDb = 0, ParametricEq? filters = null)
    {
        if (State != ApoState.Ready || ConfigDir is null) return false;
        if (WriteFilter is { } filter && !filter())
        {
            LastError = "Simulated APO write failure.";
            return false;
        }
        var path = Path.Combine(ConfigDir, ApoConfig.PresetFileName);
        var error = ApoConfig.WritePreset(path, preset, name, extraCutDb, filters);
        LastError = error?.Message;
        return error is null;
    }

    /// <summary>Writes a flat 0 dB bypass (0 dB preamp) so the user hears the original sound.</summary>
    public bool ApplyBypass(string label, double extraCutDb = 0)
    {
        if (State != ApoState.Ready || ConfigDir is null) return false;
        if (WriteFilter is { } filter && !filter())
        {
            LastError = "Simulated APO write failure.";
            return false;
        }
        var path = Path.Combine(ConfigDir, ApoConfig.PresetFileName);
        var error = ApoConfig.WriteBypass(path, label, extraCutDb);
        LastError = error?.Message;
        return error is null;
    }

    /// <summary>
    /// Asks Windows (one admin prompt) to let normal users edit APO's config folder, as APO's own editor needs.
    /// Returns true if the user accepted and the command ran.
    /// </summary>
    public bool RequestWriteAccess()
    {
        if (ConfigDir is null) return false;
        try
        {
            // S-1-5-32-545 is the built-in Users group; works on every Windows language.
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "icacls.exe",
                Arguments = $"\"{ConfigDir}\" /grant *S-1-5-32-545:(OI)(CI)M /T",
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            p?.WaitForExit(15000);
            return p?.ExitCode == 0;
        }
        catch (Exception ex)
        {
            // Includes the user pressing "No" on the admin prompt.
            LastError = ex.Message;
            return false;
        }
    }

    public static ProcessStartInfo? DeviceSelectorStartInfo()
    {
        var folder = FindDirectory("InstallPath", "");
        if (folder is null) return null;
        var path = Path.Combine(folder, "DeviceSelector.exe");
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) return null;
        // Device Selector loads its own Qt plugins relative to the working directory.
        // Do not inherit the player, Store package or shortcut's current directory.
        return new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = folder };
    }

    private static string? FindDirectory(string valueName, string subfolder)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = hklm.OpenSubKey(@"SOFTWARE\EqualizerAPO");
                if (key?.GetValue(valueName) is string path && Directory.Exists(path)) return path;
            }
            catch (Exception)
            {
                // Fall through to the default location.
            }
        }
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EqualizerAPO", subfolder);
        return Directory.Exists(fallback) ? fallback : null;
    }
}
