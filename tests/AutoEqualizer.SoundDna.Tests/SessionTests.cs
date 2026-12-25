using System.IO;
using System.Windows;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class SessionTests(WpfThread wpf)
{
    private static SoundSession Dinner => new("Dinner with friends", SoundAssistant.Suggest("Dinner with friends")!, 1);

    private Task Run(Func<AppState, AutoEqController, Task> steps) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-session-");
        try
        {
            var state = new AppState();
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
            await steps(state, controller);
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public Task A_session_stays_on_top_of_every_genre() => Run((state, controller) =>
    {
        controller.StartSession(Dinner);
        foreach (var genre in new[] { Genre.Rock, Genre.Jazz })
        {
            state.Genre = genre;
            Assert.Equal(Dinner.Apply(state.GenrePresets.GainsFor(genre)), state.SessionGains);
        }
        Assert.True(state.AutoMode);
        controller.PickGenre(Genre.Pop);
        Assert.True(state.HasSession); // Picking by hand doesn't end it.
        state.PreviewGains = new double[10];
        Assert.Equal(new double[10], state.SessionGains); // The editor plays only what it shows.
        state.PreviewGains = null;
        Assert.NotEqual(state.Gains, state.SessionGains);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Ending_can_be_undone() => Run((state, controller) =>
    {
        controller.StartSession(Dinner);
        controller.EndSession();
        Assert.False(state.HasSession);
        Assert.Equal(state.Gains, state.SessionGains);
        Assert.True(state.CanUndo);
        controller.Undo();
        Assert.Equal("Dinner with friends", state.Session?.Phrase);
        Assert.False(state.CanUndo);
        return Task.CompletedTask;
    });

    [Fact]
    public Task It_ends_only_after_a_while_without_music() => Run((state, controller) =>
    {
        Assert.False(controller.WaitingForMusic);
        controller.StartSession(Dinner);
        Assert.True(controller.WaitingForMusic);
        state.IsPlaying = true;
        Assert.False(controller.WaitingForMusic);
        controller.EndIdleSession(); // A tick that was already on its way.
        Assert.True(state.HasSession);
        state.IsPlaying = false;
        Assert.True(controller.WaitingForMusic);
        controller.EndIdleSession();
        Assert.False(state.HasSession);
        Assert.False(controller.WaitingForMusic);
        Assert.Contains("30 minutes", state.Status);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_window_and_the_overlay_show_it() => Run(async (state, controller) =>
    {
        var main = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false };
        var overlay = new OverlayWindow(state);
        try
        {
            main.Show();
            overlay.Show();
            await TestDialog.Idle();
            Assert.False(main.SessionChip.IsVisible);
            Assert.False(overlay.SessionLine.IsVisible);

            controller.StartSession(Dinner);
            await TestDialog.Idle();
            Assert.True(main.SessionChip.IsVisible);
            Assert.True(main.SessionLegend.IsVisible);
            Assert.True(overlay.SessionLine.IsVisible);
            Assert.Equal(state.SessionGains, main.MainEq.OutputGains);

            state.PreviewGains = new double[10];
            Assert.Null(main.MainEq.OutputGains);
            state.PreviewGains = null;

            TestDialog.Invoke(main.EndSessionButton);
            await TestDialog.Idle();
            Assert.False(main.SessionChip.IsVisible);
            Assert.False(main.SessionLegend.IsVisible);
            Assert.False(overlay.SessionLine.IsVisible);
            Assert.Null(main.MainEq.OutputGains);
        }
        finally
        {
            overlay.Close();
            main.Close();
        }
    });
}
