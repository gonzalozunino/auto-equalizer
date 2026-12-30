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
using AutoEqualizer.Listening;
using AutoEqualizer.Services;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class MySoundShots(WpfThread wpf)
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

    private sealed class Passage : IPassage { public TimeSpan Delay => TimeSpan.Zero; public bool Restart() => true; public void Next() { } public void Dispose() { } }
    private sealed class Ear : IDisposable { public void Dispose() { } }
    [Fact]
    public Task Shots() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-shots-").FullName;
        var tests = new Core.Listening.BlindTests(Path.Combine(folder, "blind-tests.json"));
        
        var skip = TimeSpan.Zero; var clock = System.Diagnostics.Stopwatch.StartNew();
        Action<SongMonitor.Report>? hear = null;
        var state = new AppState { OnlineLookup = false, ApoState = ApoState.Ready, ListenToSongs = true };
        using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder) { WatchingOutputForTesting = true, IgnoresRealCallsForTesting = true, PassageForTesting = _ => new Passage(), ClockForTesting = () => skip + clock.Elapsed, EarForTesting = (_, _, r, _) => { hear = r; return new Ear(); } };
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
        window.ShowSettings(false); window.SettingsNav.SelectedItem = window.MySoundCategory; await Task.Delay(300);
        async Task Skip(SoundDnaWindow d, double s) { skip += TimeSpan.FromSeconds(s); d.Player!.Tick(); await Task.Delay(60); }
        async Task Press(System.Windows.Controls.Button b) { TestDialog.Invoke(b); await Task.Delay(60); }
        await Open<SoundDnaWindow>(window, () => TestDialog.Invoke(window.CalibrateButton), async d =>
        {
            Shot(d, "1-intro");
            controller.OnMediaChangedForTesting(new TrackInfo("Copper Wire", "Hollow Pines", ""), false, "Spotify"); await Task.Delay(150);
            Shot(d, "2-silence");
            controller.OnMediaChangedForTesting(new TrackInfo("Copper Wire", "Hollow Pines", ""), true, "Spotify"); await Task.Delay(150);
            await Press(d.StartButton); await Skip(d, 1.4);
            Shot(d, "3-round");
            for (var i = 0; d.Comparing is null; i++)
            {
                await Skip(d, 2.3); await Press(d.Sides.SideB); await Skip(d, 2.3);
                if (i == 2) Shot(d, "4-ready");
                await Press(i % 3 == 1 ? d.Sides.Same : i % 2 == 0 ? d.Sides.BetterA : d.Sides.BetterB);
            }
            await Skip(d, 1.5);
            Shot(d, "5-result");
            d.Comparing!.ChangeIsAForTesting = () => false;
            d.ResultSides.BlindToggle.IsChecked = true; await Skip(d, 1);
            Shot(d, "6-blind");
            await Skip(d, 2.3); await Press(d.ResultSides.SideB); await Skip(d, 2.3);
            await Press(d.ResultSides.BetterA);
            d.Intensity.Value = 62; await Task.Delay(200);
            d.ResultSides.BlindToggle.IsChecked = true; 
            await Press(d.ResultSides.SideA); await Skip(d, 2.3); await Press(d.ResultSides.SideB); await Skip(d, 2.3); await Press(d.ResultSides.BetterA);
            Shot(d, "7-voted");
            d.Width = d.MinWidth; d.Height = 560; await Task.Delay(150);
            Shot(d, "8-small");
        });
        window.Close();
    });
}
