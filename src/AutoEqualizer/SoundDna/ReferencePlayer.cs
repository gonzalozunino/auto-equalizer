using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AutoEqualizer.SoundDna;

/// <summary>Plays only on the given endpoint. Never seeks or captures another player.</summary>
internal sealed class ReferencePlayer(Guid endpoint, Action failed) : IDisposable
{
    private readonly ReferenceLoop _loop = new();
    private MMDevice? _device;
    private WasapiOut? _output;

    /// <summary>Plays the passage from its start, as it is: Equalizer APO applies what is compared.</summary>
    public bool Play()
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
            _loop.Restart();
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
    private readonly float[] _samples = Compose();
    private int _restart; // Set from any thread, read by the audio one.
    private int _index, _fadeLeft;
    private bool _playing;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
    public void Restart() => Interlocked.Exchange(ref _restart, 1);

    public int Read(float[] buffer, int offset, int count)
    {
        if (Interlocked.Exchange(ref _restart, 0) == 1)
        {
            if (_playing && _index >= 0)
            {
                if (_fadeLeft == 0) _fadeLeft = Fade;
            }
            else Rewind();
            _playing = true;
        }
        for (int i = offset; i < offset + count; i += 2)
        {
            float value = 0;
            if (_playing)
            {
                if (_index >= 0) value = _samples[_index];
                if (_fadeLeft > 0) value *= _fadeLeft / (float)Fade;
                if (++_index == _samples.Length) _index = 0;
                if (_fadeLeft > 0 && --_fadeLeft == 0) Rewind();
            }
            buffer[i] = buffer[i + 1] = value;
        }
        return count;
    }

    private void Rewind() => _index = -Rate / 4;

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
