using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.SoundDna;

/// <summary>
/// The listening test that makes a <see cref="SoundProfile"/> for one output: explains it, asks the rounds of a
/// <see cref="PreferenceSession"/>, then lets the user compare the result and save or discard it.
/// </summary>
/// <remarks>
/// Only the UI. The host shows it with ShowDialog, plays and saves through the three callbacks, and puts the sound back
/// when it closes, however it closes. DialogResult is true only after a successful save.
/// </remarks>
public partial class SoundDnaWindow
{
    private readonly Func<EqPreset, bool> _audition;
    private readonly Func<SoundProfile, double, bool, bool> _compare;
    private readonly Func<SoundProfile, double, bool> _save;
    private readonly PreviewThrottle _preview;

    private readonly Guid? _endpoint;
    private readonly Func<Func<EqPreset, double, bool>, bool>? _useReference;
    private ReferencePlayer? _player;
    private bool _restart;
    private int _listenId;
    private PreferenceSession? _session;
    private bool _heardA, _heardB;
    private SoundProfile? _profile;
    private bool _after = true;
    /// <summary>The intensity After last played at, if nothing failed since. Only that can be saved.</summary>
    private double? _readyToSave;
    private string? _playError, _saveError;
    private bool _calling, _closed;

    /// <param name="outputName">The speakers or headphones being calibrated, as shown to the user.</param>
    /// <param name="audition">Plays one version of a round. False if it couldn't.</param>
    /// <param name="compare">Plays the result: profile, intensity from 0 to 1, and true for After or false for Before.</param>
    /// <param name="save">Keeps the profile with its intensity from 0 to 1. False if it couldn't.</param>
    /// <param name="endpoint">The specific playback device for optional sample replay.</param>
    /// <param name="useReference">Routes both auditions and final comparisons to the sample renderer.</param>
    public SoundDnaWindow(string outputName,
        Func<EqPreset, bool> audition,
        Func<SoundProfile, double, bool, bool> compare,
        Func<SoundProfile, double, bool> save, Guid? endpoint = null,
        Func<Func<EqPreset, double, bool>, bool>? useReference = null)
    {
        _audition = audition;
        _compare = compare;
        _save = save;
        InitializeComponent();
        _endpoint = endpoint;
        _useReference = useReference;
        UseLoop.IsEnabled = endpoint.HasValue && useReference != null;
        _preview = new PreviewThrottle(PlayResult);

        // A small screen at 150% has less room than the usual size.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);

        IntroOutput.Text = outputName;
        foreach (var line in new[] { RoundOutput, ResultOutput })
        {
            line.Text = outputName;
            line.ToolTip = outputName; // One line only, so a long name may be cut there.
        }
        IntroRounds.Text = $"Expect 6 to {PreferenceSession.TotalRounds} short rounds. In each one, listen to A and B, then choose "
            + "the one you prefer, or No difference if you can't tell.";
        Progress.Maximum = PreferenceSession.TotalRounds;
        Loaded += (_, _) => StartButton.Focus();
    }

    private double Intensity01 => Intensity.Value / 100;

    private void OnStart(object sender, RoutedEventArgs e)
    {
        if (_session is not null) return;
        if (UseLoop.IsChecked == true && _endpoint is Guid id)
        {
            var player = new ReferencePlayer(id, () => Dispatcher.InvokeAsync(OnPlaybackFailed));
            if (Call(() => _useReference?.Invoke((preset, cut) =>
                    !_closed && player.Play(preset, cut, _profile == null || _restart)) == true) != true)
            {
                player.Dispose();
                if (!_closed) ShowPlayError("Couldn't prepare the sample. Check your audio output and try again.");
                return;
            }
            _player = player;
        }
        _session = new PreferenceSession(Random.Shared.Next());
        IntroStep.Visibility = StartButton.Visibility = Visibility.Collapsed;
        RoundStep.Visibility = Visibility.Visible;
        ShowRound(_session);
    }

