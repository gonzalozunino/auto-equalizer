using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Headphones;
using AutoEqualizer.Services;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>The correction of a pair of headphones, from the offer to what Equalizer APO plays.</summary>
[Collection(WpfCollection.Name)]
public class HeadphonesTests(WpfThread wpf)
{
    private static readonly OutputDevice Jbl = new(Guid.NewGuid(), "Headphones (JBL TUNE520BT)", OutputStatus.Registered);
    private static readonly OutputDevice Speakers = new(Guid.NewGuid(), "Speakers (Realtek(R) Audio)", OutputStatus.Registered);

    private sealed class Ear : IDisposable { public void Dispose() { } }

    private Action<SongMonitor.Report>? _hear;
    private string _folder = "";

    private Task Run(Func<AppState, AutoEqController, MainWindow, Task> steps, OutputDevice? output = null) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-headphones-");
        _folder = folder.FullName;
        try
        {
            var state = new AppState { OnlineLookup = false, ApoState = ApoState.Ready };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), _folder)
            {
                WatchingOutputForTesting = true,
                IgnoresRealCallsForTesting = true,
                EarForTesting = (_, _, report, _) =>
                {
                    _hear = report;
                    return new Ear();
                },
            };
            controller.Apo.UseConfigDirForTesting(_folder);
            controller.SelectOutputForTesting(output ?? Jbl);
            var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false, Width = 800, Height = 800 };
            try
            {
                window.Show();
                state.ApoState = ApoState.Ready;
                await TestDialog.Idle();
                controller.PickGenre(Genre.Rock);
                await Task.Delay(400); // The glide.
                await steps(state, controller, window);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    private string Written => File.ReadAllText(Path.Combine(_folder, ApoConfig.PresetFileName));
    private int Filters => Regex.Count(Written, "^Filter:", RegexOptions.Multiline);
    private double Preamp => double.Parse(Regex.Match(Written, "Preamp: (-?[0-9.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Opens the window as the user does, runs the steps and closes it.</summary>
    private static async Task Open(MainWindow window, Button button, Func<HeadphonesWindow, Task> steps)
    {
        Task? running = null;
        _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var dialog = window.OwnedWindows.OfType<HeadphonesWindow>().Single();
            running = Drive();

            async Task Drive()
            {
                try
                {
                    await TestDialog.Until(() => dialog.IsLoaded, "the window");
                    await TestDialog.Idle();
                    await steps(dialog);
                }
                finally
                {
                    if (dialog.IsVisible) dialog.Close();
                }
            }
        });
        Assert.True(button is { IsVisible: true, IsEnabled: true }, button.Name);
        TestDialog.Invoke(button); // Until it closes.
        await TestDialog.Until(() => running is not null, "the steps");
        await running!;
        await TestDialog.Idle();
    }

    private static async Task Click(Button button)
    {
        Assert.True(button is { IsVisible: true, IsEnabled: true }, button.Name);
        TestDialog.Invoke(button);
        await TestDialog.Idle();
    }

    private static async Task Settings(MainWindow window)
    {
        window.ShowSettings(refreshOutput: false); // This PC's own output would take the place of the test's.
        window.SettingsNav.SelectedItem = window.MySoundCategory;
        await TestDialog.Idle();
    }

    [Fact]
    public Task Offers_the_correction_of_the_connected_headphones_and_uses_it() => Run(async (state, controller, window) =>
    {
        Assert.True(window.HeadphoneBanner.IsVisible);
        Assert.Equal("JBL Tune 520BT connected", window.HeadphoneBannerTitle.Text);
        Assert.Equal(0, Filters);

        await Open(window, window.HeadphonesHear, async dialog =>
        {
            Assert.Equal("JBL Tune 520BT", dialog.ModelName.Text);
            Assert.Equal("Found by the name of this output", dialog.Origin.Text);
            Assert.NotEmpty(dialog.Facts.Children);
            Assert.StartsWith("Filters by AutoEQ, measured by Rtings. Data from OPRA (CC BY-SA 4.0).", dialog.CreditText.Text);
            Assert.Contains("quieter", dialog.KeepText.Text);
            Assert.True(Filters > 0); // It opens on the corrected sound.
            await Click(dialog.Before);
            Assert.Equal(0, Filters);
            Assert.True(Preamp < -5, "The side without the correction comes down to its loudness.");
            await Click(dialog.After);
            Assert.True(Filters > 0);
            await Click(dialog.UseButton);
            Assert.Equal("Stop using", dialog.UseButton.Content);
        });

        Assert.False(window.HeadphoneBanner.IsVisible);
        Assert.True(Filters > 0);
        Assert.DoesNotContain("Headphone correction", Written);
        var corrected = Filters;

        // Presets play on top of it.
        controller.PickGenre(Genre.Jazz);
        await Task.Delay(500);
        Assert.Equal(corrected, Filters);

        // Another output keeps its own sound, and this one gets its correction back.
        controller.SelectOutputForTesting(Speakers);
        Assert.Equal(0, Filters);
        Assert.Null(state.Headphones);
        controller.SelectOutputForTesting(Jbl);
        Assert.Equal(corrected, Filters);
    });

    [Fact]
    public Task Not_now_stays_answered_and_Settings_still_has_it() => Run(async (state, controller, window) =>
    {
        await Click(window.HeadphonesLater);
        Assert.False(window.HeadphoneBanner.IsVisible);
        controller.SelectOutputForTesting(Speakers);
        controller.SelectOutputForTesting(Jbl);
        await TestDialog.Idle();
        Assert.False(window.HeadphoneBanner.IsVisible);

        await Settings(window);
        Assert.False(window.HeadphonesToggle.IsVisible);
        await Open(window, window.HeadphonesButton, dialog => Click(dialog.UseButton));
        Assert.Equal("JBL Tune 520BT, at 100%", window.HeadphonesInfo.Text);
        Assert.True(Filters > 0);

        window.HeadphonesToggle.IsChecked = false;
        Assert.Equal("JBL Tune 520BT, off", window.HeadphonesInfo.Text);
        Assert.Equal(0, Filters);
        window.HeadphonesToggle.IsChecked = true;
        Assert.True(Filters > 0);
    });

    [Fact]
    public Task The_amount_of_a_correction_in_use_is_kept() => Run(async (state, controller, window) =>
    {
        await Open(window, window.HeadphonesHear, async dialog =>
        {
            await Click(dialog.UseButton);
            var whole = Written;
            dialog.Amount.Value = 60;
            await TestDialog.Settle();
            Assert.NotEqual(whole, Written);
        });
        Assert.Equal(0.6, state.Headphones!.Amount);
        await Settings(window);
        Assert.Equal("JBL Tune 520BT, at 60%", window.HeadphonesInfo.Text);
    });

    /// <summary>The correction plays on top of both sides, so it counts when making them as loud as each other.</summary>
    [Fact]
    public Task My_Sound_is_matched_with_the_correction_on_top() => Run((state, controller, _) =>
    {
        Assert.True(controller.SetHeadphones(new HeadphoneSetting(HeadphoneCatalog.Default.Match(Jbl.Name)!.Correction())));
        var filters = state.Headphones!.Filters!;
        controller.RunCalibration(session =>
        {
            double Loudness(EqPreset preset) => preset.LoudnessWith(filters) + Preamp; // The file has a tenth of a dB.
            var test = new PreferenceSession(4);
            while (!test.IsComplete)
            {
                var pair = test.NextPair();
                Assert.True(session.Audition(pair.A, pair.B));
                Assert.True(Filters > 0);
                var a = Loudness(pair.A);
                Assert.True(session.Audition(pair.B, pair.A));
                Assert.Equal(a, Loudness(pair.B), 0.11);
                test.Vote(PreferenceVote.A);
            }
        });
        return Task.CompletedTask;
    });

    [Fact]
    public Task My_Sound_waits_until_it_is_calibrated_with_the_correction() => Run(async (state, controller, window) =>
    {
        void Calibrate() => controller.RunCalibration(session => Assert.True(session.Save(new SoundProfile(1, [2, 2, 0, 0, 0, 0, 0, 0, 0, 0]), 1)));
        Calibrate();
        Assert.True(state.ProfileEnabled);

        await Open(window, window.HeadphonesHear, async dialog =>
        {
            Assert.EndsWith("My Sound waits until you calibrate it again.", dialog.KeepText.Text);
            Assert.False(dialog.Retune.IsVisible);
            await Click(dialog.UseButton);
            Assert.True(dialog.Retune.IsVisible);
        });
        Assert.False(state.ProfileEnabled);
        Assert.StartsWith("Off for now.", window.CalibrationInfo.Text);

        Calibrate();
        Assert.True(state.ProfileEnabled);
        Assert.False(state.ProfileWaits);
        Assert.True(Filters > 0);
    });

    [Fact]
    public Task Finds_another_model_or_reads_a_file() => Run(async (state, controller, window) =>
    {
        Assert.False(window.HeadphoneBanner.IsVisible);
        await Settings(window);
        await Open(window, window.HeadphonesButton, async dialog =>
        {
            Assert.True(dialog.Search.IsVisible);
            dialog.Words.Text = "jbl tune 520";
            await TestDialog.Idle();
            var row = Assert.Single(dialog.Results.Children.OfType<Button>());
            await Click(row);
            Assert.Equal("You chose this model", dialog.Origin.Text);
            Assert.True(Filters > 0);

            await Click(dialog.ChangeButton);
            Assert.Equal(0, Filters);
            dialog.Words.Text = "no such headphones";
            await TestDialog.Idle();
            Assert.True(dialog.NoResults.IsVisible);

            var file = Path.Combine(_folder, "mine.txt");
            File.WriteAllText(file, "GraphicEQ: 20 0; 21 1");
            dialog.PickFileForTesting = () => file;
            await Click(dialog.ImportButton);
            Assert.Contains("graphic equalizer", dialog.ImportError.Text);

            File.WriteAllText(file, "Preamp: -6.1 dB\nFilter 1: ON PK Fc 100 Hz Gain 4.0 dB Q 1.00\nFilter 2: ON HSC Fc 9000 Hz Gain -3.0 dB Q 0.70");
            await Click(dialog.ImportButton);
            Assert.Equal("mine.txt", dialog.ModelName.Text);
            Assert.Equal("2 filters read from your file", dialog.Origin.Text);
            Assert.Empty(dialog.Facts.Children);
            Assert.DoesNotContain("OPRA", dialog.CreditText.Text);
            await Click(dialog.UseButton);
        });
        Assert.Equal(2, Filters);
        Assert.Equal("mine.txt", state.Headphones!.Correction.Name);
    }, Speakers);

    [Fact]
    public Task Closes_when_the_output_changes_and_leaves_nothing_on_the_new_one() => Run(async (state, controller, window) =>
    {
        await Open(window, window.HeadphonesHear, async dialog =>
        {
            await Click(dialog.UseButton);
            dialog.Amount.Value = 50; // Not saved yet.
            controller.SelectOutputForTesting(Speakers);
            Assert.False(dialog.IsVisible);
            await TestDialog.Settle();
        });
        Assert.Equal(0, Filters);
        Assert.Null(state.Headphones);
        Assert.Empty(Directory.GetFiles(Path.Combine(_folder, "headphones"), $"{Speakers.EndpointId:N}.json"));
    });

    [Fact]
    public Task Plays_the_original_sound_in_the_A_B_and_in_calls() => Run(async (state, controller, window) =>
    {
        Assert.True(controller.SetHeadphones(new HeadphoneSetting(HeadphoneCatalog.Default.Match(Jbl.Name)!.Correction())));
        Assert.True(Filters > 0);
        window.WhyPanel.Headphones = state.Headphones;
        Assert.Equal("Under all this, your headphones are corrected: JBL Tune 520BT, at 100%.", window.WhyPanel.HeadphonesNote.Text);
        controller.ToggleBypass();
        await Task.Delay(300);
        Assert.Equal(0, Filters);
        controller.ToggleBypass();
        await Task.Delay(300);
        Assert.True(Filters > 0);
    });

    [Fact]
    public Task Neither_side_plays_louder_than_the_song_did() => Run(async (state, controller, window) =>
    {
        state.GenrePresets.Set(Genre.Rock, [12, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        state.AutoMode = state.ListenToSongs = true;
        var track = new TrackInfo("Paper Lanterns", "The Night Trams", "");
        controller.OnMediaChangedForTesting(track, true, "Spotify");
        controller.CompleteGenreLookup(track, new GenreResult(Genre.Rock, [new GenreTag("Rock")]));
        _hear!(new SongMonitor.Report(61, new SongReading([5.5, 5, 3, 0.8, -0.2, -1.2, -3.6, -3.4, 0.4, 1.4], [6, 0, 0, 0, 0, 0], 8.4, null, 61), 0));
        await TestDialog.Idle();
        controller.AnswerOffer(EaseChoice.Ease);
        await Task.Delay(400);
        var playing = Preamp;
        Assert.Equal(-13, playing);

        var candidate = new HeadphoneSetting(new HeadphoneCorrection("Mild", "", [new PeqFilter(FilterType.Peak, 16000, -1, 1)]));
        foreach (var after in new[] { false, true })
        {
            Assert.True(controller.CompareHeadphones(candidate, after));
            Assert.InRange(Preamp, playing - 0.2, playing);
        }
        Assert.True(controller.SetHeadphones(candidate));
        controller.EndSuggestion();
        Assert.Equal(playing, Preamp);
    }, Speakers);

    [Fact]
    public Task Suggests_calibrating_again_after_a_big_change_of_amount() => Run(async (state, controller, window) =>
    {
        var whole = new HeadphoneSetting(HeadphoneCatalog.Default.Match(Jbl.Name)!.Correction());
        Assert.True(controller.SetHeadphones(whole));
        controller.RunCalibration(session => Assert.True(session.Save(new SoundProfile(1, [2, 2, 0, 0, 0, 0, 0, 0, 0, 0]), 1)));
        Assert.True(controller.SetHeadphones(whole with { Amount = 0.9 }));
        Assert.Null(state.ProfileCalibratedAt);

        await Settings(window);
        await Open(window, window.HeadphonesButton, async dialog =>
        {
            Assert.False(dialog.Retune.IsVisible);
            dialog.Amount.Value = 10;
            await Task.Delay(500);
            await TestDialog.Settle();
            Assert.True(dialog.Retune.IsVisible);
            Assert.Equal("Calibrate My Sound again?", dialog.RetuneTitle.Text);
            Assert.Contains("at 100%", dialog.RetuneText.Text);
        });
        Assert.True(state.ProfileEnabled); // It still plays.
        Assert.StartsWith("On, but calibrated with the headphone correction at 100%", window.CalibrationInfo.Text);
        controller.SetHeadphones(whole);
        Assert.Null(state.ProfileCalibratedAt);
    });

    [Fact]
    public Task Says_that_passes_ignore_the_amount() => Run(async (state, controller, window) =>
    {
        controller.SetHeadphones(new HeadphoneSetting(new HeadphoneCorrection("mine.txt", "", [new PeqFilter(FilterType.HighPass, 30, 0, 0.71), new PeqFilter(FilterType.Peak, 100, 3, 1)])));
        await Settings(window);
        await Open(window, window.HeadphonesButton, dialog =>
        {
            Assert.Contains(TestDialog.Descendants(dialog.Facts).OfType<System.Windows.Controls.TextBlock>(), t => t.Text.Contains("always play whole"));
            return Task.CompletedTask;
        });
    }, Speakers);
}
