using AutoEqualizer.Core;
using System.Numerics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AutoEqualizer.SoundDna;

/// <summary>Render only to the endpoint that owns the calibration. Never seek or capture another player.</summary>
internal sealed class ReferencePlayer(Guid endpoint, Action failed) : IDisposable
{
    private readonly ReferenceLoop _loop = new();
    private MMDevice? _device;
    private WasapiOut? _output;

    /// <param name="preset">What is applied to the passage itself, or null to leave that to Equalizer APO.</param>
    public bool Play(EqPreset? preset, double cut, bool restart)
    {
        try
        {
            if (_output == null)
            {
                using var devices = new MMDeviceEnumerator();
                _device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                if (!_device.ID.EndsWith(endpoint.ToString("B"), StringComparison.OrdinalIgnoreCase))
                {
                    Dispose();
                    return false;
                }
                _output = new WasapiOut(_device, AudioClientShareMode.Shared, true, 60);
                _output.Init(_loop.ToWaveProvider());
                _output.PlaybackStopped += OnStopped;
                _output.Play();
            }
            if (preset is null) _loop.Restart();
            else _loop.Apply(preset, cut, restart);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Dispose();
            return false;
        }
    }

    private void OnStopped(object? sender, StoppedEventArgs args)
    {
        if (sender == _output) failed();
    }

    public void Pause() => _loop.Pause();

    public void Dispose()
    {
        var output = _output;
        _output = null;
        try
        {
            if (output != null)
            {
                output.PlaybackStopped -= OnStopped;
                output.Dispose();
            }
        }
        finally
        {
            _device?.Dispose();
            _device = null;
        }
    }
}

/// <summary>Two bars at 120 bpm. Rewind after a short fade, leaving time for APO to reload.</summary>
internal sealed class ReferenceLoop : ISampleProvider
{
    private const int Rate = 48000;
    private const int Fade = Rate / 100;
    private readonly float[] _source = Compose();
    private float[] _samples = [], _next = [];
    private sealed record Command(float[]? Samples, bool Restart);
    private Command? _command;
    private int _index, _fadeLeft;
    private bool _rewind;
    private bool _playing;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
    public void Restart() => Interlocked.Exchange(ref _command, new Command(_source, true));
    public void Pause() => Interlocked.Exchange(ref _command, new Command(null, true));

    // Keep the long transform in double precision. A flat response must reproduce
    // the original passage at the expected preamp gain, including the upper octaves.
    private static void Transform(Complex[] data, bool inverse)
    {
        for (int i = 1, j = 0; i < data.Length; i++)
        {
            int bit = data.Length >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (data[i], data[j]) = (data[j], data[i]);
        }
        for (int width = 2; width <= data.Length; width *= 2)
        {
            var step = Complex.FromPolarCoordinates(1, (inverse ? Math.Tau : -Math.Tau) / width);
            for (int start = 0; start < data.Length; start += width)
            {
                var phase = Complex.One;
                for (int i = start; i < start + width / 2; i++)
                {
                    int j = i + width / 2;
                    var odd = phase * data[j];
                    data[j] = data[i] - odd;
                    data[i] += odd;
                    phase *= step;
                }
            }
        }
    }

    // Render the entire passage off the audio thread. Both sides start with the
    // original PCM. Interpolate graphic EQ gains in dB on a log frequency axis.
    public void Apply(EqPreset preset, double cut, bool restart)
    {
        const int bits = 18, size = 1 << bits;
        var bins = new Complex[size];
        for (int i = 0; i < _source.Length; i++) bins[i] = _source[i];
        Transform(bins, false);
        double preamp = preset.Preamp - cut;
        var hz = EqBands.Frequencies;
        int band = 0;
        for (int i = 0; i <= size / 2; i++)
        {
            double f = Math.Clamp(i * (double)Rate / size, hz[0], hz[^1]);
            while (f > hz[band + 1]) band++;
            double t = Math.Log(f / hz[band]) / Math.Log((double)hz[band + 1] / hz[band]);
            double gain = preset.Gains[band] * (1 - t) + preset.Gains[band + 1] * t;
            bins[i] *= Math.Pow(10, (gain + preamp) / 20) / size;
            if (i > 0 && i < size / 2) bins[size - i] = Complex.Conjugate(bins[i]);
        }
        Transform(bins, true);
        var samples = new float[_source.Length];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (float)bins[i].Real * Math.Min(1, Math.Min(i, samples.Length - 1 - i) / 96f);
        Interlocked.Exchange(ref _command, new Command(samples, restart));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (Interlocked.Exchange(ref _command, null) is { } command)
        {
            _rewind = command.Restart || !_playing;
            _next = command.Samples ?? [];
            if (_fadeLeft == 0 && _playing && _index >= 0) _fadeLeft = Fade;
            _playing = command.Samples != null;
            if (_fadeLeft == 0) Switch();
        }
        for (int i = offset; i < offset + count; i += 2)
        {
            float value = 0;
            if (_fadeLeft > 0)
            {
                float mix = _fadeLeft / (float)Fade;
                value = _samples[_index] * mix;
                if (!_rewind) value += _next[_index] * (1 - mix);
                if (++_index == _samples.Length) _index = 0;
                if (--_fadeLeft == 0) Switch();
            }
            else if (_playing)
            {
                if (_index >= 0) value = _samples[_index];
                if (++_index == _samples.Length) _index = 0;
            }
            buffer[i] = buffer[i + 1] = value;
        }
        return count;
    }

    private void Switch()
    {
        _samples = _next;
        if (_rewind) _index = -Rate / 4;
    }

    private static float[] Compose()
    {
        double[] roots = [110, 110, 130.81, 98, 87.31, 87.31, 98, 82.41];
        double[] melody = [440, 659.25, 523.25, 392, 349.23, 440, 493.88, 392];
        var random = new Random(42);
        var samples = new float[4 * Rate];
        double previous = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            int beat = i / (Rate / 2);
            double t = i % (Rate / 2) / (double)Rate;
            double bass = Math.Tau * roots[beat] * t, key = Math.Tau * melody[beat] * t;
            double body = (Math.Sin(bass) + 0.4 * Math.Sin(bass / 2)) * Math.Exp(-4 * t);
            double pluck = (Math.Sin(key) + 0.5 * Math.Sin(2 * key) + 0.4 * Math.Sin(4 * key)
                + 0.22 * Math.Sin(6 * key)) * Math.Exp(-7 * t);
            double noise = random.NextDouble() * 2 - 1;
            double hat = (noise - previous) * Math.Exp(-36 * (t % 0.25));
            previous = noise;
            double drum = beat % 2 == 0
                ? Math.Sin(Math.Tau * (55 * t + 2 * (1 - Math.Exp(-45 * t)))) * Math.Exp(-15 * t)
                : noise * Math.Exp(-14 * t);
            double envelope = Math.Min(1, Math.Min(t * 500, (0.5 - t) * 60));
            // Balance the three opening comparisons after the preset preamp.
            double warmth = 0.085 * Math.Sin(2 * bass) * Math.Exp(-4 * t);
            double detail = (0.044 * Math.Sin(4 * key) + 0.032 * Math.Sin(8 * key)) * Math.Exp(-8 * t);
            samples[i] = (float)(envelope * (0.09 * body + 0.117 * pluck + 0.043 * hat + 0.065 * drum + warmth + detail));
        }
        return samples;
    }
}
