using System.Security.Cryptography;
using System.Text;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core.Headphones;

/// <summary>Filters that bring a pair of headphones closer to a reference. They fix the equipment: taste goes on top.</summary>
/// <param name="Credit">Who made the filters and who measured. Empty for the user's own file.</param>
public sealed record HeadphoneCorrection(string Name, string Credit, IReadOnlyList<PeqFilter> Filters)
{
    /// <summary>Leaves room for the filters that change one song: <see cref="ParametricEq.MaxFilters"/>.</summary>
    public const int MaxFilters = 20;

    public bool IsOwnFile => Credit.Length == 0;

    /// <summary>The same for the same filters, whatever the name.</summary>
    public string Id { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', Filters.Select(f => f.Render())))))[..16];

    /// <param name="amount">From 0 to 1. Low and high passes have no gain to scale, so they stay whole.</param>
    public ParametricEq At(double amount) => new(Filters.Select(f => new PeqFilter(f.Type, f.Fc, f.GainDb * amount, f.Q)));

    /// <summary>Low and high passes, which <see cref="At"/> leaves whole.</summary>
    public bool HasPasses => Filters.Any(f => f.Type is FilterType.LowPass or FilterType.HighPass);

    /// <summary>The most it raises or lowers anything from 25 Hz to 16 kHz, in dB, without those passes.</summary>
    public double LargestDb => _largest ??= Enumerable.Range(0, 120).Max(i => Math.Abs(Filters
        .Where(f => f.Type is not (FilterType.LowPass or FilterType.HighPass)).Sum(f => f.ResponseDb(25 * Math.Pow(16000 / 25.0, i / 119.0), 48000))));
    private double? _largest;

    /// <summary>What the correction does, from low to high, for people who don't read curves. Up to three lines.</summary>
    public IReadOnlyList<(string Part, string Text)> Describe()
    {
        var eq = At(1);
        return [.. Parts.Select(part =>
            {
                var points = Enumerable.Range(0, 25).Select(i => part.From * Math.Pow(part.To / part.From, i / 24.0)).ToArray();
                var levels = points.Select(hz => eq.ResponseDb(hz)).ToArray();
                var at = Array.IndexOf(levels, levels.MaxBy(Math.Abs));
                return (part.Name, Hz: points[at], Db: levels[at]);
            })
            .Where(p => Math.Abs(p.Db) >= 1.5)
            .Select((p, order) => (p, order)).OrderByDescending(x => Math.Abs(x.p.Db)).Take(3).OrderBy(x => x.order)
            .Select(x => (x.p.Name, $"{(x.p.Db > 0 ? "Comes up short" : "Too strong")} near {Hz(x.p.Hz)}. The correction {(x.p.Db > 0 ? "adds" : "takes off")} {FormattableString.Invariant($"{Math.Abs(x.p.Db):0.0}")} dB."))];
    }

    private static readonly (string Name, double From, double To)[] Parts =
        [("Deep bass", 25, 60), ("Bass", 65, 200), ("Low mids", 220, 700), ("Mids", 750, 1800), ("Upper mids", 1900, 5500), ("Treble", 6000, 15000)];

    private static string Hz(double hz) => hz < 1000 ? $"{Math.Round(hz / 5) * 5:0} Hz" : FormattableString.Invariant($"{hz / 1000:0.#} kHz");
}
