using System.Runtime.InteropServices;
using AutoEqualizer.Core.Adaptive;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AutoEqualizer.Services;

/// <summary>Opt-in WASAPI render loopback. Runs independently of audio playback and never opens a microphone.</summary>
internal sealed class PlaybackMonitor : IDisposable
{
    private readonly MMDevice _device;
    private readonly WasapiLoopbackCapture _capture;
    private readonly PlaybackAnalyzer _analyzer;
    private readonly Action<PlaybackAnalysis> _report;
    private readonly Action _stopped;
    private volatile bool _disposed;

    public PlaybackMonitor(Guid expected, Action<PlaybackAnalysis> report, Action stopped)
    {
        _report = report;
        _stopped = stopped;
        using var devices = new MMDeviceEnumerator();
        _device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        try
        {
            if (!_device.ID.EndsWith(expected.ToString("B"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Windows changed the multimedia output.");
            _capture = new WasapiLoopbackCapture(_device);
            var format = _capture.WaveFormat;
            if (format.Encoding != WaveFormatEncoding.IeeeFloat || format.BitsPerSample != 32)
                throw new NotSupportedException("Expected float32 loopback.");
            _analyzer = new PlaybackAnalyzer(format.SampleRate, format.Channels);
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += OnStopped;
            _capture.StartRecording();
        }
        catch
        {
            _capture?.Dispose();
            _device.Dispose();
            throw;
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (!_disposed)
            _analyzer.Push(MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded)), _report);
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (!_disposed) _stopped();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _capture.DataAvailable -= OnData;
        _capture.RecordingStopped -= OnStopped;
        _capture.Dispose();
        _device.Dispose();
    }
}
