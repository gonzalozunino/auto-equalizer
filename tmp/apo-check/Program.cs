// Renders full-scale tones through the real Equalizer APO (Benchmark.exe) and compares with ParametricEq's curve.
using System.Diagnostics;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Parametric;
var install = args[0]; var config = Path.Combine(install, "config");
Directory.CreateDirectory(config);
File.WriteAllText(Path.Combine(config, "config.txt"), ApoConfig.RenderMainConfig());
double[] hz = [20, 25, 31, 40, 50, 62, 70, 80, 105, 125, 160, 200, 250, 315, 400, 500, 700, 1000, 1400, 2000, 2800, 3000, 4000, 5000, 6500, 8000, 10000, 12500, 16000, 18000];
var random = new Random(20261229);
PeqFilter F(FilterType t, double f, double g, double q) => new(t, f, g, q);
var cases = new List<(string, Genre, ParametricEq)>
{
    ("low shelf", Genre.Flat, new([F(FilterType.LowShelf, 105, 6, 0.7)])),
    ("high shelf", Genre.Flat, new([F(FilterType.HighShelf, 8000, -5, 0.7)])),
    ("low pass", Genre.Flat, new([F(FilterType.LowPass, 5000, 0, 0.71)])),
    ("high pass", Genre.Flat, new([F(FilterType.HighPass, 50, 0, 1)])),
    ("plan example + Rock", Genre.Rock, new([F(FilterType.LowShelf, 105, 4, 0.7), F(FilterType.Peak, 70, 2.5, 1), F(FilterType.Peak, 250, -2, 1), F(FilterType.Peak, 3000, 1.5, 1.2), F(FilterType.Peak, 6500, -1.5, 2)])),
};
foreach (var genre in new[] { Genre.Metal, Genre.Electronic, Genre.Jazz })
    cases.Add(($"random + {genre}", genre, new(Enumerable.Range(0, 10).Select(i => F(i == 0 ? FilterType.LowShelf : i == 1 ? FilterType.HighShelf : FilterType.Peak,
        40 * Math.Pow(300, random.NextDouble()), random.NextDouble() * 12 - 6, 0.5 + random.NextDouble() * 3.5)))));
var ok = true;
foreach (var rate in new[] { 44100, 48000 })
foreach (var (name, genre, eq) in cases)
{
    var preset = DefaultPresets.For(genre);
    File.WriteAllText(Path.Combine(config, ApoConfig.PresetFileName), ApoConfig.RenderPreset(preset, filters: eq));
    var x = new short[hz.Length * rate * 2];
    for (var k = 0; k < hz.Length; k++) for (var n = 0; n < rate; n++)
    {
        var fade = Math.Min(1, Math.Min(n, rate - n) / (rate * 0.05));
        x[2 * (k * rate + n)] = x[2 * (k * rate + n) + 1] = (short)Math.Round(32760 * fade * Math.Sin(2 * Math.PI * hz[k] * n / rate));
    }
    WriteWav("in.wav", x, rate);
    var p = Process.Start(new ProcessStartInfo(Path.Combine(install, "Benchmark.exe"), ["--nopause", "-v", "-i", Path.GetFullPath("in.wav"), "-o", Path.GetFullPath("out.wav")]) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = install })!;
    var err = p.StandardError.ReadToEndAsync(); var log = p.StandardOutput.ReadToEnd() + err.Result; p.WaitForExit();
    if (cases[0].Item1 == name && rate == 44100) Console.WriteLine(File.ReadAllText(Path.Combine(config, ApoConfig.PresetFileName)) + log);
    var y = ReadWav("out.wav");
    double worst = 0, at = 0;
    for (var k = 0; k < hz.Length; k++)
    {
        double Level(short[] s) { double re = 0, im = 0; for (var n = rate / 4; n < rate * 3 / 4; n++) { var w = 0.5 - 0.5 * Math.Cos(4 * Math.PI * (n - rate / 4) / rate); var a = 2 * Math.PI * hz[k] * n / rate; re += w * s[2 * (k * rate + n)] * Math.Cos(a); im += w * s[2 * (k * rate + n)] * Math.Sin(a); } return 10 * Math.Log10(re * re + im * im + 1e-9); }
        var got = Level(y) - Level(x);
        var want = Math.Round(preset.PreampWith(eq), 1) + eq.ResponseDb(hz[k], rate) + Bands(preset, hz[k]);
        if (want < -45) continue; // Too close to 16-bit noise.
        if (Math.Abs(got - want) > Math.Abs(worst)) (worst, at) = (got - want, hz[k]);
    }
    var clipped = y.Count(s => s is >= 32767 or <= -32768);
    var peak = 20 * Math.Log10(y.Max(s => Math.Abs((int)s)) / 32768.0);
    var pass = Math.Abs(worst) <= 0.5 && clipped == 0;
    ok &= pass;
    Console.WriteLine($"RESULT {(pass ? "ok  " : "FAIL")} {rate} {name,-22} worst {worst:0.00} dB at {at} Hz, output peak {peak:0.0} dBFS, clipped {clipped}");
}
return ok ? 0 : 1;

static double Bands(EqPreset p, double hz)
{
    var b = EqBands.Frequencies;
    if (hz <= b[0]) return p.Gains[0]; if (hz >= b[^1]) return p.Gains[^1];
    var i = 1; while (b[i] < hz) i++;
    return p.Gains[i - 1] + (p.Gains[i] - p.Gains[i - 1]) * Math.Log(hz / b[i - 1]) / Math.Log((double)b[i] / b[i - 1]);
}
static void WriteWav(string path, short[] x, int rate)
{
    using var w = new BinaryWriter(File.Create(path));
    w.Write("RIFF"u8); w.Write(36 + x.Length * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16); w.Write("data"u8); w.Write(x.Length * 2);
    foreach (var s in x) w.Write(s);
}
static short[] ReadWav(string path)
{
    var b = File.ReadAllBytes(path); var i = 12;
    while (System.Text.Encoding.ASCII.GetString(b, i, 4) != "data") i += 8 + BitConverter.ToInt32(b, i + 4);
    var y = new short[BitConverter.ToInt32(b, i + 4) / 2]; Buffer.BlockCopy(b, i + 8, y, 0, y.Length * 2); return y;
}
