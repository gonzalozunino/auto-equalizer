using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AutoEqualizer;
using AutoEqualizer.Core;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;
using static UsageCheck.Report;

namespace UsageCheck;

// Temporary usage check of main. "exe <path>" uses the published app from the outside. "flows" uses the app's real windows
// and controller with an invented calibrated output, because GitHub's machines have no speakers.
static class Program
{
    private static string _data = "";
    private static AppState _state = null!;
    private static AutoEqController _controller = null!;
    private static MainWindow _window = null!;
    private static OutputDevice _output = OutputDevice.None;
    private static readonly OutputDevice Emberton = new(Guid.NewGuid(), "Emberton II", OutputStatus.Registered);
    private static readonly OutputDevice Headphones = new(Guid.NewGuid(), "Headphones", OutputStatus.Registered);

    [STAThread]
    private static int Main(string[] args)
    {
        Out = args[0];
        Apo = args[1];
        Directory.CreateDirectory(Out);
        SetCursorPos(0, 0);
        if (args[2] == "exe")
        {
            RealApp.Run(args[3]);
            return Failed;
        }
        Assembly.SetEntryAssembly(typeof(MainWindow).Assembly);
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
        app.Resources.MergedDictionaries.Add(new ControlsDictionary());
        app.DispatcherUnhandledException += (_, e) =>
        {
            Check("No unhandled error", false, e.Exception.ToString());
            e.Handled = true;
        };
        app.Dispatcher.BeginInvoke(async () =>
        {
            foreach (var step in new (string, Func<Task>)[]
                     {
                         ("open", Open), ("calibrate", Calibrate), ("dna", DnaControls), ("learn", Learn), ("shared presets", SharedPresets),
                         ("assistant", Assistant), ("output changes", OutputChanges), ("damaged learning", DamagedLearning), ("start over", StartOver),
                     })
            {
                Console.WriteLine($"--- {step.Item1}");
                try { await step.Item2(); }
                catch (Exception e) { Check($"Step \"{step.Item1}\" finishes", false, e.ToString()); }
            }
            app.Shutdown();
        });
        app.Run();
        return Failed;
    }

    private static async Task Open()
    {
        _data = Directory.CreateTempSubdirectory("ae-usage-").FullName;
        _state = new AppState
        {
            TrackTitle = "Paper Lanterns", Artist = "The Night Trams", HasTrack = true, IsPlaying = true,
            Genre = Genre.Rock, DetectedGenre = Genre.Rock, Status = "Rock preset, picked for this song",
        };
        _controller = new AutoEqController(_state, Dispatcher.CurrentDispatcher, new Settings(), _data);
        _window = new MainWindow(_state, _controller) { AllowClose = true };
        _window.Show();
        _window.Activate();
        _controller.CheckApo();
        Field("_watchingOutput").SetValue(_controller, true);
        Use(Emberton);
        await Settle();
        Check("Equalizer APO's folder is found and ready", _state.ApoState == ApoState.Ready);
        Check("The base preset plays before calibrating", Close(ApoGains(), Factory(Genre.Rock)), Text(ApoGains()));
        await OpenSettings();
        Check("Calibrate is available", Named<Button>("CalibrateButton").IsEnabled);
        await Shoot("10-settings-before-calibrating");
    }

    private static async Task Calibrate()
    {
        Press(Named<Button>("CalibrateButton"));
        var dialog = await Dialog<SoundDnaWindow>();
        await Shoot("11-calibration-intro", dialog);
        T In<T>(string name) => (T)dialog.FindName(name);
        Press(In<Button>("StartButton"));
        await Settle(300);
        var rounds = 0;
        while (In<FrameworkElement>("RoundStep").IsVisible && rounds < 20)
        {
            Press(In<Button>("ListenA"));
            await Settle(120);
            var a = ApoGains();
            Press(In<Button>("ListenB"));
            await Settle(120);
            var b = ApoGains();
            if (rounds == 1) await Shoot("12-calibration-round", dialog);
            // An invented listener who likes bass and doesn't care about the rest.
            var difference = a[1] - a[5] - (b[1] - b[5]);
            Press(In<Button>(difference > .5 ? "VoteA" : difference < -.5 ? "VoteB" : "VoteNone"));
            await Settle(150);
            rounds++;
        }
        Check("Calibration ends in 6 to 12 rounds", rounds is >= 6 and <= 12, $"{rounds} rounds");
        await Settle();
        var after = ApoGains();
        Press(In<Button>("BeforeButton"));
        await Settle(400);
        var before = ApoGains();
        Check("Before and After switch the sound", after[1] > before[1], $"after {Text(after)} / before {Text(before)}");
        Press(In<Button>("AfterButton"));
        await Shoot("13-calibration-result", dialog);
        Press(In<Button>("SaveButton"));
        await Until(() => !dialog.IsVisible);
        await Settle();
        Check("The profile is saved and plays", _state.ProfileIntensity == 1 && ApoGains()[1] > Factory(Genre.Rock)[1], Text(ApoGains()));
        await Shoot("14-settings-calibrated");
        await CloseSettings();
        await Shoot("15-main-with-sound-dna");
        _window.Width = 680; _window.Height = 640;
        await Shoot("15b-main-small");
        _window.WindowState = WindowState.Maximized;
        await Shoot("15c-main-maximized");
        _window.WindowState = WindowState.Normal; _window.Width = 800; _window.Height = 800;
        await Settle();
    }

