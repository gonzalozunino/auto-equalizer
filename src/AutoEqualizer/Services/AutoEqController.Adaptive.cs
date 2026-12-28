using System.Windows.Threading;
using AutoEqualizer.Core.Adaptive;

namespace AutoEqualizer.Services;

public sealed partial class AutoEqController
{
    private readonly DispatcherTimer _silenceTimer;
    private readonly AdaptiveEq _adaptive = new();
    private AdaptiveCorrection _correction;
    private PlaybackMonitor? _monitor;
    private int _monitorGeneration;

    private void UpdateMonitor(bool applyOnReset = true)
    {
        if (_disposed) return;
        bool paused = _comparing || _profiles.IsCalibrating || _state.PreviewGains != null || _state.Bypassed || _state.InCall;
        if (_state.Adaptive && !paused && _monitor != null) return;
        var generation = ++_monitorGeneration;
        _monitor?.Dispose();
        _monitor = null;
        ResetAdaptive(applyOnReset);
        if (!_state.Adaptive) return;
        if (paused)
        {
            _state.AdaptiveStatus = _state.InCall ? "Paused for call" : "Paused during preview";
            return;
        }
        if (!CanCalibrate || _state.Output.EndpointId is not Guid id)
        {
            MonitorFailed();
            return;
        }
        try
        {
            _monitor = new PlaybackMonitor(id, frame =>
            {
                var time = Environment.TickCount64;
                _ui.BeginInvoke(() =>
                {
                    if (_disposed || generation != _monitorGeneration || Environment.TickCount64 - time > 1500) return;
                    _silenceTimer.Stop();
                    _silenceTimer.Start();
                    var next = _adaptive.Observe(frame);
                    _state.AdaptiveStatus = frame.RmsDb < -55 ? "Waiting for audio"
                        : $"Bass {next.BassDb:0.0} dB   ·   Highs {next.HighDb:0.0} dB   ·   Peak {frame.PeakDb:0.0} dBFS";
                    if (_correction == next) return;
                    _correction = next;
                    ApplyToApo();
                });
            }, () => _ui.BeginInvoke(() =>
            {
                if (!_disposed && generation == _monitorGeneration) MonitorFailed();
            }));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or NotSupportedException
            or InvalidOperationException or ArgumentException or UnauthorizedAccessException or NAudio.MmException)
        {
            MonitorFailed();
        }
    }

    private void MonitorFailed()
    {
        _state.Adaptive = false;
        _state.AdaptiveStatus = "Can't analyze this output. Check Windows sound settings and try again.";
    }

    private void ResetAdaptive(bool apply = true)
    {
        _silenceTimer.Stop();
        _adaptive.Reset();
        _state.AdaptiveStatus = _state.Adaptive ? "Waiting for audio" : "Off";
        if (_correction == default) return;
        _correction = default;
        if (apply) ApplyToApo();
    }
}
