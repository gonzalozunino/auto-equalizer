using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Personalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>The view that tells what the playing song sounds like. A fake ear takes the place of Windows' capture.</summary>
[Collection(WpfCollection.Name)]
public class PR33ReviewTests(WpfThread wpf)
{
    private sealed class Ear : IDisposable
    {
        public required string Player;
        public required SongListener Listener;
        public required Action<SongMonitor.Report> Report;
        public required Action Failed;
        public bool Closed;
        public void Dispose() => Closed = true;
    }

    private static readonly SongReading Reading = new([5.5, 5, 3, 0.8, -0.2, -1.2, -3.6, -3.4, 0.4, 1.4], [5.3, 3.4, 0.3, -1, -3.5, 0.9], 8.4, null, 21);
    private readonly List<Ear> _ears = [];

    private Task Run(Func<AppState, AutoEqController, MainWindow, Task> steps, double width = 800, double height = 800) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-song-");
        try
        {
            var state = new AppState { OnlineLookup = false };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName)
            {
                WatchingOutputForTesting = true,
                IgnoresRealCallsForTesting = true,
                EarForTesting = (player, listener, report, failed) =>
                {
                    var ear = new Ear { Player = player, Listener = listener, Report = report, Failed = failed };
                    _ears.Add(ear);
                    return ear;
                },
            };
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false, Width = width, Height = height };
            try
            {
                window.Show();
                await TestDialog.Idle();
                await steps(state, controller, window);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    private static void Play(AppState state, AutoEqController controller, string title = "Paper Lanterns", bool playing = true,
        string album = "", string player = "Spotify") =>
        controller.OnMediaChangedForTesting(new TrackInfo(title, "The Night Trams", album), playing, player);

    private async Task Hear(double seconds, SongReading? reading = null, double quiet = 0)
    {
        _ears[^1].Report(new SongMonitor.Report(seconds, reading, quiet));
        await TestDialog.Idle();
    }
    // The deep bass is over what most rock songs have.
    private static readonly SongReading Long = Reading with { Seconds = 61 };

    private static void Found(AutoEqController controller, Genre? genre, string title = "Paper Lanterns", string album = "") =>
        controller.CompleteGenreLookup(new TrackInfo(title, "The Night Trams", album), new GenreResult(genre, genre is null ? [] : [new GenreTag(genre.ToString()!)]));

    private static double[] Heard(AutoEqController controller) => controller.Layers()[^1].After.ToArray();
    [Fact]
    public Task HeadphonesBeforeKeepsSongPreamp() => Run(async (state, controller, window) =>
    {
        state.ApoState = ApoState.Ready;
        controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Test", OutputStatus.Registered));
        state.GenrePresets.Set(Genre.Rock, [12,0,0,0,0,0,0,0,0,0]);
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long with { Zones = [6,0,0,0,0,0] });
        controller.AnswerOffer(EaseChoice.Ease);
        await Task.Delay(300);
        var path = Path.Combine(controller.Apo.ConfigDir!, ApoConfig.PresetFileName);
        var initial = File.ReadAllText(path);
        Assert.Contains("Preamp: -13.0", initial);

        var candidate = new HeadphoneSetting(new HeadphoneCorrection("Probe","",[new PeqFilter(FilterType.Peak,16000,-1,1)]));
        Assert.True(controller.CompareHeadphones(candidate, after:false));
        var before=File.ReadAllText(path);
        controller.EndSuggestion();
        Assert.Contains("Preamp: -13.0",File.ReadAllText(path));
        Assert.Equal("Preamp: -13.0 dB",before.Split('\n').Single(l=>l.StartsWith("Preamp:")).Trim());
    });

    [Fact]
    public void DecimalCommaGainIsNotThousands()
    {
        var (filters,error) = FilterFile.Read("Filter 1: ON PK Fc 100 Hz Gain 0,015 dB Q 0,71");
        Assert.Null(error);
        Assert.Equal(0, filters.Single().GainDb); // Rounded to 0.1 dB, like all other gains.
    }
    [Fact]
    public Task MySoundLiveComparisonMatchesWithHeadphones() => Run(async (state,controller,window) =>
    {
        state.ApoState = ApoState.Ready;
        controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Test", OutputStatus.Registered));
        var setting = new HeadphoneSetting(new HeadphoneCorrection("Probe","",[new PeqFilter(FilterType.Peak,31,12,2)]));
        Assert.True(controller.SetHeadphones(setting));
        var path = Path.Combine(controller.Apo.ConfigDir!, ApoConfig.PresetFileName);
        var profile = new SoundProfile(1,[3,1,0,0,0,0,0,0,0,0]);
        double? delta = null;
        controller.RunCalibration(session=>{
            double Level(bool after){
                Assert.True(session.Compare(profile,1,after));
                var pre = File.ReadLines(path).Single(l=>l.StartsWith("Preamp:")).Split(' ')[1];
                var bands = new EqPreset(state.Genre, after ? profile.Apply(state.Gains,1) : state.Gains);
                return double.Parse(pre,System.Globalization.CultureInfo.InvariantCulture)+bands.LoudnessWith(setting.Filters);
            }
            delta = Level(true)-Level(false);
        });
        Assert.NotNull(delta);
        Assert.InRange(delta.Value,-0.11,0.11);
        await TestDialog.Idle();
    });
}