    private static async Task DnaControls()
    {
        var on = ApoGains();
        Toggle(Named<ToggleButton>("DnaToggle"));
        await Settle();
        Check("Switching Sound DNA off leaves only the preset (no double EQ)", Close(ApoGains(), Factory(Genre.Rock)), Text(ApoGains()));
        Toggle(Named<ToggleButton>("DnaToggle"));
        await Settle();
        Check("Switching it back on restores the same sound", Close(ApoGains(), on), Text(ApoGains()));
        Named<Slider>("DnaSlider").Value = 50;
        await Settle();
        var half = ApoGains()[1] - Factory(Genre.Rock)[1];
        Check("50% intensity applies half", Math.Abs(half - (on[1] - Factory(Genre.Rock)[1]) / 2) < .11, $"{half:0.0} dB");
        Named<Slider>("DnaSlider").Value = 100;
        await Settle();
    }

    private static async Task Learn()
    {
        await OpenSettings();
        var section = Named<FrameworkElement>("LearningSection");
        Toggle((ToggleButton)section.FindName("Toggle"));
        await Settle();
        Check("Learning turns on", _controller.Learning.Enabled);
        await CloseSettings();
        for (var i = 0; i < 3; i++) await Edit("Rock", bands => { bands[0].Value += 2; bands[1].Value += 2; });
        var card = Named<FrameworkElement>("PreferenceCard");
        Check("After three bass edits in Rock, the app asks", card.IsVisible && _controller.Learning.Suggestion != null);
        await Shoot("16-learning-question");
        Pick("Jazz");
        await Settle();
        var jazz = ApoGains();
        for (var i = 0; i < 1; i++) await Edit("Rock", bands => { bands[0].Value += 1; bands[1].Value += 1; });
        Pick("Jazz");
        await Settle();
        Check("Nothing reaches Jazz until the user says so", Close(ApoGains(), jazz), Text(ApoGains()));
        await Edit("Rock", bands => { bands[0].Value += 1; bands[1].Value += 1; });
        if (Check("The question comes back with the next save", _controller.Learning.Suggestion != null))
            Press((Button)card.FindName("AllButton"));
        await Settle();
        await Shoot("17-learning-answered");
        Pick("Jazz");
        await Settle();
        Check("All genres brings the learned bass to Jazz", ApoGains()[0] > jazz[0], $"{Text(jazz)} -> {Text(ApoGains())}");
        await OpenSettings();
        await Shoot("18-settings-learned");
        await CloseSettings();
    }

    private static async Task SharedPresets()
    {
        Pick("Jazz");
        await Settle();
        var before = ApoGains();
        await Edit("Jazz", _ => { });
        Check("Opening and saving without changes leaves Jazz as shipped", !_state.GenrePresets.IsEdited(Genre.Jazz));
        await Edit("Jazz", bands => bands[9].Value += 2);
        Pick("Jazz");
        await Settle();
        Check("Editing only the treble keeps the learned bass here", Math.Abs(ApoGains()[0] - before[0]) < .11, Text(ApoGains()));
        Check("The saved preset has the shipped bass", _state.GenrePresets.GainsFor(Genre.Jazz)[0] == Factory(Genre.Jazz)[0], Text(_state.GenrePresets.GainsFor(Genre.Jazz)));
        Use(Headphones);
        await Settle();
        Check("The headphones get the edit without the learned bass", Close(ApoGains(), _state.GenrePresets.GainsFor(Genre.Jazz)), Text(ApoGains()));
        await Shoot("19-headphones");
        Use(Emberton);
        await Settle();
        Check("Going back to the Emberton restores its profile", Math.Abs(ApoGains()[0] - before[0]) < .11, Text(ApoGains()));
    }

