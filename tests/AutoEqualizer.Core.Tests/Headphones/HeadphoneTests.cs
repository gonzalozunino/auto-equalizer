using Xunit;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.Core.Tests.Headphones;

public class HeadphoneTests
{
    private static HeadphoneCorrection Jbl => HeadphoneCatalog.Default.Match("Headphones (JBL TUNE520BT)")!.Correction();

    [Fact]
    public void Every_model_in_the_list_can_be_played()
    {
        var models = HeadphoneCatalog.Default.Models;
        Assert.True(models.Count > 6000);
        Assert.Equal(models.Count, models.Select(m => m.Key).Distinct().Count());
        Assert.All(models, m =>
        {
            var correction = m.Correction();
            Assert.InRange(correction.Filters.Count, 1, HeadphoneCorrection.MaxFilters);
            Assert.StartsWith("Measured by ", m.Source);
            Assert.Equal(16, correction.Id.Length);
        });
    }

    [Theory]
    [InlineData("JBL TUNE520BT", "JBL Tune 520BT")]
    [InlineData("Headphones (JBL TUNE520BT)", "JBL Tune 520BT")]
    [InlineData("Headphones (2- JBL TUNE520BT Stereo)", "JBL Tune 520BT")]
    [InlineData("Auriculares (JBL Tune 520BT)", "JBL Tune 520BT")]
    [InlineData("Headphones (WH-1000XM4)", "Sony WH-1000XM4")]
    [InlineData("Headphones (Alex’s WH-1000XM4)", "Sony WH-1000XM4")]
    [InlineData("Headphones (JBL TUNE520BT Hands-Free)", null)]
    [InlineData("Speakers (Realtek(R) Audio)", null)]
    [InlineData("Emberton II", null)]
    [InlineData("Headphones (JBL TUNE)", null)]
    [InlineData("Studio", null)]
    [InlineData("", null)]
    public void Finds_a_model_only_by_its_whole_name(string output, string? model) =>
        Assert.Equal(model, HeadphoneCatalog.Default.Match(output)?.Name);

    [Theory]
    [InlineData("jbl tune 520")]
    [InlineData("tune520bt")]
    [InlineData("  TUNE-520BT ")]
    public void Searches_by_words(string text) => Assert.Equal("JBL Tune 520BT", HeadphoneCatalog.Default.Search(text, 5)[0].Name);

    [Fact]
    public void Search_is_empty_without_words_and_never_longer_than_asked()
    {
        Assert.Empty(HeadphoneCatalog.Default.Search(" - ", 5));
        Assert.Empty(HeadphoneCatalog.Default.Search("no such headphones 9000", 5));
        Assert.Equal(5, HeadphoneCatalog.Default.Search("sony", 5).Count);
        Assert.Equal("Sony WH-1000XM4", HeadphoneCatalog.Default.Search("wh-1000xm4", 5)[0].Name);
    }

    [Fact]
    public void Says_what_it_corrects_and_who_measured()
    {
        Assert.Equal("Filters by AutoEQ, measured by Rtings", Jbl.Credit);
        Assert.Contains(Jbl.Describe(), l => l.Part == "Deep bass" && l.Text.StartsWith("Comes up short near 25 Hz"));
        Assert.Contains(Jbl.Describe(), l => l.Part == "Upper mids" && l.Text.StartsWith("Too strong near 3."));
        Assert.InRange(Jbl.Describe().Count, 1, 3);
    }

    [Fact]
    public void The_amount_scales_every_gain()
    {
        Assert.All(Jbl.At(0).Filters, f => Assert.Equal(0, f.GainDb));
        Assert.Equal(Jbl.Filters, Jbl.At(1).Filters);
        Assert.InRange(Jbl.At(0.5).ResponseDb(3532) / Jbl.At(1).ResponseDb(3532), 0.4, 0.6);
        var pass = new HeadphoneCorrection("x", "", [new PeqFilter(FilterType.HighPass, 20, 0, 0.7)]);
        Assert.Equal(pass.Filters, pass.At(0.5).Filters);
    }

