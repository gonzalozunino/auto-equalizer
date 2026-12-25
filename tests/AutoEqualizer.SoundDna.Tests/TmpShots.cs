using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;
namespace AutoEqualizer.SoundDna.Tests;
[Collection(WpfCollection.Name)]
public class TmpShots(WpfThread wpf)
{
    [Fact]
    public Task Take() => wpf.Run(async () =>
    {
        var dir = Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable("SHOTS") ?? Path.GetTempPath(), "shots")).FullName;
        var folder = Directory.CreateTempSubdirectory("ae-shots-");
        var state = new AppState { HasTrack = true, TrackTitle = "Paper Lanterns", Artist = "The Night Trams", Genre = Genre.Rock, DetectedGenre = Genre.Rock, IsPlaying = true, Status = "Rock, plus your session" };
        using var c = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        var profiles = (OutputProfiles)c.GetType().GetField("_profiles", F)!.GetValue(c)!;
        var output = new OutputDevice(Guid.NewGuid(), "EMBERTON II", OutputStatus.Registered);
        profiles.Select(output);
        using (var s = profiles.Begin(DefaultPresets.For(Genre.Rock), 0, (_, _) => true)) Assert.True(s.Save(new SoundProfile(1, [1.5, 1.5, 1, .5, 0, 0, 0, .5, 1, 1]), 1));
        state.Output = output; state.ProfileEnabled = true; state.ProfileIntensity = 1; state.ApoState = ApoState.Ready;
        var w = new MainWindow(state, c) { AllowClose = true, ShowInTaskbar = false, Left = 0, Top = 0, Background = new SolidColorBrush(Color.FromRgb(32, 32, 32)) };
        void Shot(string name)
        {
            var root = (FrameworkElement)VisualTreeHelper.GetChild(w, 0);
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) { dc.DrawRectangle(w.Background, null, new Rect(root.RenderSize)); dc.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(root.RenderSize) }, null, new Rect(root.RenderSize)); }
            var b = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32); b.Render(v);
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(Path.Combine(dir, name + ".png")); e.Save(f);
        }
        Button[] L() => [.. w.WhyPanel.Lines.Children.Cast<Button>()];
        w.Show(); c.StartSession(new("Dinner with friends, keep it soft", SoundAssistant.Suggest("Dinner with friends")!, 1));
        await Task.Delay(400); Shot("1-closed"); Why.WhyPanel.Animates = () => true;
        TestDialog.Invoke(w.SongButton);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 5; i++) { while (clock.ElapsedMilliseconds < 150 + i * 450) await Task.Delay(10); Shot("2-opening-" + i); }
        await Task.Delay(900); Shot("3-open");
        TestDialog.Invoke(L()[2]); await Task.Delay(500); Shot("4-session");
        c.GetType().GetField("_boost", F)!.SetValue(c, .5); state.Genre = Genre.Acoustic; await Task.Delay(500); Shot("5-five");
        w.Width = 680; w.Height = 640; await Task.Delay(500); Shot("6-small");
        w.Width = 1500; w.Height = 900; await Task.Delay(500); Shot("7-wide");
        w.Width = 800; w.Height = 800; TestDialog.Invoke(w.WhyPanel.DoneButton);
        c.GetType().GetField("_boost", F)!.SetValue(c, 0.0); state.Session = null; profiles.SetPlayback(false, 1); state.ProfileEnabled = false; state.ProfileIntensity = null;
        await Task.Delay(300); TestDialog.Invoke(w.SongButton); await Task.Delay(500); Shot("8-one");
        w.Close(); Why.WhyPanel.Animates = () => SystemParameters.ClientAreaAnimation;
    });
}
