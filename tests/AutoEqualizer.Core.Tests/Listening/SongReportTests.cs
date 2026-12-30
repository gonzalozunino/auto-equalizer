using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Personalization;
using Xunit;

namespace AutoEqualizer.Core.Tests.Listening;

public class SongReportTests
{
    private static readonly double[] Flat = new double[10];
    private static readonly double[] Rock = [3, 4, 3, 1, -1, 0, 2, 3, 3, 2];
    private static readonly SoundLayer Preset = new(SoundLayerKind.Preset, Flat, Rock);

    /// <param name="peak">Where the song has the most, in Hz.</param>
    private static SongReading Song(double[] zones, double peak = 90) => new(new double[10], zones, 10, null, 70)
    {
        Detail = [.. SongReading.DetailHz.Select(hz => 6 - 3 * Math.Abs(Math.Log2(hz / peak)))],
    };

    private static string What(SongReport report, string who) => report.Reasons.Single(r => r.Who == who).What;

    [Fact]
    public void Explains_a_boomy_song()
    {
        var report = SongReport.Of(SongTopic.Boomy, Song([0, 5, 1.5, 0, 0, 0]), Genre.Rock, "Rock", [Preset]);
        Assert.True(report.Explains);
        Assert.Equal("The song is heavy on bass, and the preset adds more", report.Headline);
        Assert.Equal(["This song", "Rock preset", "Your speaker"], report.Reasons.Select(r => r.Who));
        Assert.Equal("Its bass is 3 dB above the usual range for rock, strongest near 90 Hz.", What(report, "This song"));
        Assert.Equal("Adds 3 to 4 dB in the same place.", What(report, "Rock preset"));
        Assert.StartsWith("I can’t hear it.", What(report, "Your speaker"));
        Assert.Equal((60.0, 135.0, "Boom"), report.Spot);

        var filters = report.Filters(0, 1).Select(f => f.Filter).ToArray();
        Assert.Equal(2, filters.Length);
        Assert.Equal((90, -3.2, 1.4), (filters[0].Fc, Math.Round(filters[0].GainDb, 1), filters[0].Q)); // Half of 3 + 3.5.
        Assert.InRange(filters[1].Fc, 160, 290);
        Assert.InRange(filters[1].GainDb, -1.2, -1);
    }

    [Fact]
    public void Explains_a_harsh_song()
    {
        var report = SongReport.Of(SongTopic.Harsh, Song([0, 0, 0, 0, 7.4, 1], 3400), Genre.Rock, "Rock", [Preset]);
        Assert.Equal("The song is strong in the upper mids, and the preset adds more", report.Headline);
        Assert.Equal("From 2 to 6 kHz it’s 2 dB above the usual range for rock, strongest near 3.6 kHz.", What(report, "This song"));
        Assert.Equal("Adds 2 to 3 dB in the same place.", What(report, "Rock preset"));
        Assert.InRange(report.Cuts[1].Hz, 6000, 12000);

        // When the treble stands out more, that's where it goes.
        report = SongReport.Of(SongTopic.Harsh, Song([0, 0, 0, 0, 5.6, 9], 8000), Genre.Rock, "Rock", [Preset]);
        Assert.StartsWith("The song is strong in the treble", report.Headline);
        Assert.InRange(report.Cuts[0].Hz, 7000, 9000);
        Assert.InRange(report.Cuts[1].Hz, 2000, 5000);
    }

    [Fact]
    public void Says_when_the_song_isnt_the_cause()
    {
        var report = SongReport.Of(SongTopic.Boomy, Song([0, 1, 0, 0, 0, 0]), Genre.Rock, "Rock", [Preset]);
        Assert.False(report.Explains);
        Assert.Equal("The bass in this song is normal for rock", report.Headline);
        Assert.Equal("Its bass is in the usual range for rock.", What(report, "This song"));
        Assert.Equal("Adds 3 to 4 dB of bass.", What(report, "Rock preset"));
        Assert.Contains("near a wall", What(report, "Your speaker"));
        Assert.Equal(-2, report.Filters(0, 1)[0].Filter.GainDb); // Only if the user asks for it.

        report = SongReport.Of(SongTopic.Boomy, Song([-20, -7, 0, 0, 0, 0]), Genre.Rock, "Rock", [Preset]);
        Assert.Equal("This song has less bass than most rock", report.Headline);
        Assert.Equal("Its bass is 3 dB below the usual range for rock.", What(report, "This song"));
    }

    [Fact]
    public void Compares_with_typical_music_without_a_genre()
    {
        var plain = new SoundLayer(SoundLayerKind.Preset, Flat, Flat);
        var report = SongReport.Of(SongTopic.Boomy, Song([0, 5, 0, 0, 0, 0]), null, "Default", [plain]);
        Assert.Equal("The song is heavy on bass", report.Headline);
        Assert.Equal("Its bass is 5 dB above typical music, strongest near 90 Hz.", What(report, "This song"));
        Assert.Equal("Adds almost nothing there.", What(report, "Default preset"));
        report = SongReport.Of(SongTopic.Muddy, Song([0, 0, 1, 0, 0, 0]), Genre.Flat, "Default", [plain]);
        Assert.Equal("The low mids in this song are typical", report.Headline);
        Assert.Equal("Its low mids are close to typical music.", What(report, "This song"));
        Assert.Equal("Leaves the low mids as it is.".Replace("it is", "they are"), What(report, "Default preset"));
    }

