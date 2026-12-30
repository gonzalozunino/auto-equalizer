using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Blind;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Headphones;
using AutoEqualizer.Services;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class BlindShots(WpfThread wpf)
{
    private static void Shot(Window w, string name)
    {
        w.UpdateLayout();
        var b = new RenderTargetBitmap((int)(w.ActualWidth * 1.25), (int)(w.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32);
        b.Render(w);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(b));
        Directory.CreateDirectory("C:\\shots");
        using var f = File.Create($"C:\\shots\\{name}.png"); png.Save(f);
    }

    private sealed class Ear : IDisposable { public void Dispose() { } }
    [Fact]
    public Task Shots() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-shots-").FullName;
        var tests = new Core.Listening.BlindTests(Path.Combine(folder, "blind-tests.json"));
        for (var i = 0; i < 7; i++) tests.Add(Core.Listening.BlindTests.Easing, i == 3 ? BlindAnswer.CantTell : BlindAnswer.Change);
        Action<SongMonitor.Report>? hear = null;
        var state = new AppState { OnlineLookup = false, ApoState = ApoState.Ready, ListenToSongs = true };
        using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder) { WatchingOutputForTesting = true, IgnoresRealCallsForTesting = true, EarForTesting = (_, _, r, _) => { hear = r; return new Ear(); } };
        controller.Apo.UseConfigDirForTesting(folder);
        controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Headphones (JBL TUNE520BT)", OutputStatus.Registered));
        var bassy = new SongReading([5.5, 5, 3, 0.8, -0.2, -1.2, -3.6, -3.4, 0.4, 1.4], [5.3, 3.4, 0.3, -1, -3.5, 0.9], 8.4, null, 61);
        async Task Play(string title, string artist)
        {
            var track = new TrackInfo(title, artist, "");
            controller.OnMediaChangedForTesting(track, true, "Spotify");
            controller.CompleteGenreLookup(track, new GenreResult(Genre.Rock, [new GenreTag("Rock")]));
            hear!(new SongMonitor.Report(61, bassy, 0));
            await Task.Delay(300);
        }
        var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false, Width = 900, Height = 860 };
        window.Show();
        state.ApoState = ApoState.Ready;
        await Play("Paper Lanterns", "The Night Trams"); await Play("Low Tide", "Marlow Kane"); await Play("Copper Wire", "Hollow Pines");
        TestDialog.Invoke(window.EarChip); await Task.Delay(1500);
        Shot(window, "1-offer");
        async Task Open<T>(Window owner, Action open, Func<T, Task> steps) where T : Window
        {
            Task? run = null;
            _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                var d = owner.OwnedWindows.OfType<T>().Single();
                run = Drive();
                async Task Drive() { try { await Task.Delay(400); await steps(d); } finally { d.Close(); } }
            });
            open();
            await TestDialog.Until(() => run != null, "run"); await run!; await TestDialog.Idle();
        }
        void Follow(System.Windows.Documents.Hyperlink l) => l.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
        await Open<BlindTestWindow>(window, () => Follow(window.WhyPanel.Song.BlindLink), async d =>
        {
            Shot(d, "2-start");
            TestDialog.Invoke(d.SideA); await Task.Delay(100); TestDialog.Invoke(d.SideB); await Task.Delay(300);
            Shot(d, "3-heard");
            TestDialog.Invoke(d.BetterA); await Task.Delay(300);
            Shot(d, "4-saved");
        });
        Shot(window, "5-pick");
        window.ShowSettings(false); await Task.Delay(300);
        window.EasingTestButton.BringIntoView(); await Task.Delay(300);
        Shot(window, "6-settings");
        for (var i = 0; i < 12; i++) controller.RestartEasingTest();
        await Open<BlindTestWindow>(window, () => TestDialog.Invoke(window.EasingTestButton), async d =>
        {
            for (var i = 0; i < 20; i++)
            {
                await Play("Song " + i, "Band");
                controller.PlayEasingRound(true);
                controller.AnswerEasingRound(i % 5 == 3 ? BlindAnswer.CantTell : BlindAnswer.Change);
            }
            await Task.Delay(300);
            Shot(d, "7-result");
            state.EaseAutomatically = true;
        });
        window.EasingTestButton.BringIntoView(); await Task.Delay(300);
        Shot(window, "8-settings-on");
        await Play("Glass Harbor", "Marlow Kane");
        TestDialog.Invoke(window.EarChip); await Task.Delay(1500);
        Shot(window, "9-auto");
        TestDialog.Invoke(window.WhyPanel.DoneButton); await Task.Delay(300);
        await Open<HeadphonesWindow>(window, () => TestDialog.Invoke(window.HeadphonesHear), async h =>
        {
            Shot(h, "10-headphones");
            await Open<BlindTestWindow>(h, () => Follow(h.BlindLink), async d => { TestDialog.Invoke(d.SideA); await Task.Delay(300); Shot(d, "11-headphones-test"); });
        });
        window.Close();
    });
}
