using System.Numerics;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core.Listening;

/// <summary>
/// Listens to one song and measures its tone, its perceived loudness (ITU-R BS.1770) and its contrast (EBU Tech 3342).
/// Samples are dropped as soon as they are added to the totals. Not thread safe.
/// </summary>
public sealed class SongListener
{
    /// <summary>The only format it takes: interleaved stereo at this rate.</summary>
    public const int Rate = 48000;
    public const double SecondsNeeded = 20;
    /// <summary>After this the result no longer moves, so the rest only feeds the live bars and the last seconds.</summary>
    public const double SecondsMax = 600;
    /// <summary>What a comparison repeats.</summary>
    public const double SecondsRecent = 4;
    private const double SecondsForContrast = 60;
    private const int Size = 8192, Half = Size / 2, Step = Rate / 10;
    private const double SilenceDb = -80;

    private static readonly double[] Window = [.. Enumerable.Range(0, Size).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size))];
    private static readonly (double From, double To)[] BandEdges = [.. EqBands.Frequencies.Select(f => (f / Math.Sqrt(2), Math.Min(f * Math.Sqrt(2), 20000)))];
    private static readonly double[] TypicalBands = [.. BandEdges.Select(e => Sum(TypicalPower, e.From, e.To))];
    private static readonly double[] TypicalZones = [.. SongZone.All.Select(z => Sum(TypicalPower, z.From, z.To))];

    private static readonly (double From, double To)[] DetailEdges =
        [.. SongReading.DetailHz.Select(f => (f * Math.Pow(2, -1.0 / 6), f * Math.Pow(2, 1.0 / 6)))];
    private static readonly double[] TypicalDetail = [.. DetailEdges.Select(e => Sum(TypicalPower, e.From, e.To))];

    private readonly Complex[] _buffer = new Complex[Size]; // Left in the real part, right in the imaginary one.
    private readonly Complex[] _work = new Complex[Size];
    private readonly double[] _power = new double[Half], _last = new double[Half];
    private readonly KWeighting _left = new(), _right = new();
    /// <summary>The bands of the last <see cref="SecondsRecent"/>, one row for each transform. Numbers only, like the totals.</summary>
    private readonly double[][] _recent = [.. Enumerable.Range(0, (int)(SecondsRecent * Rate - Size) / Half + 1).Select(_ => new double[BandEdges.Length])];
    private int _transforms; // Since the start or the last gap.
    private int _totalTransforms;
    private readonly List<double> _steps = []; // K-weighted energy of each 100 ms.
    private int _filled, _stepFrames;
    private double _stepEnergy, _stepPlain, _peak;

    /// <summary>Music heard, without silences.</summary>
    public double Seconds => _steps.Count / 10.0;

    public bool IsReady => Seconds >= SecondsNeeded;
    public bool IsDone => Seconds >= SecondsMax;

    public void Push(ReadOnlySpan<float> stereo)
    {
        if (stereo.Length % 2 != 0) throw new ArgumentException("Expected complete stereo frames.");
        for (var i = 0; i < stereo.Length; i += 2)
        {
            double l = float.IsFinite(stereo[i]) ? stereo[i] : 0, r = float.IsFinite(stereo[i + 1]) ? stereo[i + 1] : 0;
            _buffer[_filled++] = new Complex(l, r);
            if (_filled == Size) Transform();
            if (IsDone) continue;

            _peak = Math.Max(_peak, Math.Max(Math.Abs(l), Math.Abs(r)));
            double kl = _left.Next(l), kr = _right.Next(r);
            _stepEnergy += kl * kl + kr * kr;
            _stepPlain += l * l + r * r;
            if (++_stepFrames < Step) continue;
            if (Db(_stepPlain / Step) > SilenceDb) _steps.Add(_stepEnergy / Step);
            _stepFrames = 0;
            _stepEnergy = _stepPlain = 0;
        }
    }

    /// <summary>The result so far, or null before <see cref="SecondsNeeded"/>.</summary>
    public SongReading? Read()
    {
        if (!IsReady) return null;
        double[] Against(double[] typical, Func<int, (double From, double To)> edges) =>
            [.. typical.Select((t, i) => Db(Sum(k => _power[k], edges(i).From, edges(i).To)) - Db(t))];
        var bands = Against(TypicalBands, i => BandEdges[i]);
        var zones = Against(TypicalZones, i => (SongZone.All[i].From, SongZone.All[i].To));
        // The volume says nothing about the tone, so the level to compare from is the middle of the six zones: one loud zone
        // doesn't move it, as an average would.
        var middle = zones.Order().ToArray();
        var level = (middle[2] + middle[3]) / 2;
        return new SongReading([.. bands.Select(b => b - level)], [.. zones.Select(z => z - level)],
            20 * Math.Log10(Math.Max(_peak, 1e-9)) - Loudness(), Seconds >= SecondsForContrast ? Contrast() : null, Seconds)
        {
            Detail = [.. Against(TypicalDetail, i => DetailEdges[i]).Select(d => d - level)],
        };
    }

    /// <summary>
    /// The last four seconds against typical music, in dB for each equalizer band, or null if it hasn't heard that much without
    /// a gap. Only the balance between bands means something: the level depends on the player's volume.
    /// </summary>
    public IReadOnlyList<double>? Recent()
    {
        if (_transforms < _recent.Length) return null;
        double[] bands = [.. TypicalBands.Select((t, i) => Db(_recent.Sum(row => row[i])) - Db(t))];
        return bands.Max() < SilenceDb ? null : bands;
    }

    /// <summary>Mean power over this listener's lifetime, relative to typical bands.
    /// For comparison diagnostics, optionally predict the filtered spectrum before preamp.</summary>
    public double[]? ComparisonBands(EqPreset? preset = null, ParametricEq? filters = null)
    {
        if (_totalTransforms == 0 || Seconds == 0) return null;
        double PowerAt(int k)
        {
            var hz = k * (double)Rate / Size;
            var db = (preset is null ? 0 : ParametricEq.BandsDb(preset, hz)) + (filters?.ResponseDb(hz) ?? 0);
            return db == 0 ? _power[k] : _power[k] * Math.Pow(10, db / 10);
        }
        return [.. BandEdges.Select((edge, i) =>
            Db(Sum(PowerAt, edge.From, edge.To) / _totalTransforms) - Db(TypicalBands[i]))];
    }

    /// <summary>What comes next doesn't follow what was heard last. The totals stay.</summary>
    public void Break()
    {
        (_transforms, _filled) = (0, 0);
        Volatile.Write(ref _latest, null);
    }

    /// <summary>Integrated loudness in LUFS. It includes the player's own volume.</summary>
    public double Loudness()
    {
        var blocks = Blocks(4, 1).Where(e => Lufs(e) > -70).ToArray();
        if (blocks.Length == 0) return -70;
        var gate = Lufs(blocks.Average()) - 10;
        return Lufs(blocks.Where(e => Lufs(e) > gate).Average());
    }

    private double Contrast()
    {
        var blocks = Blocks(30, 10).Where(e => Lufs(e) > -70).ToArray();
        if (blocks.Length == 0) return 0;
        var gate = Lufs(blocks.Average()) - 20;
        var levels = blocks.Select(Lufs).Where(l => l > gate).Order().ToArray();
        double At(double share) => levels[(int)Math.Round((levels.Length - 1) * share)];
        return At(0.95) - At(0.10);
    }

    private IEnumerable<double> Blocks(int length, int hop)
    {
        for (var start = 0; start + length <= _steps.Count; start += hop)
        {
            double sum = 0;
            for (var i = start; i < start + length; i++) sum += _steps[i];
            yield return sum / length;
        }
    }

    public const int SpectrumCount = 64;
    private const double SpectrumFrom = 22.1, SpectrumTo = 20000;
    private static readonly double[] SpectrumEdges =
        [.. Enumerable.Range(0, SpectrumCount + 1).Select(i => SpectrumEdgeHz(i) * Size / Rate)];

    /// <summary>Where a bar starts, or where the last one ends. Every bar covers the same share of an octave.</summary>
    public static double SpectrumEdgeHz(int edge) => SpectrumFrom * Math.Pow(SpectrumTo / SpectrumFrom, (double)edge / SpectrumCount);

    /// <summary>The power in each bar. In the bass a bar is narrower than a bin, so the power between two bins is interpolated.</summary>
    private static double[] Spectrum(double[] power)
    {
        var bars = new double[SpectrumCount];
        for (var i = 0; i < bars.Length; i++)
        {
            double from = SpectrumEdges[i], end = SpectrumEdges[i + 1];
            while (from < end)
            {
                var bin = (int)from;
                var to = Math.Min(bin + 1, end);
                var middle = (from + to) / 2 - bin;
                bars[i] += (power[bin] + (power[bin + 1] - power[bin]) * middle) * (to - from);
                from = to;
            }
        }
        return bars;
    }

    private double[]? _latest;
    public IReadOnlyList<double>? LatestPower => Volatile.Read(ref _latest);

    private void Transform()
    {
        for (var i = 0; i < Size; i++) _work[i] = _buffer[i] * Window[i];
        Fft(_work);
        // With one channel in each part, a bin and its mirror add up to twice the power of both channels.
        for (var k = 1; k < Half; k++) _last[k] = Power(_work[k]) + Power(_work[Size - k]);
        if (!IsDone)
        {
            for (var k = 1; k < Half; k++) _power[k] += _last[k];
            _totalTransforms++;
        }
        var recent = _recent[_transforms++ % _recent.Length];
        for (var i = 0; i < recent.Length; i++) recent[i] = Sum(k => _last[k], BandEdges[i].From, BandEdges[i].To);
        Volatile.Write(ref _latest, Spectrum(_last));
        Array.Copy(_buffer, Half, _buffer, 0, Half); // The windows overlap by half.
        _filled = Half;
    }

    private static double Sum(Func<int, double> power, double from, double to)
    {
        double sum = 0;
        for (var k = (int)Math.Ceiling(from * Size / Rate); k < Math.Min(Half, to * Size / Rate); k++) sum += power(k);
        return sum;
    }

    /// <summary>
    /// The average spectrum of commercial music, per bin. From 100 Hz to 4 kHz it falls 5 dB per octave, as measured on
    /// 772 hits (Pestana et al., AES 135, 2013). The paper describes the ends without giving numbers, so those are estimates.
    /// </summary>
    internal static double TypicalDb(double hz)
    {
        ReadOnlySpan<(double Hz, double Db)> points =
            [(20, -16), (30, -6), (60, 0), (100, 0), (4000, -5 * Math.Log2(40)), (8000, -34.5), (16000, -48), (20000, -60)];
        if (hz <= points[0].Hz) return points[0].Db;
        for (var i = 1; i < points.Length; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            if (hz <= b.Hz) return a.Db + (b.Db - a.Db) * Math.Log(hz / a.Hz) / Math.Log(b.Hz / a.Hz);
        }
        return points[^1].Db;
    }

    /// <summary>What the filters of <see cref="KWeighting"/> do at a frequency, in dB.</summary>
    internal static double KWeightDb(double hz)
    {
        var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / Rate);
        var shelf = (1.53512485958697 - 2.69169618940638 * z + 1.19839281085285 * z * z) / (1 - 1.69065929318241 * z + 0.73248077421585 * z * z);
        var pass = (1 - 2 * z + z * z) / (1 - 1.99004745483398 * z + 0.99007225036621 * z * z);
        return Db(Power(shelf * pass));
    }

    private static double TypicalPower(int bin) => Math.Pow(10, TypicalDb(bin * (double)Rate / Size) / 10);

    private static double Power(Complex c) => c.Real * c.Real + c.Imaginary * c.Imaginary;
    private static double Db(double power) => 10 * Math.Log10(Math.Max(power, 1e-20));
    private static double Lufs(double energy) => -0.691 + Db(energy);

    private static readonly Complex[] Twiddles = [.. Enumerable.Range(0, Half).Select(i => Complex.FromPolarCoordinates(1, -2 * Math.PI * i / Size))];

    private static void Fft(Complex[] x)
    {
        for (int i = 1, j = 0; i < Size; i++)
        {
            var bit = Half;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j |= bit;
            if (i < j) (x[i], x[j]) = (x[j], x[i]);
        }
        for (var length = 2; length <= Size; length <<= 1)
            for (var start = 0; start < Size; start += length)
                for (var i = 0; i < length / 2; i++)
                {
                    var a = x[start + i];
                    var b = x[start + i + length / 2] * Twiddles[i * (Size / length)];
                    x[start + i] = a + b;
                    x[start + i + length / 2] = a - b;
                }
    }

    /// <summary>The two filters of BS.1770 that make the level follow what the ear perceives, at 48 kHz.</summary>
    private sealed class KWeighting
    {
        private double _a1, _a2, _b1, _b2;

        public double Next(double x)
        {
            var s = x + 1.69065929318241 * _a1 - 0.73248077421585 * _a2;
            var shelf = 1.53512485958697 * s - 2.69169618940638 * _a1 + 1.19839281085285 * _a2;
            (_a2, _a1) = (_a1, s);
            var p = shelf + 1.99004745483398 * _b1 - 0.99007225036621 * _b2;
            var y = p - 2 * _b1 + _b2;
            (_b2, _b1) = (_b1, p);
            return y;
        }
    }
}