    [Fact]
    public void Tells_what_else_adds_to_it()
    {
        double[] Plus(double[] gains, double db) => [.. gains.Select((g, i) => i < 3 ? g + db : g)];
        var (eased, tuned) = (Plus(Rock, -1), Plus(Rock, 1));
        SoundLayer[] layers = [Preset, new(SoundLayerKind.MySound, Rock, tuned), new(SoundLayerKind.Song, tuned, Plus(tuned, -2)),
            new(SoundLayerKind.Session, Plus(tuned, -2), Plus(tuned, 0))];
        var report = SongReport.Of(SongTopic.Boomy, Song([0, 5, 1.5, 0, 0, 0]), Genre.Rock, "Rock", layers);
        Assert.Equal("Adds 1 to 2 dB in the same place. It’s already eased for this song.", What(report, "Rock preset"));
        Assert.Equal("Adds 1 dB there too.", What(report, "My Sound"));
        Assert.Equal("Adds 2 dB there too.", What(report, "Your session"));
        // What easing took back isn't taken again.
        Assert.True(report.Cuts[0].Cut < SongReport.Of(SongTopic.Boomy, Song([0, 5, 1.5, 0, 0, 0]), Genre.Rock, "Rock", [Preset, layers[1], new(SoundLayerKind.Session, eased, Plus(eased, 2))]).Cuts[0].Cut);
    }

    /// <summary>Whatever the song, the preset, the size and the intensity, the filters only lower and within limits.</summary>
    [Fact]
    public void Never_raises_anything()
    {
        var random = new Random(5);
        double Any(double low, double high) => low + random.NextDouble() * (high - low);
        for (var i = 0; i < 400; i++)
        {
            var genre = GenreInfo.All[random.Next(GenreInfo.All.Count)];
            var reading = new SongReading([.. Flat.Select(_ => Any(-12, 12))], [.. new double[6].Select(_ => Any(-20, 14))], 10, null, 70)
            {
                Detail = random.Next(5) == 0 ? null : [.. SongReading.DetailHz.Select(_ => Any(-15, 15))],
            };
            var preset = new EqPreset(genre, [.. Flat.Select(_ => Math.Round(Any(-12, 12), 1))]);
            foreach (var topic in Enum.GetValues<SongTopic>())
            {
                var report = SongReport.Of(topic, reading, random.Next(6) == 0 ? null : genre, "Mine", [new(SoundLayerKind.Preset, Flat, preset.Gains)]);
                double before = double.NegativeInfinity;
                for (var level = -SongReport.MaxLevel; level <= SongReport.MaxLevel; level++)
                {
                    var filters = report.Filters(level, 1).Select(f => f.Filter).ToArray();
                    Assert.InRange(filters.Length, 1, SongFix.MaxFilters);
                    Assert.All(filters, f => Assert.InRange(f.GainDb, -SongFix.MaxCut, -0.1));
                    Assert.All(filters, f => Assert.True(topic.IsLow() ? f.Fc <= 660 : f.Fc >= 1200, $"{topic} {f.Fc}"));
                    Assert.True(-filters[0].GainDb >= before); // Stronger is never weaker.
                    before = -filters[0].GainDb;
                }
                var eq = new ParametricEq(report.Filters(2, 1).Select(f => f.Filter));
                Assert.True(eq.PeakDb(preset) <= new ParametricEq([]).PeakDb(preset) + 1e-6);
                Assert.Empty(report.Filters(0, 0));
            }
        }
    }

    [Fact]
    public void A_song_keeps_one_change_for_each_end()
    {
        SongFixPart boom = new(SongTopic.Boomy, [new(FilterType.Peak, 90, -3, 1.4)]), mud = new(SongTopic.Muddy, [new(FilterType.Peak, 350, -2, 1.4)]),
            harsh = new(SongTopic.Harsh, [new(FilterType.Peak, 3400, -2.5, 1.4)]);
        var fix = new SongFix("Rock").With(SongTopic.Boomy, boom)!.With(SongTopic.Harsh, harsh)!;
        Assert.Equal("Less boom · Less harsh", fix.Label);
        Assert.Equal(2, fix.Filters.Filters.Count);
        fix = fix.With(SongTopic.Muddy, mud)!;
        Assert.Same(mud, fix.For(SongTopic.Boomy));
        Assert.Null(fix.With(SongTopic.Boomy, null)!.With(SongTopic.Harsh, null));
        Assert.InRange(fix.AtBands(Rock)[7], 0.3, 1);

        var report = SongReport.Of(SongTopic.Harsh, Song([0, 0, 0, 0, 7.4, 1], 3400), Genre.Rock, "Rock", [Preset]).Using(harsh);
        Assert.True(new SongFixPart(SongTopic.Harsh, [.. report.Filters(0, 1).Select(f => f.Filter)]).SameAs(harsh));
    }
}
