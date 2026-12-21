using System.Diagnostics;
using System.IO;
using AutoEqualizer.Core;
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

    /// <summary>Looks for APO and, if found, makes sure config.txt loads our preset (backing up the old one once).</summary>
    public ApoState Initialize()
    {
        ConfigDir = FindConfigDir();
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
            else File.SetLastWriteTimeUtc(presetPath, DateTime.UtcNow);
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

    /// <summary>Writes the preset. APO picks the change up within a moment, no restart needed.</summary>
    public bool Apply(EqPreset preset, string? name = null)
    {
        if (State != ApoState.Ready || ConfigDir is null) return false;
        var path = Path.Combine(ConfigDir, ApoConfig.PresetFileName);
        var text = ApoConfig.RenderPreset(preset, name);
        // APO may be reading the file at the same moment; retry briefly.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, text);
                File.Move(tmp, path, overwrite: true);
                return true;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(40);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }
        return false;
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

    private static string? FindConfigDir()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = hklm.OpenSubKey(@"SOFTWARE\EqualizerAPO");
                if (key?.GetValue("ConfigPath") is string path && Directory.Exists(path)) return path;
            }
            catch (Exception)
            {
                // Fall through to the default location.
            }
        }
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EqualizerAPO", "config");
        return Directory.Exists(fallback) ? fallback : null;
    }
}
