using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Listening;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>What the window asked its host to do, in order.</summary>
internal abstract record HostCall;
internal sealed record Audition(EqPreset Preset) : HostCall;
internal sealed record Preview(SoundProfile Profile, double Intensity, bool After, TimeSpan At) : HostCall;
internal sealed record Save(SoundProfile Profile, double Intensity) : HostCall;

/// <summary>
/// A real <see cref="SoundDnaWindow"/> shown with ShowDialog, with a fake host behind it. Tests press its controls and
/// look at what it shows and what it asks the host. Use only on the UI thread.
/// </summary>
internal sealed class TestDialog
{
    public const string Speakers = "Speakers (Realtek(R) Audio)";

    /// <summary>Several times the 100 ms a slider preview may wait, so one left behind would show up.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int? _callsWhenClosed;
    private int _running; // Callbacks that haven't returned yet.

    private TestDialog(string outputName, bool remote)
    {
        if (remote) (Song, Elsewhere) = (null, true);
        Window = new SoundDnaWindow(outputName,
            (preset, _) => Record(new Audition(preset), OnAudition),
            (profile, intensity, after) => Record(new Preview(profile, intensity, after, _clock.Elapsed), OnCompare),
            (profile, intensity) => Record(new Save(profile, intensity), OnSave),
            sample => new ComparisonPlayer(!sample, () => sample ? null : Song?.Title, _ => new Passage(), on => Active = on)
                { ClockForTesting = () => _time, SampleChosen = sample, Elsewhere = () => !sample && Elsewhere },
            () => Song, () => Elsewhere);
        Window.Closed += (_, _) => _callsWhenClosed = Calls.Count;
    }

    /// <summary>Four seconds that a player can always start again.</summary>
    private sealed class Passage : IPassage
    {
        public TimeSpan Delay => TimeSpan.FromMilliseconds(200);
        public bool Restart() => true;
        public void Next() { }
        public void Dispose() { }
    }

    public SoundDnaWindow Window { get; }

    /// <summary>What plays. After changing it, call the window's OnMusicChanged.</summary>
    public (string Title, string Artist)? Song { get; set; } = ("Low Tide", "Marlow Kane");

    /// <summary>The music plays on another device. Then there's no <see cref="Song"/>.</summary>
    public bool Elsewhere { get; set; }

    /// <summary>A comparison is playing.</summary>
    public bool Active { get; private set; }

    /// <summary>The side that plays: A (true), B (false) or none.</summary>
    public bool? Playing => Window.Player?.Playing;
    private TimeSpan _time;
    public bool IsOpen => _callsWhenClosed is null;
    public bool? Result { get; private set; }

    public List<HostCall> Calls { get; } = [];
    public List<EqPreset> Auditions => Calls.OfType<Audition>().Select(call => call.Preset).ToList();
    public List<Preview> Previews => Calls.OfType<Preview>().ToList();
    public List<Save> Saves => Calls.OfType<Save>().ToList();

    /// <summary>The host's answers. A test can also make the host close the window or stay busy here.</summary>
    public Func<bool> OnAudition { get; set; } = () => true;
    public Func<bool> OnCompare { get; set; } = () => true;
    public Func<bool> OnSave { get; set; } = () => true;

    private bool Record(HostCall call, Func<bool> answer)
    {
        Calls.Add(call);
        _running++;
        try { return answer(); }
        finally { _running--; }
    }

    /// <summary>
    /// Shows the window, runs the steps in it and closes it if they left it open. Always checks that the host gets no
    /// call after the window closed.
    /// </summary>
    public static async Task<TestDialog> Show(Func<TestDialog, Task> steps, string outputName = Speakers, bool remote = false)
    {
        var dialog = new TestDialog(outputName, remote);
        Task? running = null;
        dialog.Window.Loaded += (_, _) => running ??= dialog.Drive(steps);
        dialog.Result = dialog.Window.ShowDialog();
        Assert.NotNull(running);
        await running;
        await Task.Delay(Quiet);
        await Idle();
        Assert.Equal(dialog._callsWhenClosed, dialog.Calls.Count);
        return dialog;
    }

