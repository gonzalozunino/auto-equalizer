using System.Globalization;
using System.Text.RegularExpressions;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core.Headphones;

/// <summary>
/// Reads the filters in a text file for Equalizer APO, as AutoEq, squig.link and Room EQ Wizard write them. The pre-amp in it
/// is left out: the app works out its own for everything that plays.
/// </summary>
public static partial class FilterFile
{
    /// <summary>Far more than twenty lines of text. A bigger file is something else.</summary>
    public const int MaxLength = 100_000;

    /// <summary>The filters, or what is wrong in words for the user. A file is used whole or not at all.</summary>
    public static (IReadOnlyList<PeqFilter> Filters, string? Error) Read(string text)
    {
        if (text.Length > MaxLength) return ([], NoFilters);
        var filters = new List<PeqFilter>();
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("GraphicEQ:", StringComparison.OrdinalIgnoreCase))
                return ([], "This file has a graphic equalizer. Export it as parametric filters and try again.");
            if (Elsewhere().IsMatch(line))
                return ([], $"Line {i + 1} needs more than filters: “{Short(line)}”. Remove it and try again.");
            var match = Line().Match(line);
            if (!match.Success) continue; // The pre-amp, comments and what other programs write at the top.
            var rest = match.Groups["rest"].Value.Trim();
            if (match.Groups["on"].Value.Equals("OFF", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("None", StringComparison.OrdinalIgnoreCase) || rest.Length == 0) continue;
            if (ReadFilter(rest) is not { } filter)
                return ([], $"Line {i + 1} has a filter the app can’t play: “{Short(line)}”.");
            filters.Add(filter);
            if (filters.Count > HeadphoneCorrection.MaxFilters) return ([], $"This file has more than {HeadphoneCorrection.MaxFilters} filters.");
        }
        return filters.Count > 0 ? (filters, null) : ([], NoFilters);
    }

    private const string NoFilters = "No filters found in this file. It needs lines like “Filter 1: ON PK Fc 105 Hz Gain 3.0 dB Q 0.70”.";

    private static PeqFilter? ReadFilter(string text)
    {
        FilterType? type = text.Split([' ', '\t'], 2)[0].ToUpperInvariant() switch
        {
            "PK" or "PEQ" or "MODAL" => FilterType.Peak,
            "LS" or "LSC" or "LSQ" => FilterType.LowShelf,
            "HS" or "HSC" or "HSQ" => FilterType.HighShelf,
            "LP" or "LPQ" => FilterType.LowPass,
            "HP" or "HPQ" => FilterType.HighPass,
            _ => null,
        };
        if (type is null || Slope().IsMatch(text) || Number(Fc(), text) is not { } fc) return null;
        var pass = type is FilterType.LowPass or FilterType.HighPass;
        var gain = Number(Gain(), text);
        if (gain is null && !pass) return null;
        var q = Number(Q(), text);
        if (q is null && Number(Octaves(), text) is { } octaves) q = Math.Sqrt(Math.Pow(2, octaves)) / (Math.Pow(2, octaves) - 1);
        // Without one, a shelf or a pass has the usual slope. A peak can be any width.
        if (q is null && type == FilterType.Peak) return null;
        try { return new PeqFilter(type.Value, fc, pass ? 0 : gain!.Value, q ?? 0.71); }
        catch (ArgumentException) { return null; }
    }

    private static double? Number(Regex pattern, string text)
    {
        if (pattern.Match(text) is not { Success: true } match) return null;
        var number = match.Groups[1].Value;
        // "1,234.5" and "1,234 Hz" are thousands, and "105,5" is how some countries write 105.5.
        number = number.Contains('.') || Thousands().IsMatch(number) ? number.Replace(",", "") : number.Replace(',', '.');
        return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static string Short(string line) => line.Length <= 60 ? line : line[..59] + "…";

    [GeneratedRegex(@"^Filter\s*\d*\s*:\s*(?<on>ON|OFF)\b(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Line();

    // One ear, one device, another file or impulse responses: played as plain filters it would sound wrong.
    [GeneratedRegex(@"^(Include|Convolution|Copy|Channel|Device|Stage|If|Eval)\s*:(?!\s*all\s*$)", RegexOptions.IgnoreCase)]
    private static partial Regex Elsewhere();

    [GeneratedRegex(@"\bFc\s+([\d.,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Fc();

    [GeneratedRegex(@"\bGain\s+([-+]?[\d.,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Gain();

    [GeneratedRegex(@"\bQ\s+([\d.,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Q();

    [GeneratedRegex(@"\bBW\s+Oct\s+([\d.,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Octaves();

    [GeneratedRegex(@"^\w+\s+[\d.]+\s*dB", RegexOptions.IgnoreCase)]
    private static partial Regex Slope();

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+$")]
    private static partial Regex Thousands();
}