    [Theory]
    [InlineData("Preamp: -6.4 dB\r\nFilter 1: ON LSC Fc 105 Hz Gain 8.0 dB Q 0.70\r\nFilter 2: ON PK Fc 62 Hz Gain -8.3 dB Q 0.79")] // AutoEq
    [InlineData("Filter 1: ON LS Fc 105 Hz Gain 8.0 dB Q 0.700\nFilter 2: ON PK Fc 62 Hz Gain -8.3 dB Q 0.790\nFilter 3: OFF PK Fc 100 Hz Gain 0.0 dB Q 1.0")] // squig.link
    [InlineData("Filter Settings file\n\nRoom EQ V5.31\nEqualiser: Generic\nFilter  1: ON  LSQ      Fc   105,0 Hz  Gain   8,0 dB  Q  0,70\nFilter  2: ON  PK       Fc    62,0 Hz  Gain  -8,3 dB  Q  0,79\nFilter  3: ON  None")] // REW
    public void Reads_the_files_of_other_programs(string text)
    {
        var (filters, error) = FilterFile.Read(text);
        Assert.Null(error);
        Assert.Equal([new PeqFilter(FilterType.LowShelf, 105, 8, 0.7), new PeqFilter(FilterType.Peak, 62, -8.3, 0.79)], filters);
    }

    [Theory]
    [InlineData("Filter: ON PK Fc 1,234 Hz Gain 1 dB Q 1", 1234)]
    [InlineData("Filter: ON PK Fc 1,234.5 Hz Gain 1 dB Q 1", 1234.5)]
    [InlineData("Filter: ON PK Fc 105,5 Hz Gain 1 dB Q 1", 105.5)]
    [InlineData("Filter: ON PK Fc 1.234,5 Hz Gain 1,0 dB Q 1", 1234.5)]
    [InlineData("Filter: ON PK Fc 1.234 Hz Gain 1,5 dB Q 0,71", 1234)]
    [InlineData("Filter: ON PK Fc 105,300 Hz Gain 1,5 dB Q 0,71", 105.3)]
    [InlineData("filter 12: on pk fc 105.5 hz gain +1 db bw oct 1", 105.5)]
    public void Reads_numbers_as_each_country_writes_them(string text, double fc) => Assert.Equal(fc, Assert.Single(FilterFile.Read(text).Filters).Fc);

    [Theory]
    [InlineData("", "No filters")]
    [InlineData("hello", "No filters")]
    [InlineData("Filter 1: OFF PK Fc 100 Hz Gain 1 dB Q 1", "No filters")]
    [InlineData("GraphicEQ: 31 0; 62 1", "graphic")]
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 1 dB Q 1\nFilter 2: ON NO Fc 60 Hz", "Line 2")]
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 40 dB Q 1", "Line 1")]
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 4 dB", "Line 1")]
    [InlineData("Filter 1: ON PK Fc 1..5 Hz Gain 4 dB Q 1", "Line 1")]
    [InlineData("Filter 1: ON LS 6dB Fc 100 Hz Gain 4 dB", "Line 1")]
    [InlineData("Channel: L\nFilter 1: ON PK Fc 100 Hz Gain 4 dB Q 1", "Line 1")]
    [InlineData("Convolution: room.wav", "Line 1")]
    public void Never_uses_half_a_file(string text, string error)
    {
        var read = FilterFile.Read(text);
        Assert.Empty(read.Filters);
        Assert.Contains(error, read.Error);
    }

    [Fact]
    public void Refuses_too_many_filters()
    {
        string Lines(int count) => string.Join('\n', Enumerable.Repeat("Filter: ON PK Fc 100 Hz Gain 1 dB Q 1", count));
        Assert.Equal(20, FilterFile.Read(Lines(20)).Filters.Count);
        Assert.Contains("20", FilterFile.Read(Lines(21)).Error);
        Assert.Null(FilterFile.Read("Channel: all\n" + Lines(1)).Error);
    }

