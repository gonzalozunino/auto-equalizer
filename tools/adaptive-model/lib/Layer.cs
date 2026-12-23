/// <summary>One part of a mix (lows, mids or highs) in stereo, built from tones and bursts of noise.</summary>
internal sealed class Layer(int rate, int seconds, Rng noise)
{
    public double[] Left { get; } = new double[rate * seconds];
    public double[] Right { get; } = new double[rate * seconds];
    public int Seconds => seconds;

    /// <summary>A sine with a soft attack that dies away with the time constant <paramref name="decay"/>, in seconds.</summary>
    public void Tone(double start, double length, double hz, double amp, double decay = 1e9, double pan = 0, double attack = 0.005)
    {
        if (hz >= rate * 0.45)
            return;
        var step = 2 * Math.PI * hz / rate;
        double cosStep = Math.Cos(step), sinStep = Math.Sin(step), sin = 0, cos = 1;
        Write(start, length, amp, decay, pan, attack, () =>
        {
            var next = sin * cosStep + cos * sinStep;
            cos = cos * cosStep - sin * sinStep;
            return sin = next;
        });
    }

    /// <summary>Several harmonics of one note, each <paramref name="rolloff"/> times as strong per octave-like step.</summary>
    public void Note(double start, double length, double hz, double amp, int harmonics, double rolloff, double decay = 1e9, double pan = 0, double attack = 0.005)
    {
        for (var h = 1; h <= harmonics; h++)
            Tone(start, length, hz * h, amp * Math.Pow(h, -rolloff), decay, pan, attack);
    }

    public void Noise(double start, double length, double lowHz, double highHz, double amp, double decay = 1e9, double pan = 0, double attack = 0.002)
    {
        var low = Biquad.HighPass(rate, lowHz);
        var high = Biquad.LowPass(rate, highHz);
        Write(start, length, amp, decay, pan, attack, () => high.Run(low.Run(noise.Range(-1, 1))));
    }

    private void Write(double start, double length, double amp, double decay, double pan, double attack, Func<double> next)
    {
        int from = (int)(start * rate), count = (int)(length * rate);
        double fade = Math.Exp(-1 / (decay * rate)), level = amp, edge = Math.Max(1, attack * rate);
        double left = Math.Sqrt((1 - pan) / 2), right = Math.Sqrt((1 + pan) / 2);
        for (var i = 0; i < count && from + i < Left.Length; i++)
        {
            var value = next() * level * Math.Min(1, Math.Min(i, count - i) / edge);
            level *= fade;
            Left[from + i] += value * left;
            Right[from + i] += value * right;
        }
    }

    public double Rms()
    {
        double sum = 0;
        for (var i = 0; i < Left.Length; i++)
            sum += Left[i] * Left[i] + Right[i] * Right[i];
        return Math.Sqrt(sum / (2 * Left.Length));
    }
}
