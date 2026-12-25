namespace AutoEqualizer.Core.Voice;

/// <summary>The 80-band log-mel picture of 30 seconds of 16 kHz sound that Whisper reads.</summary>
internal static class LogMel
{
    public const int SampleRate = 16000, Bands = 80, Frames = 3000;
    private const int Window = 400, Hop = 160, Bins = Window / 2 + 1;

    private static readonly double[] Hann = [.. Enumerable.Range(0, Window).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Window))];
    private static readonly double[] Cos = [.. Enumerable.Range(0, Window).Select(i => Math.Cos(2 * Math.PI * i / Window))];
    private static readonly double[] Sin = [.. Enumerable.Range(0, Window).Select(i => Math.Sin(2 * Math.PI * i / Window))];
    private static readonly (int First, double[] Weights)[] Filters = BuildFilters();

    /// <summary>Bands by frames, in one row after another. Sound past 30 seconds is left out.</summary>
    public static float[] Compute(ReadOnlySpan<float> samples)
    {
        if (samples.Length > Frames * Hop) samples = samples[..(Frames * Hop)];
        var log = new double[Bands * Frames];
        Array.Fill(log, -10); // Silence, which is also what follows the recording.
        var max = -10.0;
        var used = Math.Min(Frames, (samples.Length + Window / 2) / Hop + 1);
        Span<double> frame = stackalloc double[Window];
        Span<double> power = stackalloc double[Bins];
        for (var t = 0; t < used; t++)
        {
            for (var i = 0; i < Window; i++)
            {
                // Mirrored before the start, like Whisper's own reader.
                var at = Math.Abs(t * Hop - Window / 2 + i);
                frame[i] = at < samples.Length ? samples[at] * Hann[i] : 0;
            }
            for (var k = 0; k < Bins; k++)
            {
                double re = 0, im = 0;
                for (int i = 0, angle = 0; i < Window; i++)
                {
                    re += frame[i] * Cos[angle];
                    im += frame[i] * Sin[angle];
                    angle += k;
                    if (angle >= Window) angle -= Window;
                }
                power[k] = re * re + im * im;
            }
            for (var b = 0; b < Bands; b++)
            {
                var (first, weights) = Filters[b];
                double sum = 0;
                for (var i = 0; i < weights.Length; i++) sum += power[first + i] * weights[i];
                var value = Math.Log10(Math.Max(sum, 1e-10));
                log[b * Frames + t] = value;
                max = Math.Max(max, value);
            }
        }
        return Array.ConvertAll(log, x => (float)((Math.Max(x, max - 8) + 4) / 4));
    }

    // Triangles spaced on the Slaney mel scale: linear up to 1 kHz, logarithmic above, each with the same area.
    private static (int, double[])[] BuildFilters()
    {
        const double linear = 200.0 / 3, start = 1000;
        var step = Math.Log(6.4) / 27;
        var top = start / linear + Math.Log(SampleRate / 2 / start) / step;
        double Hz(double mel) => mel < start / linear ? mel * linear : start * Math.Exp((mel - start / linear) * step);
        var edges = Enumerable.Range(0, Bands + 2).Select(i => Hz(top * i / (Bands + 1))).ToArray();
        return [.. Enumerable.Range(0, Bands).Select(b =>
        {
            var (low, mid, high) = (edges[b], edges[b + 1], edges[b + 2]);
            var weights = Enumerable.Range(0, Bins).Select(k => (double)k * SampleRate / Window)
                .Select(hz => Math.Max(0, Math.Min((hz - low) / (mid - low), (high - hz) / (high - mid))) * 2 / (high - low)).ToArray();
            var first = Math.Max(0, Array.FindIndex(weights, w => w > 0));
            return (first, weights.Skip(first).TakeWhile(w => w > 0).ToArray());
        })];
    }
}
