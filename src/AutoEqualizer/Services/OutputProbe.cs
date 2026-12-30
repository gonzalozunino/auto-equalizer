using AutoEqualizer.Core;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace AutoEqualizer.Services;

internal enum PlaybackPlace { Unknown, Here, Elsewhere }

/// <summary>Read-only check of the default playback endpoint, independent of config.txt write access.</summary>
internal static class OutputProbe
{
    // Windows can publish a song even when playback is remote, paused or routed
    // to a different endpoint. Read session metadata only, never capture audio.
    internal static bool HasActiveSession(Guid expected, string player)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (!device.ID.EndsWith(expected.ToString("B"), StringComparison.OrdinalIgnoreCase)) return false;
            var sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                using var session = sessions[i];
                if (session.State != AudioSessionState.AudioSessionStateActive || session.GetProcessID == 0) continue;
                try
                {
                    using var process = System.Diagnostics.Process.GetProcessById((int)session.GetProcessID);
                    if (string.Equals(process.ProcessName, player, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Session closed or belongs to a process Windows will not identify.
                }
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Default output disappeared during enumeration.
        }
        return false;
    }

    /// <summary>
    /// Tells whether a player that says it's playing sounds on this output. It reads which apps have a stream open, never how
    /// loud they are: a quiet passage is still playing here. Unknown unless it's sure, such as an app whose sound belongs to a
    /// process with another name.
    /// </summary>
    internal static PlaybackPlace FindPlayback(Guid expected, string player)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (!device.ID.EndsWith(expected.ToString("B"), StringComparison.OrdinalIgnoreCase)) return PlaybackPlace.Unknown;
            var name = MusicCapture.ProcessName(player);
            var processes = System.Diagnostics.Process.GetProcessesByName(name);
            var ids = processes.Select(p => (uint)p.Id).ToHashSet();
            foreach (var process in processes) process.Dispose();
            if (ids.Count == 0) return PlaybackPlace.Unknown;
            // Spotify's sound always belongs to Spotify. Another app must have shown that the name is right.
            var known = player == "Spotify";
            if (Has(device, ids, ref known)) return PlaybackPlace.Here;
            if (known) return PlaybackPlace.Elsewhere;
            foreach (var other in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                using (other)
                    if (Has(other, ids, ref known)) return PlaybackPlace.Elsewhere;
            return known ? PlaybackPlace.Elsewhere : PlaybackPlace.Unknown;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return PlaybackPlace.Unknown; // The output or a session went away meanwhile.
        }

        // True if one of them plays there. They are known if they ever opened a stream there.
        static bool Has(MMDevice device, HashSet<uint> ids, ref bool known)
        {
            var sessions = device.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                using var session = sessions[i];
                if (!ids.Contains(session.GetProcessID)) continue;
                known = true;
                if (session.State == AudioSessionState.AudioSessionStateActive) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Checks Windows audio session metadata (never records audio) for an active voice or video call.
    /// </summary>
    internal static AudioContext? FindActiveCallApp()
    {
        var sessions = ReadActiveCallSessions();
        return sessions.Count == 0 ? null : CallDetector.Detect(sessions);
    }

    /// <summary>Reads active capture and render session process names without opening any audio stream.</summary>
    internal static IReadOnlyList<ActiveAudioSession> ReadActiveCallSessions()
    {
        var found = new List<ActiveAudioSession>();
        var seen = new HashSet<(string ProcessName, bool IsCapture)>();
        try
        {
            using var devices = new MMDeviceEnumerator();
            // A call app may select a different input or output than either Windows default.
            foreach (var flow in new[] { DataFlow.Capture, DataFlow.Render })
            {
                foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
                {
                    using (device) CollectActiveSessions(device, flow == DataFlow.Capture, found, seen);
                }
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Audio subsystem or default device unavailable.
        }
        return found;
    }

    private static void CollectActiveSessions(
        MMDevice device,
        bool isCapture,
        List<ActiveAudioSession> found,
        HashSet<(string ProcessName, bool IsCapture)> seen)
    {
        try
        {
            var sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                using var session = sessions[i];
                if (session.State != AudioSessionState.AudioSessionStateActive || session.GetProcessID == 0) continue;
                try
                {
                    using var process = System.Diagnostics.Process.GetProcessById((int)session.GetProcessID);
                    var key = (process.ProcessName.ToLowerInvariant(), isCapture);
                    if (seen.Add(key))
                        found.Add(new ActiveAudioSession(process.ProcessName, isCapture, IsCommunications: false));
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Session closed or belongs to a process Windows will not identify.
                }
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // The endpoint may have disappeared during enumeration.
        }
    }

    private const string EndpointGuid = "{1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E} 4";
    private const string DisableSysFx = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    private const string EffectKey = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},";

    public static Task<OutputDevice> ReadAsync(CancellationToken ct) => RetryAsync(ReadOnceAsync, ct);

    // About three seconds in all: a Bluetooth output can be the default before Windows lets anyone read it.
    internal const int Retries = 5;

    internal static async Task<OutputDevice> RetryAsync(Func<CancellationToken, Task<OutputDevice>> read, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var output = await read(ct);
            if (output.Status != OutputStatus.Unknown || attempt >= Retries) return output;
            await Task.Delay(100 << attempt, ct);
        }
    }

    private static async Task<OutputDevice> ReadOnceAsync(CancellationToken ct)
    {
        var result = OutputDevice.Unknown;
        try
        {
            var id = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            if (string.IsNullOrEmpty(id)) return OutputDevice.None;
            var info = await DeviceInformation.CreateFromIdAsync(id, [EndpointGuid]).AsTask(ct);
            result = result with { Name = info.Name };
            if (!info.Properties.TryGetValue(EndpointGuid, out var raw) ||
                !Guid.TryParse(raw?.ToString(), out var guid) || guid == Guid.Empty) return result;
            result = result with { EndpointId = guid };
            return result with { Status = ReadRegistration(guid) };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Drivers may hide their effects or disappear while a Bluetooth device reconnects.
            return result;
        }
    }

    internal static OutputStatus ReadRegistration(Guid id)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var fx = machine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{id:B}\FxProperties");
        if (fx is null) return OutputStatus.Unknown;

        var effects = new List<string>();
        // Legacy pre/post-mix, stream/mode/endpoint and composite effects. Skip UI and offload-only slots.
        foreach (var slot in new[] { 1, 2, 5, 6, 7, 13, 14, 15 })
        {
            var value = fx.GetValue(EffectKey + slot);
            if (value is string single) effects.Add(single);
            else if (value is string[] multiple) effects.AddRange(multiple);
        }
        return OutputDevice.Classify(effects, fx.GetValue(DisableSysFx) is 1);
    }
}
