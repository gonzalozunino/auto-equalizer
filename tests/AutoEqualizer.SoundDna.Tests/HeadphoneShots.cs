using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Headphones;
using AutoEqualizer.Services;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class HeadphoneShots(WpfThread wpf)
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

    [Fact]
    public Task Shots() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-shots-").FullName;
        var state = new AppState { OnlineLookup = false, ApoState = ApoState.Ready };
        using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder) { WatchingOutputForTesting = true, IgnoresRealCallsForTesting = true };
        controller.Apo.UseConfigDirForTesting(folder);
        controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Headphones (JBL TUNE520BT)", OutputStatus.Registered));
        var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false, Width = 900, Height = 860 };
        window.Show();
        state.ApoState = ApoState.Ready;
        controller.PickGenre(Genre.Rock);
        controller.RunCalibration(session => session.Save(new SoundProfile(1, [2, 2, 0, 0, 0, 0, 0, 0, 0, 0]), 1));
        await Task.Delay(500);
        Shot(window, "1-offer");
        async Task Open(Button button, Func<HeadphonesWindow, Task> steps)
        {
            Task? run = null;
            _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                var d = window.OwnedWindows.OfType<HeadphonesWindow>().Single();
                run = Drive();
                async Task Drive() { try { await Task.Delay(400); await steps(d); } finally { d.Close(); } }
            });
            TestDialog.Invoke(button);
            await TestDialog.Until(() => run != null, "run"); await run!; await TestDialog.Idle();
        }
        await Open(window.HeadphonesHear, async d =>
        {
            Shot(d, "2-window");
            TestDialog.Invoke(d.UseButton); await Task.Delay(300);
            Shot(d, "3-used");
            TestDialog.Invoke(d.ChangeButton); await Task.Delay(100);
            d.Words.Text = "jbl tune"; await Task.Delay(300);
            Shot(d, "4-search");
            var file = Path.Combine(folder, "my-headphones.txt");
            File.WriteAllText(file, "Filter 1: ON PK Fc 100 Hz Gain 4.0 dB Q 1.00\nFilter 2: ON HSC Fc 9000 Hz Gain -3.0 dB Q 0.70");
            d.PickFileForTesting = () => file;
            TestDialog.Invoke(d.ImportButton); await Task.Delay(300);
            Shot(d, "5-file");
        });
        controller.SetHeadphones(new HeadphoneSetting(HeadphoneCatalog.Default.Match("JBL TUNE520BT")!.Correction()));
        controller.OnMediaChangedForTesting(new TrackInfo("Paper Lanterns", "The Night Trams", ""), true, "Spotify"); await Task.Delay(300);
        TestDialog.Invoke(window.CoverButton); await Task.Delay(1500);
        Shot(window, "6-why");
        window.ShowSettings(false);
        window.SettingsNav.SelectedItem = window.MySoundCategory;
        await Task.Delay(400);
        Shot(window, "7-settings");
        window.Close();
    });
}
