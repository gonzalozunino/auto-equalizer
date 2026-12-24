using System.Runtime.InteropServices;
using AutoEqualizer.Core.Voice;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AutoEqualizer.SoundDna;

/// <summary>
/// The microphone and the local speech model. The microphone is open only between <see cref="Open"/> and the dispose of
/// what it returns. The recording stays in memory and is dropped after it is read.
/// </summary>
internal class VoiceInput : IDisposable
{
    private readonly object _gate = new();
    private SpeechToText? _model;
    private bool _disposed;

    /// <summary>Starts recording. Calls back from another thread, with mono sound at 16 kHz.</summary>
    public virtual IDisposable Open(Action<float[]> heard, Action failed) => new Microphone(heard, failed);

    /// <summary>What was said. Slow: don't call it on the UI thread. "" after dispose.</summary>
    public virtual string Transcribe(float[] samples, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_disposed) return "";
            return (_model ??= new SpeechToText()).Transcribe(samples, ct);
        }
    }

    /// <summary>Loads the model while the user starts to talk, so the first words don't wait for it.</summary>
    public virtual void Prepare()
    {
        lock (_gate)
            if (!_disposed) _model ??= new SpeechToText();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _model?.Dispose();
            _model = null;
        }
        GC.SuppressFinalize(this);
    }

    private sealed class Microphone : IDisposable
    {
        private readonly MMDevice _device;
        private readonly WasapiCapture _capture;
        private readonly Action<float[]> _heard;
        private readonly Action _failed;
        private volatile bool _disposed;

        public Microphone(Action<float[]> heard, Action failed)
        {
            (_heard, _failed) = (heard, failed);
            using var devices = new MMDeviceEnumerator();
            _device = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            try
            {
                // Windows converts to what the model reads.
                _capture = new WasapiCapture(_device) { WaveFormat = new WaveFormat(SpeechToText.SampleRate, 16, 1) };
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
            if (_disposed) return;
            var pcm = MemoryMarshal.Cast<byte, short>(e.Buffer.AsSpan(0, e.BytesRecorded));
            var samples = new float[pcm.Length];
            for (var i = 0; i < pcm.Length; i++) samples[i] = pcm[i] / 32768f;
            _heard(samples);
        }

        private void OnStopped(object? sender, StoppedEventArgs e)
        {
            if (!_disposed) _failed();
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
}