    private void ShowRound(PreferenceSession session)
    {
        _heardA = _heardB = false;
        Progress.Maximum = session.MaximumRounds;
        RoundHeading.Text = $"Round {session.CompletedRounds + 1} · Up to {session.MaximumRounds}";
        Progress.Value = session.CompletedRounds;
        RoundTip.Text = $"{session.ContrastDb:0.#} dB contrast · {session.ListeningTip}" + (_player == null
            ? " Switch freely as your song plays." : " Each button restarts the same sample.");
        RoundStatus.Text = "Listen to A and B first, then choose.";
        ShowPlayError(null);
        MarkRound(playing: null);
        Scroller.ScrollToTop();
        ListenA.Focus();
        Announce(RoundHeading);
    }

    private void OnListenA(object sender, RoutedEventArgs e) => Listen(isA: true);

    private void OnListenB(object sender, RoutedEventArgs e) => Listen(isA: false);

    private void OnPlaybackFailed()
    {
        if (_closed) return;
        _player?.Dispose();
        _restart = true;
        _listenId++;
        _readyToSave = null;
        _heardA = _heardB = false;
        MarkRound(null);
        MarkResult(null);
        ShowPlayError("Sample playback stopped. Check your output and try again.");
    }

    private async void Listen(bool isA)
    {
        if (_session is not { IsComplete: false } session) return;
        var pair = session.NextPair();
        var request = ++_listenId;
        _player?.Pause();
        if (Call(() => _audition(isA ? pair.A : pair.B)) is not { } played) return;

        var name = isA ? "A" : "B";
        if (!played)
        {
            MarkRound(playing: null);
            RoundStatus.Text = _heardA && _heardB ? "Choose when you're ready." : "Listen to A and B first, then choose.";
            ShowPlayError($"Couldn't play version {name}. You're still in the same round: press Listen {name} to try again.");
            return;
        }
        if (_player != null)
        {
            RoundStatus.Text = $"Starting sample {name}…";
            await Task.Delay(750);
            if (_closed || request != _listenId) return;
        }
        if (isA) _heardA = true;
        else _heardB = true;
        ShowPlayError(null);
        MarkRound(playing: name);
        RoundStatus.Text = $"Playing version {name}. "
            + (_heardA && _heardB ? "Choose when you're ready." : $"Now listen to {(isA ? "B" : "A")}.");
        Announce(RoundStatus);
    }

    private void MarkRound(string? playing)
    {
        Mark(ListenA, StateA, "A", _heardA);
        Mark(ListenB, StateB, "B", _heardB);
        VoteA.IsEnabled = VoteNone.IsEnabled = VoteB.IsEnabled = _heardA && _heardB;

        void Mark(Button button, TextBlock state, string name, bool heard)
        {
            button.Tag = playing == name ? "On" : null;
            state.Text = playing == name ? "Playing now" : heard ? "Heard, play again" : "Not heard yet";
            AutomationProperties.SetName(button, $"Listen {name}, {state.Text}");
        }
    }

    private void OnVoteA(object sender, RoutedEventArgs e) => Vote(PreferenceVote.A);

    private void OnVoteB(object sender, RoutedEventArgs e) => Vote(PreferenceVote.B);

    private void OnVoteNone(object sender, RoutedEventArgs e) => Vote(PreferenceVote.NoDifference);

    private void Vote(PreferenceVote vote)
    {
        // Both flags go back to false for the next pair, so a second click can't vote it unheard.
        if (_calling || _session is not { IsComplete: false } session || !_heardA || !_heardB) return;
        _listenId++;
        _player?.Pause();
        session.Vote(vote);
        if (session.IsComplete) ShowResult(session.Finish());
        else ShowRound(session);
    }

    private void ShowResult(SoundProfile profile)
    {
        _profile = profile;
        RoundStep.Visibility = Visibility.Collapsed;
        ResultStep.Visibility = SaveButton.Visibility = Visibility.Visible;
        CancelButton.Content = "Discard";

        var subtle = profile.OffsetsDb.Max(Math.Abs) < 0.3;
        ResultHeading.Text = subtle ? "No clear preference found" : "Your sound profile";
        ResultText.Text = profile.IsNeutral
            ? "Your answers didn't lean toward any tone, so this profile changes nothing. Original and My Sound are the same at any intensity."
            : subtle ? "Your choices led to very small changes. Discard to keep your previous settings, or save this subtle profile."
            : "This is what your answers added or took away in each band. Compare it, and discard it if you don't prefer My Sound.";
        Curve.Offsets = profile.OffsetsDb;
        ShowIntensity();

        Scroller.ScrollToTop();
        ResultHeading.Focus();
        _restart = true;
        _preview.RunNow(); // The last round is still playing: switch to what the screen shows.
    }

