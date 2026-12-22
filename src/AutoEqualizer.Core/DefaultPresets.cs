namespace AutoEqualizer.Core;

/// <summary>Starting presets per genre. Bands: 31, 62, 125, 250, 500, 1k, 2k, 4k, 8k, 16k Hz.</summary>
public static class DefaultPresets
{
    private static readonly Dictionary<Genre, EqPreset> Presets = new[]
    {
        EqPreset.Create(Genre.Flat,       0,  0,  0,  0,  0,  0,  0,  0,  0,  0),
        EqPreset.Create(Genre.Rock,       3,  4,  3,  1, -1,  0,  2,  3,  3,  2),
        EqPreset.Create(Genre.Metal,      3,  5,  3, -1, -3, -1,  2,  4,  4,  3),
        EqPreset.Create(Genre.Pop,        1,  2,  1, -1,  0,  2,  3,  2,  2,  3),
        EqPreset.Create(Genre.HipHop,      5,  5,  3,  0, -1, -1,  0,  1,  2,  2),
        EqPreset.Create(Genre.Electronic, 5,  5,  1, -1, -2,  0,  1,  2,  4,  5),
        EqPreset.Create(Genre.Jazz,       2,  3,  3,  2,  0, -1,  0,  1,  1,  1),
        EqPreset.Create(Genre.Classical,  1,  1,  0,  0,  0,  0,  0,  1,  2,  3),
        EqPreset.Create(Genre.Acoustic,   0,  1,  2,  1,  0,  1,  2,  3,  2,  1),
        EqPreset.Create(Genre.Latin,      3,  5,  1, -1,  0,  1,  1,  2,  4,  2),
        EqPreset.Create(Genre.RnB,         2,  4,  4,  2, -1,  0,  1,  1,  2,  3),
    }.ToDictionary(p => p.Genre);

    public static EqPreset For(Genre genre) => Presets[genre];

    public static IReadOnlyCollection<EqPreset> All => Presets.Values;
}