    private static async Task Assistant()
    {
        var playing = ApoGains();
        var dialog = await OpenAssistant("too forward vocals");
        Check("\"too forward vocals\" lowers them", ((TextBlock)dialog.FindName("Summary")).Text == "Softer vocals");
        Press((Button)dialog.FindName("After"));
        await Settle(600);
        var after = ApoGains();
        Check("After lowers the vocals", after[6] < playing[6], $"{Text(playing)} -> {Text(after)}");
        await Shoot("20-assistant-softer-vocals", dialog);
        Press((Button)dialog.FindName("UseButton"));
        await Until(() => Named<FrameworkElement>("EditorPanel").IsVisible);
        await Settle();
        Check("The editor starts with what After played", Close(ApoGains(), after), Text(ApoGains()));
        ((TextBox)_window.FindName("EditorName")).Text = "Soft jazz";
        await Shoot("21-assistant-to-editor");
        Press(Named<Button>("EditorSaveButton"));
        await Settle();
        Check("The saved preset sounds the same", Close(ApoGains(), after), Text(ApoGains()));
        await Shoot("22-new-preset");
    }

    private static async Task OutputChanges()
    {
        var dialog = await OpenAssistant("more bass");
        Press((Button)dialog.FindName("After"));
        await Settle(500);
        Use(Headphones);
        await Settle();
        Check("Changing output closes the assistant", !dialog.IsVisible);
        Check("and leaves no preview playing", Close(ApoGains(), _state.Gains), Text(ApoGains()));
        await OpenSettings();
        Press(Named<Button>("CalibrateButton"));
        var calibration = await Dialog<SoundDnaWindow>();
        Press((Button)calibration.FindName("StartButton"));
        await Settle(300);
        Press((Button)calibration.FindName("ListenA"));
        await Settle(300);
        Use(Emberton);
        await Settle();
        Check("Changing output closes the calibration", !calibration.IsVisible);
        Check("and the Emberton keeps its own profile", _state.ProfileIntensity == 1 && !ApoText().Contains("Preset: My Sound."), ApoText().Split('\n')[0]);
        Check("The headphones got no profile", Directory.GetFiles(Path.Combine(_data, "sound-profiles")).Length == 1);
        await CloseSettings();
    }

    private static async Task DamagedLearning()
    {
        var file = Path.Combine(_data, "learned-preferences", $"{Emberton.EndpointId:N}.json");
        var good = File.ReadAllText(file);
        File.WriteAllText(file, "{ damaged");
        Use(Headphones);
        Use(Emberton);
        await Settle();
        Toggle(Named<ToggleButton>("DnaToggle"));
        await Settle();
        Check("With damaged learning, Sound DNA can still be switched off", _state.ProfileEnabled == false, _state.Status);
        Toggle(Named<ToggleButton>("DnaToggle"));
        await OpenSettings();
        await Shoot("23-damaged-learning");
        await CloseSettings();
        Check("The damaged file isn't touched", File.ReadAllText(file) == "{ damaged");
        File.WriteAllText(file, good);
        Use(Headphones);
        Use(Emberton);
        await Settle();
    }

    private static async Task StartOver()
    {
        var folder = Path.Combine(_data, "sound-profiles");
        File.WriteAllText(Path.Combine(folder, $"{Emberton.EndpointId:N}.json"), "{ damaged");
        Use(Headphones);
        Use(Emberton);
        await Settle();
        Check("A damaged profile plays the base preset", Close(ApoGains(), _state.Gains) || _state.ActiveCustom != null, Text(ApoGains()));
        await OpenSettings();
        var link = Named<TextBlock>("RemoveProfileLink");
        Check("Start over is shown", link.IsVisible && Named<Run>("RemoveProfileText").Text == "Start over");
        Check("Calibrate is off until then", !Named<Button>("CalibrateButton").IsEnabled);
        await Shoot("24-damaged-profile");
        _ = _window.Dispatcher.BeginInvoke(() => link.Inlines.OfType<Hyperlink>().Single().DoClick()); // It returns when the dialog closes.
        var box = await Dialog<Wpf.Ui.Controls.MessageBox>();
        await Shoot("25-start-over", box);
        Press(Descendants<Button>(box).Single(b => b.Content as string == "Start over"));
        await Until(() => !box.IsVisible);
        await Settle();
        Check("The damaged file is kept as a copy", Directory.GetFiles(folder, "*.unreadable-*").Length == 1);
        Check("Calibrate is available again", Named<Button>("CalibrateButton").IsEnabled && !link.IsVisible);
        await Shoot("26-after-start-over");
        Press(Named<Button>("CalibrateButton"));
        var dialog = await Dialog<SoundDnaWindow>();
        Check("The calibration opens", dialog.IsVisible);
        dialog.Close();
        await Settle();
        _window.Close();
    }

