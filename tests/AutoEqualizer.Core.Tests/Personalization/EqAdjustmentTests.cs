using AutoEqualizer.Core.Personalization;
using Xunit;

namespace AutoEqualizer.Core.Tests.Personalization;

public class EqAdjustmentTests
{
    private static readonly IReadOnlyList<double> Rock = DefaultPresets.For(Genre.Rock).Gains;

    private static double[] Only(int band, double db)
    {
        var changes = new double[EqBands.Count];
        changes[band] = db;
        return changes;
    }

    [Fact]
    public void Nothing_moved_is_no_adjustment()
    {
        Assert.Null(EqAdjustment.Of(null));
        Assert.Null(EqAdjustment.Of(new double[EqBands.Count]));
        Assert.Null(EqAdjustment.Of(Only(3, 0.04)));
        Assert.Null(EqAdjustment.With(EqAdjustment.Of(Only(3, 2)), 3, 0));
        // From a settings file edited by hand.
        Assert.Null(EqAdjustment.Of([1, 2]));
        Assert.Null(EqAdjustment.Of(Only(3, double.NaN)));
    }

    [Fact]
    public void It_moves_only_its_bands_and_stays_in_range()
    {
        var adjustment = EqAdjustment.With(EqAdjustment.With(null, 5, 2.5), 0, 40)!;
        var adjusted = adjustment.Apply(Rock);
        Assert.Equal(Rock[5] + 2.5, adjusted[5], 6);
        Assert.Equal(EqPreset.MaxGain, adjusted[0]);
        foreach (var band in new[] { 1, 2, 3, 4, 6, 7, 8, 9 }) Assert.Equal(Rock[band], adjusted[band]);
        Assert.Equal(EqAdjustment.Of(adjustment.Changes), adjustment);
        Assert.NotEqual(EqAdjustment.With(adjustment, 5, 2), adjustment);
    }

    [Fact]
    public void It_goes_on_top_of_the_preset_and_under_the_session()
    {
        var folder = Directory.CreateTempSubdirectory("ae-adjust-");
        try
        {
            var profiles = new OutputProfiles(Path.Combine(folder.FullName, "p"), Path.Combine(folder.FullName, "l"));
            var preset = DefaultPresets.For(Genre.Rock);
            var adjustment = EqAdjustment.Of(Only(5, 3))!;
            var session = new SoundSession("Dinner with friends", SoundAssistant.Suggest("Dinner with friends")!, 1);
            double[] ease = Only(0, -2);

            var layers = profiles.Stack(preset, 0.6, true, session, ease, adjustment: adjustment);
            Assert.Equal([SoundLayerKind.Preset, SoundLayerKind.LowVolume, SoundLayerKind.Song, SoundLayerKind.Adjustment, SoundLayerKind.Session],
                layers.Select(l => l.Kind));
            Assert.Equal(adjustment.Apply(layers[2].After), layers[3].After);
            // The assistant starts from what plays, and what plays has the adjustment.
            Assert.Equal(layers[3].After, profiles.SessionBasis(preset, 0.6, true, ease, adjustment));
        }
        finally { folder.Delete(true); }
    }
}
