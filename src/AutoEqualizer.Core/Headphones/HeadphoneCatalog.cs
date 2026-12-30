using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core.Headphones;

/// <summary>One model in the list. Its filters are only read when it's chosen.</summary>
public sealed class HeadphoneModel
{
    internal HeadphoneModel(string line)
    {
        var cells = line.Split('\t');
        (Vendor, var product, Author, Details, _filters) = (cells[0], cells[1], cells[2], cells[3], cells[4]);
        Name = $"{Vendor} {product}";
        Key = HeadphoneCatalog.Normalize(Name);
        ProductKey = HeadphoneCatalog.Normalize(product);
        BaseKey = HeadphoneCatalog.Normalize(Vendor + " " + Regex.Replace(product, @"\s*\(.*", ""));
    }

    private readonly string _filters;

    public string Vendor { get; }
    public string Name { get; }
    public string Author { get; }
    private string Details { get; }

    /// <summary>"Measured by Rtings", or what the correction aims for when that's what is known.</summary>
    public string Source => Details.StartsWith("Measured by ", StringComparison.Ordinal) ? Details
        : Author == "oratory1990" ? "Measured by oratory1990" : "Measured by Rtings";

    internal string Key { get; }
    internal string ProductKey { get; }
    internal string BaseKey { get; }

    public HeadphoneCorrection Correction() => new(Name, $"Filters by {Author}, {char.ToLowerInvariant(Source[0])}{Source[1..]}",
        [.. _filters.Split(';').Select(Read)]);

    private static PeqFilter Read(string text)
    {
        var numbers = text[1..].Split(',').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        var type = text[0] switch { 'L' => FilterType.LowShelf, 'H' => FilterType.HighShelf, _ => FilterType.Peak };
        return new PeqFilter(type, numbers[0], numbers[1], numbers[2]);
    }
}

/// <summary>
/// The headphones that someone measured, from OPRA (https://github.com/opra-project/OPRA, CC BY-SA 4.0). The list comes with
/// the app, so nothing is sent to look for a model. tools/make_headphones.py writes it.
/// </summary>
public sealed partial class HeadphoneCatalog
{
    private static readonly Lazy<HeadphoneCatalog> Shared = new(Load);
    public static HeadphoneCatalog Default => Shared.Value;

    public IReadOnlyList<HeadphoneModel> Models { get; }

    private HeadphoneCatalog(IReadOnlyList<HeadphoneModel> models) => Models = models;

    private static HeadphoneCatalog Load()
    {
        using var file = typeof(HeadphoneCatalog).Assembly.GetManifestResourceStream("AutoEqualizer.Core.Headphones.tsv.gz")!;
        using var reader = new StreamReader(new GZipStream(file, CompressionMode.Decompress));
        return new HeadphoneCatalog([.. reader.ReadToEnd().Split('\n').Select(line => new HeadphoneModel(line))]);
    }

    internal static string Normalize(string text) => string.Concat(text.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '+'));

    /// <summary>The models that have every word, the shortest names first.</summary>
    public IReadOnlyList<HeadphoneModel> Search(string text, int max)
    {
        var words = text.Split([' ', '-', '_', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Select(Normalize).Where(w => w.Length > 0).ToArray();
        if (words.Length == 0) return [];
        var all = string.Concat(words);
        return [.. Models.Where(m => words.All(m.Key.Contains))
            .OrderBy(m => m.Key == all || m.ProductKey == all ? 0 : m.Key.StartsWith(all, StringComparison.Ordinal) || m.ProductKey.StartsWith(all, StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(m => m.Name.Length).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Take(max)];
    }

    /// <summary>
    /// The model that an output's name says it is, or null. Only a whole name counts: a similar model can sound very
    /// different, so a guess is worse than nothing.
    /// </summary>
    public HeadphoneModel? Match(string output)
    {
        // The microphone mode of a Bluetooth headset only plays calls.
        if (output.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase)) return null;
        // "Headphones (2- JBL TUNE520BT Stereo)"
        var inner = Inside().Match(output);
        foreach (var name in inner.Success ? new[] { inner.Groups[1].Value, output } : [output])
        {
            var key = Normalize(Extra().Replace(name, ""));
            if (key.Length < 4) continue;
            if ((Only(Models.Where(m => m.Key == key)) ?? Only(Models.Where(m => m.BaseKey == key))) is { } model) return model;
            // Some don't say the brand: "WH-1000XM4". One word such as "Studio" could be anything, so it needs a number too.
            if (key.Any(char.IsLetter) && key.Any(char.IsDigit) && Only(Models.Where(m => m.ProductKey == key)) is { } product) return product;
        }
        return null;
    }

    private static HeadphoneModel? Only(IEnumerable<HeadphoneModel> found)
    {
        var models = found.Take(2).ToArray();
        return models.Length == 1 ? models[0] : null;
    }

    [GeneratedRegex(@"\((.+)\)\s*$")]
    private static partial Regex Inside();

    [GeneratedRegex(@"^\s*\d+\s*-\s+|^.*['’]s\s+|\s+Stereo\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Extra();
}
