using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoEqualizer;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Learning;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;
using AutoEqualizer.SoundDna.Learning;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;
using Button = System.Windows.Controls.Button;

static class P
{
    static readonly Guid Out = Guid.NewGuid();
    static int _n;
    [STAThread]
    static void Main()
    {
        Assembly.SetEntryAssembly(typeof(MainWindow).Assembly);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
        app.Resources.MergedDictionaries.Add(new ControlsDictionary());
        app.Resources["EqGradient"] = new LinearGradientBrush([new(Color.FromRgb(0x60, 0xCD, 0xFF), 0), new(Color.FromRgb(0x8C, 0x8C, 0xFF), .5), new(Color.FromRgb(0xE6, 0x6E, 0xDC), 1)], new Point(0, 0), new Point(1, 0));
        app.Dispatcher.BeginInvoke(async () =>
        {
            try { await Run(); } catch (Exception e) { Console.WriteLine(e); }
            Environment.Exit(0);
        });
        app.Run();
    }

    static LearningModel NewModel(out string file)
    {
        var root = Path.Combine(Path.GetTempPath(), "ae-shots-" + _n++);
        var m = new LearningModel(new LearnedPreferences(Path.Combine(root, "l"), Path.Combine(root, "p")));
        file = Path.Combine(root, "l", $"{Out:N}.json");
        m.Select(Out, "Speakers (Realtek(R) Audio)"); m.SetEnabled(true);
        return m;
    }
    static void Learn(LearningModel m, Genre g, double b = 0, double mi = 0, double t = 0, int times = 3)
    {
        for (var i = 0; i < times; i++) m.PresetSaved(Out, g, new double[10], [b, b, b, mi, mi, mi, mi, t, t, t]);
    }

