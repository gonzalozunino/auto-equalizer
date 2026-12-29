using System.Globalization;

namespace AutoEqualizer.Core.Parametric;

public enum FilterType { Peak, LowShelf, HighShelf, LowPass, HighPass }

/// <summary>
/// One parametric filter. For shelves <see cref="Fc"/> is the center: half the gain is reached there.
/// Low and high passes have no gain.
/// </summary>
public sealed record PeqFilter
{
    public const double MinFc = 10, MaxFc = 20000, MaxGainDb = 20, MinQ = 0.1, MaxQ = 10;

    public FilterType Type { get; }
    public double Fc { get; }
    public double GainDb { get; }
    public double Q { get; }

    public PeqFilter(FilterType type, double fc, double gainDb, double q)
    {
        // Written so that NaN fails too.
        if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));
        if (!(fc >= MinFc && fc <= MaxFc)) throw new ArgumentOutOfRangeException(nameof(fc));
        if (!(Math.Abs(gainDb) <= MaxGainDb)) throw new ArgumentOutOfRangeException(nameof(gainDb));
        if (!(q >= MinQ && q <= MaxQ)) throw new ArgumentOutOfRangeException(nameof(q));
        if (type is FilterType.LowPass or FilterType.HighPass && gainDb != 0)
            throw new ArgumentException("A low or high pass has no gain.", nameof(gainDb));
        // Equalizer APO gets these same rounded values, so the curve worked out here is the one that plays.
        (Type, Fc, GainDb, Q) = (type, Math.Round(fc, 1), Math.Round(gainDb, 1), Math.Round(q, 2));
    }

    /// <summary>Gain in dB at a frequency. Biquads from Robert Bristow-Johnson's Audio EQ Cookbook.</summary>
    public double ResponseDb(double hz, int sampleRate)
    {
        // |H|² written with sin²(w/2) keeps its precision at low frequencies.
        return ResponseDb(Coefficients(sampleRate), Math.Pow(Math.Sin(Math.PI * hz / sampleRate), 2));
    }

    /// <param name="phi">sin²(π · frequency / sample rate): 0 at 0 Hz and 1 at half the sample rate.</param>
    internal static double ResponseDb((double B0, double B1, double B2, double A0, double A1, double A2) c, double phi)
    {
        var (b0, b1, b2, a0, a1, a2) = c;
        double Power(double c0, double c1, double c2) =>
            Math.Pow(c0 + c1 + c2, 2) - 4 * (c0 * c1 + 4 * c0 * c2 + c1 * c2) * phi + 16 * c0 * c2 * phi * phi;
        return 10 * Math.Log10(Math.Max(Power(b0, b1, b2), 1e-30) / Power(a0, a1, a2));
    }

    internal (double B0, double B1, double B2, double A0, double A1, double A2) Coefficients(int sampleRate)
    {
        if (!(sampleRate > 2 * Fc)) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        var a = Math.Pow(10, GainDb / 40);
        var w = 2 * Math.PI * Fc / sampleRate;
        var cos = Math.Cos(w);
        var alpha = Math.Sin(w) / (2 * Q);
        var s = 2 * Math.Sqrt(a) * alpha;
        return Type switch
        {
            FilterType.Peak => (1 + alpha * a, -2 * cos, 1 - alpha * a, 1 + alpha / a, -2 * cos, 1 - alpha / a),
            FilterType.LowShelf => (
                a * (a + 1 - (a - 1) * cos + s), 2 * a * (a - 1 - (a + 1) * cos), a * (a + 1 - (a - 1) * cos - s),
                a + 1 + (a - 1) * cos + s, -2 * (a - 1 + (a + 1) * cos), a + 1 + (a - 1) * cos - s),
            FilterType.HighShelf => (
                a * (a + 1 + (a - 1) * cos + s), -2 * a * (a - 1 + (a + 1) * cos), a * (a + 1 + (a - 1) * cos - s),
                a + 1 - (a - 1) * cos + s, 2 * (a - 1 - (a + 1) * cos), a + 1 - (a - 1) * cos - s),
            FilterType.LowPass => ((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha),
            _ => ((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha),
        };
    }

    /// <summary>The filter as an Equalizer APO line. LSC and HSC are its shelves with a center frequency.</summary>
    public string Render()
    {
        var name = Type switch
        {
            FilterType.Peak => "PK",
            FilterType.LowShelf => "LSC",
            FilterType.HighShelf => "HSC",
            FilterType.LowPass => "LPQ",
            _ => "HPQ",
        };
        var gain = Type is FilterType.LowPass or FilterType.HighPass
            ? "" : string.Create(CultureInfo.InvariantCulture, $" Gain {GainDb:0.0} dB");
        return string.Create(CultureInfo.InvariantCulture, $"Filter: ON {name} Fc {Fc:0.0} Hz{gain} Q {Q:0.00}");
    }
}