    // ---------- Using the app ----------

    private static IReadOnlyList<double> Factory(Genre genre) => DefaultPresets.For(genre).Gains;

    private static FieldInfo Field(string name) => typeof(AutoEqController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>What the app does when Windows reports another default output, minus reading a real one.</summary>
    private static void Use(OutputDevice output)
    {
        _output = output;
        var check = Field("_outputCheck").GetValue(_controller)!;
        check.GetType().GetMethod("Cancel")!.Invoke(check, null);
        typeof(AutoEqController).GetMethod("SelectOutput", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_controller, [output, true]);
    }

    private static async Task OpenSettings()
    {
        Press(Named<Button>("SettingsButton"));
        await Until(() => Named<FrameworkElement>("SettingsPanel").IsVisible);
        Use(_output); // Settings reads the output again, and there is none here.
        await Settle();
    }

    private static async Task CloseSettings()
    {
        Press(Descendants<Button>(Named<DependencyObject>("SettingsPanel")).Single(b => b.Content as string == "Done"));
        await Settle(400);
    }

    private static void Pick(string genre) => Press(Descendants<Button>(Named<DependencyObject>("PresetGrid")).Single(b => NameOf(b) == genre));

    private static async Task Edit(string genre, Action<List<Slider>> change)
    {
        Press(Descendants<Button>(Named<DependencyObject>("PresetGrid")).Single(b => NameOf(b) == $"Edit {genre}"));
        await Until(() => Named<FrameworkElement>("EditorPanel").IsVisible);
        await Settle(200);
        change(Descendants<Slider>(Named<DependencyObject>("SliderGrid")).ToList());
        await Settle(200);
        Press(Named<Button>("EditorSaveButton"));
        await Until(() => !Named<FrameworkElement>("EditorPanel").IsVisible);
        await Settle(300);
    }

    private static async Task<AssistantWindow> OpenAssistant(string request)
    {
        Press(Named<Button>("AssistantButton"));
        var dialog = await Dialog<AssistantWindow>();
        ((TextBox)dialog.FindName("Request")).Text = request;
        Press((Button)dialog.FindName("SuggestButton"));
        await Until(() => ((Button)dialog.FindName("UseButton")).IsEnabled, 30);
        return dialog;
    }

    // ---------- Helpers ----------

    private static T Named<T>(string name) => (T)_window.FindName(name);

    private static string NameOf(DependencyObject item) => System.Windows.Automation.AutomationProperties.GetName(item);

    /// <summary>Like a click: a disabled button can't be pressed.</summary>
    private static void Press(Button button) =>
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static void Toggle(ToggleButton button) =>
        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(button).GetPattern(PatternInterface.Toggle)).Toggle();

    private static async Task<T> Dialog<T>() where T : Window
    {
        T? found = null;
        await Until(() => (found = Application.Current.Windows.OfType<T>().LastOrDefault(w => w.IsVisible)) != null);
        await Settle(600);
        return found!;
    }

    private static async Task Until(Func<bool> ready, double seconds = 8)
    {
        for (var end = DateTime.UtcNow.AddSeconds(seconds); !ready(); await Task.Delay(50))
            if (DateTime.UtcNow > end) throw new TimeoutException("Nothing happened.");
    }

    private static async Task Settle(int ms = 900)
    {
        await Task.Delay(ms);
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
    }

    private static async Task Shoot(string name, Window? dialog = null)
    {
        (dialog ?? _window).Activate();
        await Settle();
        var windows = new List<nint> { new WindowInteropHelper(_window).Handle };
        if (dialog != null) windows.Add(new WindowInteropHelper(dialog).Handle);
        Shot(name, [.. windows]);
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
}
