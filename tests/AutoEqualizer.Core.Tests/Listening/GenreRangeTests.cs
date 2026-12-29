using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using Xunit;

namespace AutoEqualizer.Core.Tests.Listening;

public class GenreRangeTests
{
    private static double[] Middle(Genre genre) => GenreRange.For(genre)!.Select(r => (r.Low + r.High) / 2).ToArray();

    [Fact]
    public void Every_genre_with_a_sound_has_a_range()
    {
        foreach (var genre in GenreInfo.All.Where(g => g != Genre.Flat))
        {
            var ranges = GenreRange.For(genre)!;
            Assert.Equal(SongZone.All.Count, ranges.Count);
            Assert.All(ranges, r => Assert.True(r.Low < r.High));
            Assert.Null(GenreRange.Ease(genre, DefaultPresets.For(genre).Gains, Middle(genre)));
        }
        Assert.Null(GenreRange.For(Genre.Flat));
        Assert.Null(GenreRange.Ease(Genre.Flat, new double[10], [9, 9, 9, 9, 9, 9]));
    }

    [Fact]
    public void Only_takes_back_what_the_preset_adds()
    {
        foreach (var genre in GenreInfo.All.Where(g => g != Genre.Flat))
        {
            var gains = DefaultPresets.For(genre).Gains;
            foreach (var extra in new[] { 1, 3, 40 })
            {
                var zones = GenreRange.For(genre)!.Select(r => r.High + extra).ToArray();
                if (GenreRange.Ease(genre, gains, zones) is not { } ease) continue;
                Assert.InRange(ease.Cuts.Max(), GenreRange.MinCut, GenreRange.MaxCut);
                for (var band = 0; band < gains.Count; band++)
                {
                    Assert.InRange(ease.Change[band], -GenreRange.MaxCut, 0);
                    if (gains[band] <= 0) Assert.Equal(0, ease.Change[band]);
                    else Assert.True(gains[band] + ease.Change[band] >= -1e-9);
                }
            }
            // A song with less of everything is never raised.
            Assert.Null(GenreRange.Ease(genre, gains, GenreRange.For(genre)!.Select(r => r.Low - 20).ToArray()));
        }
    }

    [Fact]
    public void Takes_back_half_of_the_excess()
    {
        var gains = DefaultPresets.For(Genre.Rock).Gains;
        var zones = Middle(Genre.Rock);
        zones[0] = 1.4 + 3;
        Assert.Equal(1.5, GenreRange.Ease(Genre.Rock, gains, zones)!.Cuts[0], 6);
        zones[0] = 1.4 + 1.9; // Less than 1 dB: not worth asking.
        Assert.Null(GenreRange.Ease(Genre.Rock, gains, zones));
        zones[0] = 1.4 + 20;
        var ease = GenreRange.Ease(Genre.Rock, gains, zones)!;
        Assert.Equal(2, ease.Cuts[0]);
        Assert.Equal(-2, ease.Change[0]);
        Assert.All(ease.Change.Skip(1), c => Assert.Equal(0, c));
        Assert.Null(GenreRange.Ease(Genre.Rock, new double[10], zones)); // The user's own version doesn't add it.
    }
}
