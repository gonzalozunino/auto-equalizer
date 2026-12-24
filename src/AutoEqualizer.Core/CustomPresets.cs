using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core;

/// <summary>A preset the user made. Gains in dB, one per <see cref="EqBands.Frequencies"/>.</summary>
/// <param name="LearnedFrom">
/// Name of the genre it was made from, if an output's learned changes should keep applying to the bands left as shipped.
/// Text, so that a genre this version doesn't know can't lose the whole file.
/// </param>
public sealed record CustomPreset(string Name, double[] Gains, string? LearnedFrom = null)
{
    [JsonIgnore]
    public Genre? Source => Enum.TryParse<Genre>(LearnedFrom, out var genre) && Enum.IsDefined(genre) ? genre : null;

    /// <summary>Name of the built-in preset used whenever no genre is found. It can be edited but not renamed or deleted.</summary>
    public const string DefaultName = "Default";

    public bool IsDefault => string.Equals(Name, DefaultName, StringComparison.OrdinalIgnoreCase);

    public EqPreset ToEqPreset() => EqPreset.Create(Genre.Flat, Gains);

    /// <summary>The Default preset as shipped: flat.</summary>
    public static CustomPreset NewDefault() => new(DefaultName, new double[EqBands.Count]);
}

/// <summary>Loads and saves the user's own presets as JSON.</summary>
public sealed class CustomPresetStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>The user's presets, always with Default first.</summary>
    public List<CustomPreset> Load() => WithDefaultFirst(Read());

    private List<CustomPreset> Read()
    {
        try
        {
            if (!File.Exists(path)) return [];
            var items = JsonSerializer.Deserialize<List<CustomPreset>>(File.ReadAllText(path)) ?? [];
            // Drop anything malformed rather than crash on a hand-edited file.
            return items.Where(p => !string.IsNullOrWhiteSpace(p.Name) && p.Gains?.Length == EqBands.Count)
                .Select(p => p with { Gains = p.Gains.Select(g => Math.Clamp(g, EqPreset.MinGain, EqPreset.MaxGain)).ToArray() })
                .ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Puts one Default at the front (flat if missing) and drops any duplicate of it.</summary>
    internal static List<CustomPreset> WithDefaultFirst(IEnumerable<CustomPreset> items)
    {
        var list = items.ToList();
        var found = list.FirstOrDefault(p => p.IsDefault);
        var def = found is null ? CustomPreset.NewDefault() : found with { Name = CustomPreset.DefaultName };
        return [def, .. list.Where(p => !p.IsDefault)];
    }

    public void Save(IEnumerable<CustomPreset> presets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(presets.ToList(), Options));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>"My preset 3": the first free number, so names never collide.</summary>
    public static string NextName(IEnumerable<CustomPreset> existing)
    {
        var names = existing.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; ; i++)
            if (!names.Contains($"My preset {i}")) return $"My preset {i}";
    }
}
