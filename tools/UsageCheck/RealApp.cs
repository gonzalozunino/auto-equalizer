using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using AutoEqualizer.Core;
using Windows.Media;
using Windows.Media.Playback;
using static UsageCheck.Report;

namespace UsageCheck;

/// <summary>Uses the published exe from the outside, as a person would, through UI Automation.</summary>
static class RealApp
{
    private static Process _app = null!;

    public static void Run(string exe)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoEqualizer");
        var player = Try("Announce a song to Windows", () => Announce("Back In Black", "AC/DC"));

        var main = Start(exe);
        Check("The published app opens", main != null);
        if (main == null) return;
        Thread.Sleep(2000);
        if (Wait(() => ApoText().Contains("Preset: Rock"), 25)) Check("Auto finds the genre of a playing song (AC/DC = Rock)", true);
        else Check("Auto finds the genre of a playing song (AC/DC = Rock)", false, ApoText().Split('\n')[0]);
        Shoot("01-app-auto", main);
        if (player != null)
        {
            Try("Change the song", () => { Update(player, "So What", "Miles Davis"); return ""; });
            Check("Changing the song changes the EQ (Miles Davis = Jazz)", Wait(() => ApoText().Contains("Preset: Jazz"), 25), ApoText().Split('\n')[0]);
            Shoot("02-app-next-song", main);
        }

        Press(main, name: "Metal");
        var metal = DefaultPresets.For(Genre.Metal).Gains;
        Check("Picking Metal writes its gains for Equalizer APO", Wait(() => Close(ApoGains(), metal)), Text(ApoGains()));

        // Assistant, with the language model inside the single exe.
        Press(main, id: "AssistantButton");
        var assistant = WaitFor(() => Top("Sound Assistant"));
        Check("Sound Assistant opens", assistant != null);
        if (assistant != null)
        {
            string Ask(string text)
            {
                ((ValuePattern)Find(assistant, id: "Request")!.GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);
                Press(assistant, id: "SuggestButton");
                Wait(() => !Summary().StartsWith("Checking") && !Summary().StartsWith("Press Suggest"), 30);
                return Summary();
            }
            string Summary() => Find(assistant, id: "Summary")!.Current.Name;
            foreach (var (text, expected) in new[]
                     {
                         ("the low end needs to be louder", "More bass"), ("i can hardly hear the singer", "Clearer vocals"),
                         ("too forward vocals", "Softer vocals"), ("i cant hear the bass", "More bass"), ("my ears hurt from the cymbals", "Softer highs"),
                     })
                Check($"Assistant: \"{text}\" = {expected}", Ask(text) == expected, Summary());
            foreach (var text in new[] { "cut the warmth", "the bass hasnt been too loud", "make it wider" })
                Check($"Assistant declines \"{text}\"", Ask(text).StartsWith("I couldn"), Summary());
            Shoot("03-app-assistant-declines", assistant);
            Check("Assistant: two changes together", Ask("more bassy cleaner vocals") == "More bass  ·  Clearer vocals", Summary());
            Press(assistant, id: "After");
            Check("After plays the suggestion", Wait(() => ApoGains()[0] > metal[0]), Text(ApoGains()));
            Shoot("04-app-assistant", assistant);
            Press(assistant, id: "Before");
            Check("Before plays the original", Wait(() => Close(ApoGains(), metal)), Text(ApoGains()));
            Press(assistant, id: "After");
            Thread.Sleep(400);
            Press(assistant, name: "Cancel");
            Check("Cancelling the assistant puts the original back", Wait(() => Close(ApoGains(), metal)), Text(ApoGains()));
        }