    private static OutputDevice Output(string name = "JBL TUNE520BT") => new(Guid.NewGuid(), name, OutputStatus.Registered);

    [Fact]
    public void Each_output_keeps_its_own()
    {
        var folder = Directory.CreateTempSubdirectory("ae-hp-");
        try
        {
            var (first, second) = (Output(), Output());
            var outputs = new HeadphoneOutputs(folder.FullName);
            Assert.True(outputs.Select(first));
            Assert.Null(outputs.Current);
            Assert.True(outputs.Set(new HeadphoneSetting(Jbl, 0.6)));
            Assert.True(outputs.Select(second));
            Assert.Null(outputs.Current);
            Assert.True(outputs.Decline());

            outputs = new HeadphoneOutputs(folder.FullName);
            Assert.True(outputs.Select(first));
            Assert.Equal((Jbl.Id, Jbl.Name, Jbl.Credit, 0.6, true), (outputs.Current!.Correction.Id, outputs.Current.Correction.Name,
                outputs.Current.Correction.Credit, outputs.Current.Amount, outputs.Current.Enabled));
            Assert.Equal(Jbl.At(0.6).Filters, outputs.Current.Filters!.Filters);
            Assert.False(outputs.Declined);
            Assert.True(outputs.Set(null)); // Removed: it isn't offered again.
            Assert.True(outputs.Declined);

            Assert.True(outputs.Select(second));
            Assert.True(outputs.Declined);
            Assert.True(outputs.Select(first with { Status = OutputStatus.NotConfigured }));
            Assert.False(outputs.HasOutput);
            Assert.False(outputs.Set(new HeadphoneSetting(Jbl)));
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"Name":"x","Credit":"","Filters":["nonsense"],"Amount":1,"Enabled":true,"Declined":false}""")]
    [InlineData("""{"Name":"x","Credit":"","Filters":["Filter: ON PK Fc 100 Hz Gain 1 dB Q 1"],"Amount":7,"Enabled":true,"Declined":false}""")]
    public void A_broken_file_plays_nothing(string json)
    {
        var folder = Directory.CreateTempSubdirectory("ae-hp-");
        try
        {
            var output = Output();
            File.WriteAllText(Path.Combine(folder.FullName, output.EndpointId!.Value.ToString("N") + ".json"), json);
            var outputs = new HeadphoneOutputs(folder.FullName);
            Assert.False(outputs.Select(output));
            Assert.Null(outputs.Current);
            Assert.True(outputs.Set(new HeadphoneSetting(Jbl)));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void Off_or_at_zero_there_are_no_filters()
    {
        Assert.Null(new HeadphoneSetting(Jbl, 0).Filters);
        Assert.Null(new HeadphoneSetting(Jbl, 1, false).Filters);
        Assert.NotNull(new HeadphoneSetting(Jbl).Filters);
    }

    [Fact]
    public void My_Sound_waits_while_it_was_calibrated_for_something_else()
    {
        var folder = Directory.CreateTempSubdirectory("ae-hp-");
        try
        {
            var output = Output();
            var rock = DefaultPresets.For(Genre.Rock);
            OutputProfiles Open(string? headphones)
            {
                var opened = new OutputProfiles(folder.FullName);
                Assert.True(opened.Select(output));
                opened.SetHeadphones(headphones);
                return opened;
            }
            void Calibrate(OutputProfiles target)
            {
                using var session = target.Begin(rock, 0, (_, _) => true);
                Assert.True(session.Save(new SoundProfile(SoundProfile.CurrentVersion, [2, 2, 1, 0, 0, 0, 0, 0, 0, 0]), 1));
            }

            var profiles = Open(null);
            Calibrate(profiles);
            Assert.True(profiles.Enabled);
            profiles.SetHeadphones("a");
            Assert.False(profiles.Enabled);
            Assert.True(profiles.WaitsForCalibration);
            Assert.Equal(rock.Gains, profiles.Compose(rock, 0).Gains);
            Assert.True(profiles.SetPlayback(false, 0.5)); // Moving the slider while it waits doesn't turn it off for good.
            profiles.SetHeadphones(null);
            Assert.True(profiles.Enabled);
            Assert.NotEqual(rock.Gains, profiles.Compose(rock, 0).Gains);

            profiles = Open("a");
            Assert.True(profiles.WaitsForCalibration);
            Calibrate(profiles);
            Assert.True(profiles.Enabled);
            Assert.True(Open("a").Enabled);
            Assert.True(Open(null).WaitsForCalibration);

            profiles = Open("b");
            Assert.True(profiles.SetPlayback(true, 1)); // The user turns it on anyway.
            Assert.True(Open("b").Enabled);
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 0,015 dB Q 0,71", 0, 0.71)] // Never 15 dB.
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain -2,125 dB Q 1,414", -2.1, 1.41)]
    [InlineData("Filter 1: ON PK Fc 1,000 Hz Gain -2.5 dB Q 1.414", -2.5, 1.41)]
    public void ACommaInAGainOrAQIsAlwaysTheDecimalOne(string line, double gain, double q)
    {
        var (filters, error) = FilterFile.Read(line);
        Assert.Null(error);
        Assert.Equal(gain, filters.Single().GainDb, 1);
        Assert.Equal(q, filters.Single().Q, 0.006);
    }

    /// <summary>The filters play on top of both sides, so they count when making them as loud as each other.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // The app's own sample: its bands and pre-amp come before the filters.
    public void CalibrationIsMatchedWithTheCorrectionOnTop(bool sample)
    {
        var folder = Directory.CreateTempSubdirectory("ae-match-").FullName;
        try
        {
            var filters = new ParametricEq([new(FilterType.Peak, 31, 12, 2), new(FilterType.HighShelf, 6000, -8, 0.7)]);
            var profiles = new OutputProfiles(folder);
            Assert.True(profiles.Select(new OutputDevice(Guid.NewGuid(), "Test", OutputStatus.Registered)));
            (EqPreset Preset, double Cut) played = default;
            bool Play(EqPreset preset, double cut) { played = (preset, cut); return true; }
            using var session = profiles.Begin(DefaultPresets.For(Genre.Rock), 0, Play, filters);
            if (sample) Assert.True(session.UseReference(Play));
            double Loudness() => played.Preset.LoudnessWith(filters) + (sample ? played.Preset.Preamp : played.Preset.PreampWith(filters)) - played.Cut;

            var test = new PreferenceSession(4);
            while (!test.IsComplete)
            {
                var pair = test.NextPair();
                Assert.True(session.Audition(pair.A));
                var a = Loudness();
                Assert.True(session.Audition(pair.B));
                Assert.Equal(a, Loudness(), 6);
                test.Vote(PreferenceVote.A);
            }
            var profile = new SoundProfile(SoundProfile.CurrentVersion, [3, 1, 0, 0, 0, 0, 0, 0, 0, 0]);
            Assert.True(session.Compare(profile, 1, after: false));
            var before = Loudness();
            Assert.True(session.Compare(profile, 1, after: true));
            Assert.Equal(before, Loudness(), 6);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("# Example Q 0,71\n", "")]
    [InlineData("Filter 2: OFF PK Fc 50 Hz Gain 1,5 dB Q 0,71\n", "")]
    [InlineData("Preamp: -6,1 dB\nNotes: Gain 1,5\n", "")]
    [InlineData("", " # was Q 0,71")]
    [InlineData("", "\nFilter 2: ON None Q 0,71")]
    public void OnlyFiltersThatPlayTellHowNumbersAreWritten(string before, string after)
    {
        var (filters, error) = FilterFile.Read($"{before}Filter 1: ON PK Fc 10,000 Hz Gain -2.5 dB Q 1.414{after}");
        Assert.Null(error);
        Assert.Equal(10000, Assert.Single(filters).Fc);
    }
}
