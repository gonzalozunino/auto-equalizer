using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class TempShots(WpfThread wpf)
{
    private static async Task Shot(Window w, string name)
    {
        for (var i = 0; i < 6; i++) { await TestDialog.Idle(); await Task.Delay(50); }
        w.UpdateLayout();
        const double scale = 2;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x19)), null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
            dc.DrawRectangle(new VisualBrush((Visual)VisualTreeHelper.GetChild(w, 0)) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
        }
        var b = new RenderTargetBitmap((int)(w.ActualWidth * scale), (int)(w.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        b.Render(v);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(b) } };
        Directory.CreateDirectory(@"C:\shots");
        using var f = File.Create($@"C:\shots\{name}.png");
        png.Save(f);
    }

    [Fact]
    public Task Shots() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-shots-");
        ThemeManager.SystemAnimationsEnabled = () => false;
        var state = new AppState { OnlineLookup = false, Genre = Genre.Electronic, HasTrack = true, TrackTitle = "Midnight City", Artist = "M83", Motion = MotionMode.Off, OverlayOpacity = 1 };
        using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName) { IgnoresRealCallsForTesting = true };
        controller.PrepareReadyForTest(folder.FullName, new OutputDevice(Guid.NewGuid(), "Speakers (Realtek(R) Audio)", OutputStatus.Registered));
        var w = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false, Left = 0, Top = 0 };
        w.Show();
        state.ApoState = ApoState.Ready;
        void Hold(EqVisualizer c, int band, double db)
        {
            var area = c.Ribbon ? new Rect(0, 0, c.ActualWidth, c.ActualHeight - 18) : c.PlotBounds;
            var k = c.Ribbon ? area.Height * .42 / 12 : area.Height / 24;
            var p = new Point(area.Left + area.Width * (band + .5) / 10, area.Top + area.Height / 2);
            c.Press(p);
            c.Drag(p - new Vector(0, db * k));
        }
        controller.AdjustBand(4, 2.5);
        controller.AdjustBand(6, 2);
        Hold(w.MainEq, 5, 4);
        await Shot(w, "studio-drag");
        w.MainEq.EndDrag();
        controller.SaveAdjustment();
        await Shot(w, "studio-saved");
        controller.Undo();
        state.LoungeMode = true;
        await TestDialog.Idle();
        Hold(w.LoungePanel.LoungeEq, 5, .5);
        await Shot(w, "lounge-drag");
        w.LoungePanel.LoungeEq.EndDrag();
        w.LoungePanel.EnterIdleForTesting();
        await Shot(w, "lounge-idle");
        w.LoungePanel.WakeChromeForTesting();
        w.Width = 680; w.Height = 640;
        await Shot(w, "lounge-small");
        w.Width = 1900; w.Height = 1020;
        await Shot(w, "lounge-big");
        state.LoungeMode = false;
        await Shot(w, "studio-big");
        w.Width = 680; w.Height = 640;
        await Shot(w, "studio-small");
        var o = new OverlayWindow(state, controller.SetBypass, controller) { ShowInTaskbar = false };
        o.PlaceAt(20, 20);
        o.Show();
        await Shot(o, "overlay-rest");
        o.Activity(true);
        Hold(o.OverlayEq, 5, .5);
        await Shot(o, "overlay-drag");
        o.OverlayEq.EndDrag();
        o.Chrome.Hide();
        await Shot(o, "overlay-idle");
        o.Close();
        w.Close();
        ThemeManager.ResetForTesting();
    });
}