    record App(MainWindow W, LearningModel M, LearningCard Card, LearningSettings Set, string File);
    static async Task<App> Open(double w = 800, double h = 800)
    {
        var state = new AppState(); var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings());
        var win = new MainWindow(state, controller) { Width = w, Height = h, WindowStartupLocation = WindowStartupLocation.Manual, Left = 60, Top = 20, AllowClose = true };
        var m = NewModel(out var file);
        // What the integration would add. The real MainWindow has none of this yet.
        var card = new LearningCard { Model = m, Margin = new Thickness(20, 0, 20, 16) };
        var set = new LearningSettings { Model = m, Margin = new Thickness(0, 10, 0, 0) };
        var body = (Grid)win.FindName("Body");
        var status = body.Children.OfType<Grid>().Last(g => Grid.GetRow(g) == 4);
        var root = (Grid)body.Parent; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(card, 2); root.Children.Add(card);
        void Sync() => status.Visibility = card.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        m.Changed += (_, _) => Sync();
        body.SizeChanged += (_, _) => typeof(MainWindow).GetMethod("UpdateSettingsHeight", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(win, null);
        var panel = (StackPanel)((ScrollViewer)win.FindName("SettingsScroll")).Content;
        panel.Children.Insert(1, set);
        panel.Children.Insert(2, new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0x34, 0x34, 0x3F)), Margin = new Thickness(0, 12, 0, 10) });
        win.Show(); win.Activate();
        state.TrackTitle = "Angie"; state.Artist = "The Rolling Stones"; state.HasTrack = true; state.IsPlaying = true; state.Genre = Genre.Rock; state.DetectedGenre = Genre.Rock; state.Status = "Rock preset saved"; state.ApoState = ApoState.Ready;
        await Idle(700);
        Console.WriteLine($"window {win.ActualWidth}x{win.ActualHeight}");
        return new(win, m, card, set, file);
    }
    static void OpenSettings(App a) => typeof(MainWindow).GetMethod("OnSettings", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(a.W, [a.W, new RoutedEventArgs()]);
    static void Fill(LearningModel m)
    {
        Learn(m, Genre.Rock, b: 2); m.Answer(LearningScope.AllGenres);
        Learn(m, Genre.Jazz, b: -2, times: 4); m.Answer(LearningScope.ThisGenre);
        Learn(m, Genre.Pop, t: -1.6); m.Hide();
    }
    static T F<T>(FrameworkElement c, string n) where T : class => (T)c.FindName(n);
    static void Click(UIElement b) => ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(b).GetPattern(PatternInterface.Invoke)).Invoke();

    static async Task Run()
    {
        var a = await Open();
        Learn(a.M, Genre.Rock, b: 2); await Shot(a.W, "1-question");
        a.M.Answer(LearningScope.AllGenres); await Shot(a.W, "2-answered");
        Learn(a.M, Genre.Jazz, b: -2); await Shot(a.W, "3-conflict");
        a.M.Dismiss(); await Shot(a.W, "2-dismissed");
        Learn(a.M, Genre.Rock, b: -2, times: 6); await Shot(a.W, "3-changed-mind");
        Learn(a.M, Genre.Classical, b: 2, mi: -2, t: 2); await Shot(a.W, "question-longest");
        Learn(a.M, Genre.Pop, t: -2);
        File.Delete(a.File); Directory.CreateDirectory(a.File); a.M.Answer(LearningScope.AllGenres); await Shot(a.W, "question-not-saved");
        a.W.Close();

        a = await Open(); Learn(a.M, Genre.Rock, b: 2); await Idle(200);
        F<Button>(a.Card, "OnlyButton").Focus(); keybd_event(9, 0, 0, 0); keybd_event(9, 0, 2, 0); await Shot(a.W, "keyboard-focus");
        a.W.Close();

        a = await Open(); OpenSettings(a); await Shot(a.W, "4-settings-empty");
        Fill(a.M); await Shot(a.W, "4-settings");
        a.M.Remove(a.M.Preferences[0]); await Shot(a.W, "4-settings-forgot"); a.M.Undo();
        Learn(a.M, Genre.Metal, t: 2); await Shot(a.W, "4-settings-and-question");
        a.M.SetEnabled(false); await Shot(a.W, "5-learning-off");
        a.M.Select(null, ""); await Shot(a.W, "settings-no-output");
        File.WriteAllText(a.File, "damaged"); a.M.Select(Out, "Speakers (Realtek(R) Audio)"); await Shot(a.W, "settings-unreadable");
        a.W.Close();

        a = await Open(680, 640); Learn(a.M, Genre.Rock, b: 2); await Shot(a.W, "small-question");
        a.M.Hide(); Fill(a.M); OpenSettings(a); await Shot(a.W, "small-settings"); a.W.Close();

        foreach (var pct in new[] { 125, 150 })
        {
            a = await Open(); Scale(a.W, pct, 800, pct == 150 ? 660 : 800); await Idle(400);
            Learn(a.M, Genre.Rock, b: 2); await Shot(a.W, $"scale-{pct}-question");
            a.M.Hide(); Fill(a.M); OpenSettings(a); await Shot(a.W, $"scale-{pct}-settings"); a.W.Close();
        }
        foreach (var (w, h, pct) in new[] { (640, 700, 100), (480, 480, 150) }) await Dna(w, h, pct);
    }

    static void Scale(Window w, int pct, int dw, int dh)
    {
        var h = new WindowInteropHelper(w).Handle; var dpi = 96 * pct / 100;
        var r = new RECT { L = 40, T = 10, R = 40 + dw * pct / 100, B = 10 + dh * pct / 100 };
        SendMessage(h, 0x02E0, (dpi << 16) | dpi, ref r);
        SetWindowPos(h, 0, r.L, r.T, r.R - r.L, r.B - r.T, 0x14);
        Console.WriteLine($"dpi {VisualTreeHelper.GetDpi(w).DpiScaleX}");
    }

    static async Task Dna(int w, int h, int pct)
    {
        var d = new SoundDnaWindow("Speakers (Realtek(R) Audio)", _ => true, (_, _, _) => true, (_, _) => true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 60, Top = 20 };
        var m = NewModel(out _); var card = new LearningCard { Model = m, Margin = new Thickness(28, 0, 28, 16) };
        d.Show(); d.Width = w; d.Height = h; if (pct != 100) Scale(d, pct, w, h);
        await Idle(400);
        Click(F<Button>(d, "StartButton")); await Idle(100);
        for (var i = 0; i < PreferenceSession.TotalRounds; i++) { foreach (var n in new[] { "ListenA", "ListenB", i % 3 == 0 ? "VoteB" : "VoteA" }) { Click(F<Button>(d, n)); await Idle(30); } }
        var root = (Grid)d.Content; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(card, root.RowDefinitions.Count - 1); root.Children.Add(card);
        Learn(m, Genre.Rock, b: 2); await Shot(d, $"with-intensity-{w}-{pct}"); d.Close();
    }

    static async Task Idle(int ms) { await Task.Delay(ms); await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
    static async Task Shot(Window win, string name)
    {
        await Idle(400); if (win.DataContext is AppState st) st.Status = "Rock preset saved"; await Idle(50);
        var h = new WindowInteropHelper(win).Handle; GetWindowRect(h, out var r); int w = r.R - r.L, ht = r.B - r.T;
        nint screen = GetDC(0), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, ht); SelectObject(mem, bmp);
        BitBlt(mem, 0, 0, w, ht, screen, r.L, r.T, 0x40CC0020);
        var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0)));
        Directory.CreateDirectory("shots"); using (var s = File.Create($"shots/{name}.png")) enc.Save(s);
        DeleteObject(bmp); DeleteDC(mem); ReleaseDC(0, screen); Console.WriteLine($"shot {name} {w}x{ht}");
    }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);
    [DllImport("user32")] static extern bool SetWindowPos(nint h, nint a, int x, int y, int w, int hh, uint f);
    [DllImport("user32", EntryPoint = "SendMessageW")] static extern nint SendMessage(nint h, uint m, nint w, ref RECT l);
    [DllImport("user32")] static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32")] static extern nint GetDC(nint h);
    [DllImport("user32")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] static extern bool BitBlt(nint d, int x, int y, int w, int h, nint s, int sx, int sy, uint op);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern bool DeleteDC(nint o);
}
