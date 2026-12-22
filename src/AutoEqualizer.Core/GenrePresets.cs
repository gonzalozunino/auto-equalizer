namespace AutoEqualizer.Core;

/// <summary>The sound of each genre: the user's edit if there is one, else the preset as shipped.</summary>
public sealed class GenrePresets
{
    private readonly string? _path;
    private readonly Dictionary<Genre, double[]> _edited = new();

    public GenrePresets(string? path = null)
    {
        _path = path;
        if (path is null) return;
        // Keyed by name, so a genre this version doesn't know is skipped instead of losing the whole file.
        foreach (var (name, gains) in JsonFile.Load<Dictionary<string, double[]?>>(path) ?? [])
            if (Enum.TryParse<Genre>(name, out var genre) && Enum.IsDefined(genre) && gains?.Length == EqBands.Count)
                SetInMemory(genre, gains);
    }

    public IReadOnlyList<double> GainsFor(Genre genre) =>
        _edited.TryGetValue(genre, out var gains) ? gains : DefaultPresets.For(genre).Gains;

    public bool IsEdited(Genre genre) => _edited.ContainsKey(genre);

    /// <summary>Saves the user's version of a genre. Saving the original sound again removes the edit.</summary>
    public void Set(Genre genre, IReadOnlyList<double> gains)
    {
        SetInMemory(genre, gains);
        if (_path is not null) JsonFile.Save(_path, _edited.ToDictionary(e => e.Key.ToString(), e => e.Value));
    }

    private void SetInMemory(Genre genre, IReadOnlyList<double> gains)
    {
        var clamped = EqPreset.Create(genre, gains.ToArray()).Gains.ToArray();
        if (clamped.SequenceEqual(DefaultPresets.For(genre).Gains)) _edited.Remove(genre);
        else _edited[genre] = clamped;
    }
}
