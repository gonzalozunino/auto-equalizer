using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoEqualizer;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Listening;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;
using AutoEqualizer.Themes;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

// Takes the Microsoft Store screenshots: opens the app's real windows with an invented song and saves one PNG per scene.
// Usage: StoreScreenshots <output folder>. Meant for GitHub's Windows runners: it covers the screen while it runs.
// Scenes and captions are listed in store/screenshots.json; a scene added here needs its entry there.
static class Program
{
    private static string _out = "";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: StoreScreenshots <output folder>");
            return 2;
        }
        _out = args[0];
        Directory.CreateDirectory(_out);

        // Windows load their icon from the entry assembly. The app's own App class is never created, so nothing it
        // starts (Equalizer APO, media watcher, tray icon) runs here.
        Assembly.SetEntryAssembly(typeof(MainWindow).Assembly);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
        app.Resources.MergedDictionaries.Add(new ControlsDictionary());
        ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Dark, albumTint: false, MotionMode.Full);

        var result = 1;
        app.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await TakeAll();
                result = 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
            }
            app.Shutdown();
        });
        app.Run();
        return result;
    }

    private static async Task TakeAll()
    {
        SetCursorPos(0, 0); // Away from the cards, so none shows as hovered.

        var state = Playing("Paper Lanterns", "The Night Trams", Genre.Rock, Color.FromRgb(0xE4, 0x5A, 0x3C), Color.FromRgb(0x5B, 0x2A, 0x86));
        await WithMainWindow(state, _ => Task.CompletedTask, "1-main");

        state = Playing("Long Way to Lisbon", "Ines Marrow", Genre.Pop, Color.FromRgb(0xE8, 0x6A, 0x8C), Color.FromRgb(0x3A, 0x3F, 0x9E));
        await WithMainWindow(state, window =>
        {
            Click((ButtonBase)window.FindName("GenrePill"));
            return Task.CompletedTask;
        }, "2-genre", window => ((Popup)window.FindName("GenreMenu")).IsOpen);

        state = Playing("Iron Orchard", "Hollow Cranes", Genre.Rock, Color.FromRgb(0x8E, 0x9A, 0xAF), Color.FromRgb(0x1E, 0x1B, 0x2E));
        await WithMainWindow(state, async window =>
        {
            // The store takes ten screenshots at most. Sample measurements: nothing is played or captured here.
            var sound = new EqPreset(state.Genre, state.Gains);
            var reading = new SongReading(new double[10], [0, 5, 1.5, 0, 0, 0], 10, null, 90)
            {
                Detail = [.. SongReading.DetailHz.Select(hz => 6 - 3 * Math.Abs(Math.Log2(hz / 90)))],
            };
            var layer = new SoundLayer(SoundLayerKind.Preset, DefaultPresets.For(Genre.Flat).Gains, state.Gains);
            var assistant = new AssistantWindow(new AssistantHost
            {
                Preset = state.GenreName, Track = state.TrackTitle, Basis = [.. state.Gains],
                Player = needsMusic => new ComparisonPlayer(needsMusic, () => state.TrackTitle, _ => new Passage(), _ => { }),
                Compare = (_, _) => true, EndCompare = () => { }, SetListening = _ => { },
                Song = new SongHost
                {
                    Track = () => state.TrackTitle,
                    Ask = topic => new SongAnswer(SongAnswerKind.Ready, topic)
                    {
                        Track = state.TrackTitle, Preset = state.GenreName, Songs = state.Genre.InSentence(), Sound = sound, Ceiling = sound.Preamp,
                        Report = SongReport.Of(topic, reading, state.Genre, state.GenreName, [layer]),
                    },
                    IsCurrent = _ => true, Compare = (_, _, _) => true, Keep = (_, _) => KeepResult.Remembered,
                    TurnOn = () => { }, Retry = () => { }, CanTune = true,
                },
            }) { Owner = window };
            assistant.Show();
            await Settle();
            Click((ButtonBase)assistant.FindName("BoomyButton"));
        }, "3-ask", window => ((FrameworkElement)window.OwnedWindows.OfType<AssistantWindow>().Single().FindName("FixPanel")).IsVisible);

        state = Playing("Slow Harbor", "Mina Oakes", Genre.Acoustic, Color.FromRgb(0x2F, 0x8F, 0x83), Color.FromRgb(0x1B, 0x3A, 0x5C));
        state.Customs.Add(new CustomPreset("Late night", [4, 3, 2, 0, -1, -1, 0, 1, 2, 2]));
        await WithMainWindow(state, async window =>
        {
            Click(EditButton(window, "Late night"));
            await Settle();
            Unselect(window);
            state.Status = "Editing \"Late night\"";
        }, "4-editor");

        state = Playing("Glass Circuit", "Velvet Static", Genre.Electronic, Color.FromRgb(0x4B, 0x6B, 0xFF), Color.FromRgb(0xD8, 0x4F, 0xC8));
        await TakeOverlay(state, "5-overlay");

        state = Playing("Corner of Fifth", "Ada Lowell Trio", Genre.Jazz, Color.FromRgb(0xE0, 0xA0, 0x30), Color.FromRgb(0x6A, 0x2C, 0x2C));
        await WithMainWindow(state, window =>
        {
            state.LowVolumeBoost = true;
            Click((ButtonBase)window.FindName("SettingsButton"));
            return Task.CompletedTask;
        }, "6-settings");

        state = Playing("Blue Kitchen", "Mina Sol Trio", Genre.Jazz, Color.FromRgb(0x3C, 0x7D, 0xC4), Color.FromRgb(0x24, 0x1E, 0x4E));
        await WithMainWindow(state, _ =>
        {
            const string phrase = "Dinner with friends, keep it soft";
            state.Session = new SoundSession(phrase, SoundAssistant.Suggest(phrase)!, 1);
            return Task.CompletedTask;
        }, "7-session", _ => state.HasSession);

        state = Playing("Sunset Lines", "Luna Vale", Genre.Rock, Color.FromRgb(0xE5, 0x76, 0x44), Color.FromRgb(0x59, 0x31, 0x91));
        await WithMainWindow(state, _ =>
        {
            // A sample calibration for the graph only. Never load or change a listener's profile.
            var profile = new SoundProfile(1, [2.5, 2, 1, 0, -1, 0, 1.5, 2, 1, 0]);
            state.ProfileEnabled = true;
            state.ProfileIntensity = 0.8;
            state.AppliedGains = profile.Apply(state.Gains, 0.8);
            return Task.CompletedTask;
        }, "8-my-sound", window => ((FrameworkElement)window.FindName("DnaToolbar")).IsVisible);

        state = Playing("Midnight Drive", "Neon Atlas", Genre.Electronic, Color.FromRgb(0x27, 0xAB, 0xAE), Color.FromRgb(0x46, 0x24, 0x91));
        await WithMainWindow(state, async window =>
        {
            const string phrase = "Late at night";
            state.Session = new SoundSession(phrase, SoundAssistant.Suggest(phrase)!, 1);
            Click((ButtonBase)window.FindName("SongButton"));
            await Settle();
        }, "9-why", window => ((FrameworkElement)window.FindName("WhyPanel")).IsVisible &&
            ((TextBlock)window.FindName("WhyAfter")).Text == "What you hear");

        state = Playing("Tidal Lights", "Ora Fields", Genre.HipHop, Color.FromRgb(0x2B, 0x9C, 0xC9), Color.FromRgb(0x5A, 0x2A, 0x7C));
        await WithMainWindow(state, async window =>
        {
            // A sample reading. Nothing is played or captured here.
            state.Ear = new SongEar(EarStatus.Ready, 1, new SongReading(
                [11.2, 5, 2.2, 0.8, -0.2, -1.2, -3.6, -3.4, 0.4, 1.4], [11.2, 2.6, 0.3, -1, -3.5, 0.9], 8.4, 4.2, 95));
            state.Fit = SongFit.Of(state.Genre, state.Gains, state.Ear.Reading!);
            Click((ButtonBase)window.FindName("EarChip"));
            await Settle();
        }, "10-song", window => ((TextBlock)window.FindName("WhyAfter")).Text == "This song" &&
            LogicalTreeHelper.FindLogicalNode(window, "EaseButton") is FrameworkElement { IsVisible: true });
    }

    // ---------- Scenes ----------

    private static AppState Playing(string title, string artist, Genre genre, Color a, Color b) => new()
    {
        TrackTitle = title, Artist = artist, HasTrack = true, IsPlaying = true, Cover = MakeCover(a, b),
        Genre = genre, DetectedGenre = genre, Status = $"{genre.DisplayName()} preset, picked for this song",
        Appearance = AppearanceMode.Dark,
    };

    private static async Task WithMainWindow(AppState state, Func<MainWindow, Task> arrange, string name,
        Func<MainWindow, bool>? stillThere = null)
    {
        var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings());
        var window = new MainWindow(state, controller) { WindowState = WindowState.Maximized, AllowClose = true };
        window.Show();
        window.Activate();
        await Settle();
        await arrange(window);
        await Settle();
        // Hides the "install Equalizer APO" banner. Only now that no change is waiting to be written: there's no
        // Equalizer APO here, so a write would fail and leave its error on screen.
        state.ApoState = ApoState.Ready;
        await Settle();
        if (state.Status.StartsWith("Couldn't")) throw new InvalidOperationException($"{name} would show an error: {state.Status}");
        if (stillThere?.Invoke(window) == false) throw new InvalidOperationException($"{name} lost what it was going to show.");
        Save(name);
        window.Close();
        await Settle();
    }

    /// <summary>The overlay is small, so it's drawn three times bigger (as vectors, so it stays sharp) on a plain backdrop.</summary>
    private static async Task TakeOverlay(AppState state, string name)
    {
        const double scale = 3;
        state.OverlayOpacity = 1;
        var area = SystemParameters.WorkArea;
        var backdrop = new Window
        {
            Style = new Style(typeof(Window)), // WPF-UI's own style can't be applied to a borderless window here.
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Left = area.Left, Top = area.Top, Width = area.Width, Height = area.Height,
            Background = new LinearGradientBrush(Color.FromRgb(0x1C, 0x24, 0x4A), Color.FromRgb(0x4A, 0x22, 0x5C), 35),
        };
        backdrop.Show();
        var overlay = new OverlayWindow(state);
        overlay.Width *= scale;
        overlay.Height *= scale;
        ((FrameworkElement)overlay.Content).LayoutTransform = new ScaleTransform(scale, scale);
        overlay.Left = area.Left + (area.Width - overlay.Width) / 2;
        overlay.Top = area.Top + (area.Height - overlay.Height) / 2;
        overlay.Show();
        await Settle();
        Save(name);
        overlay.Close();
        backdrop.Close();
        await Settle();
    }

    /// <summary>An invented cover, so no real artwork ends up in the Store.</summary>
    private static ImageSource MakeCover(Color a, Color b)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(a, b, 60), null, new Rect(0, 0, 300, 300));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xF1, 0xD6)), null, new Point(196, 108), 52, 52);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x70, 0x12, 0x10, 0x20)), null,
                Geometry.Parse("M0,214 C60,170 110,250 170,205 C220,170 260,215 300,190 V300 H0 Z"));
        }
        var bitmap = new RenderTargetBitmap(300, 300, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // ---------- Helpers ----------

    private static Button EditButton(Window window, string preset) =>
        // A preset can also be in the catalog, which is closed.
        Descendants<Button>(window).Single(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == $"Edit {preset}");

    private sealed class Passage : IPassage
    {
        public TimeSpan Delay => TimeSpan.Zero;
        public bool Restart() => true;
        public void Next() { }
        public void Dispose() { }
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>Opening the editor selects the preset's name; drop the focus so the shot shows it unselected.</summary>
    private static void Unselect(Window window)
    {
        System.Windows.Input.Keyboard.ClearFocus();
        foreach (var box in Descendants<TextBox>(window)) box.Select(0, 0);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    /// <summary>Lets layout, bindings and the curve's glide animation finish.</summary>
    private static async Task Settle()
    {
        await Task.Delay(1200);
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
    }

    /// <summary>Saves what's on screen, without the taskbar.</summary>
    private static void Save(string name)
    {
        var work = new RECT();
        if (!SystemParametersInfo(0x30 /* SPI_GETWORKAREA */, 0, ref work, 0)) throw new InvalidOperationException("No work area.");
        int width = work.Right - work.Left, height = work.Bottom - work.Top;
        // The Store refuses anything smaller.
        if (width < 1366 || height < 768) throw new InvalidOperationException($"The screen is too small: {width}x{height}.");

        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, width, height);
        try
        {
            SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, screen, work.Left, work.Top, 0x40CC0020 /* SRCCOPY | CAPTUREBLT */))
                throw new InvalidOperationException("Couldn't copy the screen.");
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0)));
            using var file = File.Create(Path.Combine(_out, name + ".png"));
            encoder.Save(file);
        }
        finally
        {
            DeleteDC(memory);
            DeleteObject(bitmap);
            ReleaseDC(0, screen);
        }
        Console.WriteLine($"{name}.png {width}x{height}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint action, uint param, ref RECT value, uint flags);
    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] private static extern nint GetDC(nint window);
    [DllImport("user32")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32")] private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint operation);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
}
