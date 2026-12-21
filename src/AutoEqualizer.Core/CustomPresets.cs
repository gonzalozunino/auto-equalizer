using System.Text.Json;

namespace AutoEqualizer.Core;

/// <summary>A preset the user made. Gains in dB, one per <see cref="EqBands.Frequencies"/>.</summary>
public sealed record CustomPreset(string Name, double[] Gains)
{
    public EqPreset ToEqPreset() => EqPreset.Create(Genre.Flat, Gains);
}

/// <summary>Loads and saves the user's own presets as JSON.</summary>
public sealed class CustomPresetStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public List<CustomPreset> Load()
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