    private void OnBefore(object sender, RoutedEventArgs e) => Compare(after: false);

    private void OnAfter(object sender, RoutedEventArgs e) => Compare(after: true);

    private void Compare(bool after)
    {
        if (_calling) return;
        _restart = true;
        _after = after;
        _preview.RunNow();
        Announce(ResultStatus);
    }

    private void OnIntensityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_profile is null) return;
        ShowIntensity();
        _preview.Request();
    }

    private void ShowIntensity()
    {
        IntensityText.Text = $"{Intensity.Value:0}%";
        Curve.Intensity = Intensity01;
    }

    private void PlayResult()
    {
        if (_profile is not { } profile || _closed) return;
        if (_calling)
        {
            _preview.RunLater(); // The host is still busy with another call; don't lose the latest value.
            return;
        }
        var (intensity, after) = (Intensity01, _after);
        if (_restart) _player?.Pause();
        if (Call(() => _compare(profile, intensity, after)) is not { } played) return;
        _restart = !played;

        // Any failure takes the permission back, even one of Before: the sound may no longer be under control.
        if (!played) _readyToSave = null;
        else if (after) _readyToSave = intensity;

        var name = after ? "My Sound" : "Original";
        MarkResult(played ? after : null);
        ShowPlayError(played ? null : $"Couldn't play {name}. Press {name} to try again.");
        if (played) ResultStatus.Text = after ? $"Playing My Sound, with your profile at {intensity * 100:0}%." : "Playing Original, without your profile.";
    }

    private void MarkResult(bool? playingAfter)
    {
        BeforeButton.Tag = playingAfter == false ? "On" : null;
        AfterButton.Tag = playingAfter == true ? "On" : null;
        if (playingAfter is null) ResultStatus.Text = "Press Original or My Sound to listen.";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_profile is not { } profile || _calling) return;
        var intensity = Intensity01;
        var waiting = _preview.Cancel();
        if (_readyToSave != intensity)
        {
            // Only save what could be played: this also covers a slider value that was still waiting.
            waiting = false;
            _after = true;
            _preview.RunNow();
            if (_closed) return;
            if (_readyToSave != intensity)
            {
                ShowSaveError("Your profile wasn't saved, because My Sound couldn't be played. Press Save to try again.");
                return;
            }
        }
        if (Call(() => _save(profile, intensity)) is not { } saved) return;
        if (saved)
        {
            DialogResult = true; // Also closes the window.
            return;
        }
        if (waiting) _preview.Request();
        ShowSaveError("Couldn't save your profile. It's still here: press Save to try again.");
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Holding Enter would press whatever gets the focus next.
        if (e is { Key: Key.Enter, IsRepeat: true }) e.Handled = true;
        base.OnPreviewKeyDown(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _player?.Dispose();
        _preview.Cancel();
        base.OnClosed(e);
    }

    /// <summary>
    /// Runs a host callback. Null means its answer no longer matters: another one was running, or the host closed the
    /// window meanwhile (the output changed).
    /// </summary>
    private bool? Call(Func<bool> callback)
    {
        if (_calling || _closed) return null;
        _calling = true;
        try
        {
            var succeeded = callback();
            return _closed ? null : succeeded;
        }
        finally
        {
            _calling = false;
        }
    }

    private void ShowPlayError(string? message)
    {
        _playError = message;
        ShowErrors(announce: message is not null);
    }

    /// <summary>Stays until the next save, whatever plays meanwhile: the profile is still unsaved.</summary>
    private void ShowSaveError(string message)
    {
        _saveError = message;
        ShowErrors(announce: true);
    }

    private void ShowErrors(bool announce)
    {
        var text = string.Join(Environment.NewLine, new[] { _playError, _saveError }.Where(error => error is not null));
        ErrorText.Text = text;
        ErrorPanel.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (announce) Announce(ErrorText);
    }

    /// <summary>Tells screen readers that a live text changed; WPF doesn't do it by itself.</summary>
    private static void Announce(TextBlock text) =>
        UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
}