        Press(main, name: "Edit Metal");
        Thread.Sleep(500);
        var slider = Find(main, name: "62 Hz band");
        Check("The genre editor opens", slider != null);
        if (slider != null)
        {
            ((RangeValuePattern)slider.GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(metal[1] + 2);
            Check("Moving a band is heard live", Wait(() => Math.Abs(ApoGains()[1] - metal[1] - 2) < .11), Text(ApoGains()));
            Shoot("05-app-editor", main);
            Press(main, id: "EditorSaveButton");
            Check("The edit is saved", Wait(() => File.Exists(Path.Combine(data, "genre-presets.json"))));
        }

        Press(main, id: "SettingsButton");
        Thread.Sleep(4500); // The output check retries for about three seconds.
        Shoot("06-app-settings", main);
        Info("Output on this machine: " + string.Join(" | ", main.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
            .Cast<AutomationElement>().Select(e => e.Current.Name).Where(n => n.Contains("output", StringComparison.OrdinalIgnoreCase)).Take(4)));
        Press(main, name: "Done");

        Press(main, id: "OverlayModeButton");
        Thread.Sleep(1500);
        var overlay = Windows().FirstOrDefault();
        Check("Overlay mode shows the small panel", overlay != null && overlay.Current.BoundingRectangle.Width < 700);
        if (overlay != null) Shoot("07-app-overlay", overlay);

        SignOut();
        Check("The app closes by itself when Windows signs out", _app.WaitForExit(15000), _app.HasExited ? $"exit code {_app.ExitCode}" : "still running");
        if (!_app.HasExited) _app.Kill();

        // Next session, in overlay mode as it was left: back to the full window by editing the setting.
        var settings = Path.Combine(data, "settings.json");
        Check("Settings survive the sign-out", File.ReadAllText(settings).Contains("\"ManualGenre\": \"Metal\""));
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("\"OverlayVisible\": true", "\"OverlayVisible\": false"));
        main = Start(exe);
        Check("After signing in again, the pick and its edit are still in use", main != null && Wait(() => Math.Abs(ApoGains()[1] - metal[1] - 2) < .11), Text(ApoGains()));
        if (main != null)
        {
            Thread.Sleep(1500);
            Shoot("08-app-next-session", main);
            ((WindowPattern)main.GetCurrentPattern(WindowPattern.Pattern)).Close();
            Thread.Sleep(1500);
            Check("Closing the window keeps the app in the tray", !_app.HasExited && !Windows().Any());
        }
        if (!_app.HasExited) _app.Kill();
    }

    private static AutomationElement? Start(string exe)
    {
        _app = Process.Start(exe);
        return WaitFor(() => Top("AutoEqualizer"), 60);
    }

    // ---------- A player as Windows sees it: title, artist and "playing". No sound. ----------

    private static MediaPlayer Announce(string title, string artist)
    {
        var player = new MediaPlayer();
        player.CommandManager.IsEnabled = false;
        var controls = player.SystemMediaTransportControls;
        controls.IsEnabled = controls.IsPlayEnabled = controls.IsPauseEnabled = true;
        Update(player, title, artist);
        return player;
    }

    private static void Update(MediaPlayer player, string title, string artist)
    {
        var controls = player.SystemMediaTransportControls;
        var display = controls.DisplayUpdater;
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = title;
        display.MusicProperties.Artist = artist;
        display.Update();
        controls.PlaybackStatus = MediaPlaybackStatus.Playing;
    }

    // ---------- Helpers ----------

    private static T? Try<T>(string what, Func<T> act) where T : class
    {
        try { return act(); }
        catch (Exception e)
        {
            Info($"{what}: {e.GetType().Name} {e.Message}");
            return null;
        }
    }

    private static IEnumerable<AutomationElement> Windows() => AutomationElement.RootElement
        .FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, _app.Id)).Cast<AutomationElement>()
        .Where(w => !w.Current.IsOffscreen && w.Current.BoundingRectangle.Width > 50);

    // A dialog with an owner can be listed under its owner.
    private static AutomationElement? Top(string title) => Windows()
        .SelectMany(w => new[] { w }.Concat(w.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)).Cast<AutomationElement>()))
        .FirstOrDefault(w => w.Current.Name == title);

    private static AutomationElement? Find(AutomationElement root, string? id = null, string? name = null) => root.FindFirst(TreeScope.Descendants,
        id != null ? new PropertyCondition(AutomationElement.AutomationIdProperty, id) : new PropertyCondition(AutomationElement.NameProperty, name));

    private static void Press(AutomationElement root, string? id = null, string? name = null)
    {
        Condition match = id != null ? new PropertyCondition(AutomationElement.AutomationIdProperty, id) : new PropertyCondition(AutomationElement.NameProperty, name);
        var button = root.FindFirst(TreeScope.Descendants, new AndCondition(match, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)));
        if (button == null) { Check($"Button \"{id ?? name}\" is there", false); return; }
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(250);
    }

    private static bool Wait(Func<bool> ready, double seconds = 6)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; Thread.Sleep(100))
            try { if (ready()) return true; }
            catch (Exception e) when (e is IOException or ElementNotAvailableException or InvalidOperationException) { }
        return false;
    }

    private static AutomationElement? WaitFor(Func<AutomationElement?> find, double seconds = 10)
    {
        AutomationElement? found = null;
        Wait(() => (found = find()) != null, seconds);
        return found;
    }

    private static void Shoot(string name, AutomationElement window)
    {
        SetCursorPos(0, 0);
        SetForegroundWindow(window.Current.NativeWindowHandle);
        Thread.Sleep(1200);
        Shot(name, window.Current.NativeWindowHandle);
    }

    /// <summary>The messages Windows sends to every window of the process when the user signs out.</summary>
    private static void SignOut()
    {
        var windows = new List<nint>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var id);
            if (id == _app.Id) windows.Add(window);
            return true;
        }, 0);
        nint logoff = unchecked((nint)0x80000000);
        foreach (var window in windows) SendMessageTimeout(window, 0x11 /* WM_QUERYENDSESSION */, 0, logoff, 2, 3000, out _);
        foreach (var window in windows) SendMessageTimeout(window, 0x16 /* WM_ENDSESSION */, 1, logoff, 2, 3000, out _);
    }

    private delegate bool EnumProc(nint window, nint state);
    [DllImport("user32")] private static extern bool EnumWindows(EnumProc each, nint state);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32", EntryPoint = "SendMessageTimeoutW")] private static extern nint SendMessageTimeout(nint window, uint message, nint w, nint l, uint flags, uint timeout, out nint result);
}
