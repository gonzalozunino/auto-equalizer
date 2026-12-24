using System.IO;
using System.Windows.Threading;
using AutoEqualizer.Services;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization.Learning;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class MainLearningTests(WpfThread wpf)
{
    [Fact]
    public async Task TransientProbeFailureDoesNotPublishUnknown()
    {
        int calls = 0;
        var device = new OutputDevice(Guid.NewGuid(), "Test", OutputStatus.Registered);
        var result = await OutputProbe.RetryAsync(_ => Task.FromResult(++calls == 1 ? OutputDevice.Unknown : device), default);
        Assert.Equal(device, result);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Slow_reconnection_is_still_read()
    {
        var calls = 0;
        var device = new OutputDevice(Guid.NewGuid(), "Emberton", OutputStatus.Registered);
        var result = await OutputProbe.RetryAsync(
            _ => Task.FromResult(++calls <= OutputProbe.Retries ? OutputDevice.Unknown : device), default);
        Assert.Equal(device, result);
    }

    [Fact]
    public Task Main_window_shares_preferences_and_restores_status() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-learning-");
        try
        {
            var state = new AppState();
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
            var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false };
            try
            {
                window.Show();
                await TestDialog.Idle();
                var model = controller.Learning;
                Assert.Same(model, window.LearningSection.Model);
                var id = Guid.NewGuid();
                model.Select(id, "Test output");
                model.SetEnabled(true);
                for (int i = 0; i < 3; i++)
                    model.PresetSaved(id, Genre.Rock, new double[10], [2,2,2,0,0,0,0,0,0,0]);
                await TestDialog.Idle();
                Assert.True(window.PreferenceCard.IsVisible);
                Assert.True(window.PreferenceCard.ActualHeight > 0);
                Assert.False(window.StatusLine.IsVisible);
                model.Answer(LearningScope.AllGenres);
                Assert.True(model.CardNotice?.CanUndo);
                model.Undo();
                model.Hide();
                await TestDialog.Idle();
                Assert.True(window.StatusLine.IsVisible);
            }
            finally { window.Close(); }
        }
        finally
        {
            folder.Delete(true);
        }
    });
}
