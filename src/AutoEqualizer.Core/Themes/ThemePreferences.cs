using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core.Themes;

/// <summary>Serializes enums as strings and falls back to <c>default(T)</c> on unknown values so settings survive downgrades.</summary>
public sealed class FallbackEnumJsonConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String &&
            Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var parsed) &&
            Enum.IsDefined(parsed))
        {
            return parsed;
        }
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var num))
        {
            var val = (T)Enum.ToObject(typeof(T), num);
            if (Enum.IsDefined(val)) return val;
        }
        reader.Skip();
        return default;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

/// <summary>Visual personality of the Listening Room workspace.</summary>
[JsonConverter(typeof(FallbackEnumJsonConverter<VisualTheme>))]
public enum VisualTheme
{
    Graphite,
    WarmSilver,
    Pressing,
}

/// <summary>Light or dark surface polarity, or following the Windows app theme.</summary>
[JsonConverter(typeof(FallbackEnumJsonConverter<AppearanceMode>))]
public enum AppearanceMode
{
    System,
    Light,
    Dark,
}

/// <summary>How much decorative motion the interface uses, further bounded by Windows animation settings.</summary>
[JsonConverter(typeof(FallbackEnumJsonConverter<MotionMode>))]
public enum MotionMode
{
    Full,
    Reduced,
    Off,
}

/// <summary>Opaque sRGB color.</summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public RgbaColor WithAlpha(byte a) => new(R, G, B, a);

    public RgbaColor WithOpacity(double opacity) =>
        new(R, G, B, (byte)Math.Clamp(Math.Round(opacity * 255.0), 0, 255));

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public static RgbColor FromHex(string hex)
    {
        var span = hex.AsSpan().Trim();
        if (span.StartsWith("#")) span = span[1..];
        if (span.Length != 6)
            throw new FormatException($"Expected 6-digit hex color, got '{hex}'.");
        return new RgbColor(
            Convert.ToByte(span[0..2].ToString(), 16),
            Convert.ToByte(span[2..4].ToString(), 16),
            Convert.ToByte(span[4..6].ToString(), 16));
    }
}

/// <summary>sRGB color with alpha channel.</summary>
public readonly record struct RgbaColor(byte R, byte G, byte B, byte A)
{
    public static RgbaColor Transparent => new(0, 0, 0, 0);

    public static RgbaColor FromHex(string hex)
    {
        var span = hex.AsSpan().Trim();
        if (span.StartsWith("#")) span = span[1..];
        if (span.Length == 6)
        {
            var rgb = RgbColor.FromHex(hex);
            return new RgbaColor(rgb.R, rgb.G, rgb.B, 255);
        }
        if (span.Length != 8)
            throw new FormatException($"Expected 6- or 8-digit hex color, got '{hex}'.");
        return new RgbaColor(
            Convert.ToByte(span[2..4].ToString(), 16),
            Convert.ToByte(span[4..6].ToString(), 16),
            Convert.ToByte(span[6..8].ToString(), 16),
            Convert.ToByte(span[0..2].ToString(), 16));
    }
}

/// <summary>Effective UI animation durations after combining user preference with Windows settings.</summary>
public sealed record MotionTimings(
    MotionMode EffectiveMode,
    int SurfaceMs,
    int ControlMs,
    int LoungeChromeMs,
    bool AllowsLiveVisualizer,
    bool AllowsCurveTransitions)
{
    public static MotionTimings Resolve(MotionMode preference, bool systemAnimationsEnabled)
    {
        if (preference == MotionMode.Off)
            return new MotionTimings(MotionMode.Off, 0, 0, 0, false, false);

        if (preference == MotionMode.Reduced || !systemAnimationsEnabled)
            return new MotionTimings(MotionMode.Reduced, 100, 100, 100, false, true);

        return new MotionTimings(MotionMode.Full, 200, 140, 340, true, true);
    }
}

/// <summary>Dominant perceptual hue/chroma extracted locally from album cover pixels.</summary>
public readonly record struct AlbumColorSeed(double Hue, double Chroma, bool IsNeutral)
{
    public const double MaxChroma = 0.15;
    public const double NeutralChromaThreshold = 0.03;

    public static AlbumColorSeed Neutral => new(215.0, 0.0, true);

    /// <summary>
    /// Extracts a single restrained perceptual color seed from 32-bit BGRA cover pixels.
    /// Runs locally with bounded strided sampling (at most ~4,096 pixels) and zero heap allocations.
    /// </summary>
    public static AlbumColorSeed Extract(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4)
            return Neutral;

        const int binCount = 36; // 10-degree hue buckets.
        Span<double> binWeight = stackalloc double[binCount];
        Span<double> binSin = stackalloc double[binCount];
        Span<double> binCos = stackalloc double[binCount];
        Span<double> binChromaSum = stackalloc double[binCount];

        var step = Math.Max(1, Math.Max(width, height) / 64);
        int opaqueCount = 0;

        for (int y = 0; y < height; y += step)
        {
            int rowOffset = y * width * 4;
            for (int x = 0; x < width; x += step)
            {
                int i = rowOffset + x * 4;
                byte a = bgra[i + 3];
                if (a < 180) continue;
                opaqueCount++;

                var (l, c, h) = Oklch.FromRgb(new RgbColor(bgra[i + 2], bgra[i + 1], bgra[i]));
                if (l < 0.14 || l > 0.94 || c < 0.025) continue;

                // Favor balanced mid-tones over near-black shadows or blown highlights.
                double lWeight = 1.0 - Math.Abs(l - 0.56) * 1.1;
                if (lWeight <= 0.05) continue;

                double w = c * c * lWeight;
                int bin = ((int)Math.Floor(h / 10.0) % binCount + binCount) % binCount;
                double rad = h * (Math.PI / 180.0);

                binWeight[bin] += w;
                binSin[bin] += Math.Sin(rad) * w;
                binCos[bin] += Math.Cos(rad) * w;
                binChromaSum[bin] += c * w;
            }
        }

        if (opaqueCount == 0) return Neutral;

        int bestBin = -1;
        double bestScore = 0;
        for (int b = 0; b < binCount; b++)
        {
            // Smooth with immediate neighboring bins so colors near a 10° boundary stay unified.
            int prev = (b + binCount - 1) % binCount;
            int next = (b + 1) % binCount;
            double score = binWeight[b] + 0.45 * (binWeight[prev] + binWeight[next]);
            if (score > bestScore)
            {
                bestScore = score;
                bestBin = b;
            }
        }

        if (bestBin < 0 || bestScore <= 1e-6) return Neutral;

        int pBin = (bestBin + binCount - 1) % binCount;
        int nBin = (bestBin + 1) % binCount;
        double totalW = binWeight[bestBin] + 0.5 * (binWeight[pBin] + binWeight[nBin]);
        if (totalW <= 1e-6) return Neutral;

        double sumSin = binSin[bestBin] + 0.5 * (binSin[pBin] + binSin[nBin]);
        double sumCos = binCos[bestBin] + 0.5 * (binCos[pBin] + binCos[nBin]);
        double avgChroma = (binChromaSum[bestBin] + 0.5 * (binChromaSum[pBin] + binChromaSum[nBin])) / totalW;

        if (avgChroma < NeutralChromaThreshold) return Neutral;

        double hue = Math.Atan2(sumSin, sumCos) * (180.0 / Math.PI);
        if (hue < 0) hue += 360.0;

        double clampedChroma = Math.Clamp(avgChroma, NeutralChromaThreshold, MaxChroma);
        return new AlbumColorSeed(Math.Round(hue, 1), Math.Round(clampedChroma, 4), false);
    }
}