    private async Task Drive(Func<TestDialog, Task> steps)
    {
        try
        {
            await Idle();
            await steps(this);
        }
        finally
        {
            if (IsOpen) Window.Close();
        }
    }

    // ---- Waiting ----

    /// <summary>Waits until the clicks, layout and drawing already queued are done.</summary>
    public static Task Idle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle).Task;

    /// <summary>
    /// Idle, and with no callback still running. A host that pumps messages lets the test's own steps go on inside its
    /// callback, so without this a test could end, and close the window, before the callback returned.
    /// </summary>
    private async Task Finished()
    {
        do await Idle();
        while (_running > 0);
    }

    /// <summary>The same as <see cref="Idle"/> from inside a host callback, like a host that shows a message while it works.</summary>
    public static void PumpInCallback()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Pumps past the 100 ms a slider preview waits, so its turn comes while the host is still busy.</summary>
    public static void PumpPastAWaitingPreview()
    {
        for (var busy = Stopwatch.StartNew(); busy.ElapsedMilliseconds < 250; Thread.Sleep(5)) PumpInCallback();
    }

    public static async Task Until(Func<bool> condition, string what)
    {
        for (var waited = Stopwatch.StartNew(); !condition(); await Task.Delay(10))
            Assert.True(waited.Elapsed < WaitLimit, $"Waited too long for: {what}");
    }

    /// <summary>Long enough for a waiting slider preview to run, and for one too many to show up.</summary>
    public static async Task Settle()
    {
        await Task.Delay(Quiet);
        await Idle();
    }

    // ---- What the window shows ----

    /// <summary>A control by its name, or by what it means in the comparison of the step on screen.</summary>
    public T Find<T>(string name) where T : FrameworkElement
    {
        var sides = Window.Comparing is null ? Window.Sides : Window.ResultSides;
        return Assert.IsAssignableFrom<T>(name switch
        {
            "ListenA" or "BeforeButton" => sides.SideA,
            "ListenB" or "AfterButton" => sides.SideB,
            "VoteA" => sides.BetterA,
            "VoteB" => sides.BetterB,
            "VoteNone" => sides.Same,
            _ => Window.FindName(name) ?? sides.FindName(name),
        });
    }

    public string Text(string name) => Find<TextBlock>(name).Text;
    public bool Shows(string name) => Find<FrameworkElement>(name).IsVisible;
    public bool CanPress(string name) => Find<Button>(name) is { IsVisible: true, IsEnabled: true };
    public bool CanVote => CanPress("VoteA") || CanPress("VoteB") || CanPress("VoteNone");

    /// <summary>The message as the user sees it: empty when the error panel is hidden.</summary>
    public string Error => Shows("ErrorPanel") ? Text("ErrorText") : "";
    /// <summary>What it says under the two sounds.</summary>
    public string Tip => Text("Tip");
    public Slider Slider => Find<Slider>("Intensity");

    // ---- What the user does ----

    /// <summary>Queues a click without running it, so several can pile up like a double click does.</summary>
    public void Queue(string name)
    {
        Assert.True(CanPress(name), $"{name} can't be pressed now.");
        Invoke(Find<Button>(name));
    }

    public async Task Click(string name)
    {
        Queue(name);
        await Finished();
    }

    public static void Invoke(UIElement button) =>
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(button).GetPattern(PatternInterface.Invoke)).Invoke();

    /// <summary>Time goes by for the comparison only.</summary>
    public async Task Wait(double seconds)
    {
        _time += TimeSpan.FromSeconds(seconds);
        Window.Player!.Tick();
        await Finished();
    }

    /// <summary>Listens to a version for long enough to answer, pressing it if it isn't playing already.</summary>
    public async Task Hear(string version)
    {
        if (Playing != (version == "A")) await Click("Listen" + version);
        if (IsOpen) await Wait(2.3);
    }

    /// <summary>Starts the test and answers every round.</summary>
    public async Task GoToResult(Func<EqPreset, EqPreset, string>? vote = null)
    {
        await Click("StartButton");
        await Rounds(PreferenceSession.TotalRounds, vote);
        Assert.True(Shows("ResultStep"));
        // The next slider change shouldn't have to wait for the preview that opened the result.
        await Settle();
    }

    public async Task Rounds(int count, Func<EqPreset, EqPreset, string>? vote = null)
    {
        for (var i = 0; i < count && IsOpen && !Shows("ResultStep"); i++)
        {
            await Hear("A");
            var a = Auditions[^1];
            await Hear("B");
            await Click((vote ?? Voters.Warm)(a, Auditions[^1]));
        }
    }

    /// <summary>Drags the slider's thumb to each value in turn, without letting anything else run in between.</summary>
    public void Drag(params int[] percents)
    {
        var track = Assert.IsType<Track>(Slider.Template.FindName("PART_Track", Slider));
        track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0));
        foreach (var percent in percents)
        {
            var pixels = (percent - Slider.Value) / track.ValueFromDistance(1, 0);
            track.Thumb.RaiseEvent(new DragDeltaEventArgs(pixels, 0));
            Assert.Equal(percent, Slider.Value);
        }
        track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false));
    }

    /// <summary>Presses and releases a key through WPF's own input processing, at whatever has the keyboard focus.</summary>
    public async Task Press(Key key)
    {
        KeyDown(key);
        KeyUp(key);
        await Finished();
    }

    /// <summary>A second one without <see cref="KeyUp"/> counts as the key being held.</summary>
    public void KeyDown(Key key) => Send(key, Keyboard.PreviewKeyDownEvent);
    public void KeyUp(Key key) => Send(key, Keyboard.PreviewKeyUpEvent);

    private void Send(Key key, RoutedEvent what) => Send(Window, key, what);

    public static void Send(Window window, Key key, RoutedEvent what)
    {
        if (PresentationSource.FromVisual(window) is not { } source) return; // The key press closed the window.
        Assert.True(window.IsKeyboardFocusWithin, "The window doesn't have the keyboard focus.");
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = what });
    }

    /// <summary>Leaves the window the way <paramref name="how"/> says, without waiting for it.</summary>
    public void Leave(Exit how)
    {
        switch (how)
        {
            case Exit.CancelButton:
                Queue("CancelButton");
                break;
            case Exit.Esc:
                KeyDown(Key.Escape);
                KeyUp(Key.Escape);
                break;
            case Exit.X:
                Invoke(Descendants(Window).OfType<TitleBarButton>().Single(button => button.ButtonType == TitleBarButtonType.Close));
                break;
            case Exit.SystemClose:
                const int sysCommand = 0x112, close = 0xF060;
                Assert.True(PostMessage(new WindowInteropHelper(Window).Handle, sysCommand, close, 0));
                break;
        }
    }

    public static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }

    [DllImport("user32", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
}

public enum Exit
{
    /// <summary>The Cancel button, which says Discard on the result.</summary>
    CancelButton,
    Esc,
    /// <summary>The X of the title bar.</summary>
    X,
    /// <summary>What Alt+F4 and the system menu send.</summary>
    SystemClose,
}

/// <summary>Consistent listeners: each returns the button to press after hearing A and B.</summary>
internal static class Voters
{
    public static string Warm(EqPreset a, EqPreset b) => Warmth(a).CompareTo(Warmth(b)) switch
    {
        > 0 => "VoteA",
        < 0 => "VoteB",
        _ => "VoteNone",
    };

    public static string Bright(EqPreset a, EqPreset b) => Warm(b, a);

    public static string NoDifference(EqPreset a, EqPreset b) => "VoteNone";

    /// <summary>How much more bass than treble.</summary>
    private static double Warmth(EqPreset preset) => Math.Round(preset.Gains[0] - preset.Gains[^1], 6);
}
