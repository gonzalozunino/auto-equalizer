using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Listening;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace AutoEqualizer.SoundDna;

/// <summary>
/// The listening test that makes a <see cref="SoundProfile"/> for one output: explains it, asks the rounds of a
/// <see cref="PreferenceSession"/>, then lets the user compare the result and save or discard it.
/// </summary>
/// <remarks>
/// Only the UI. The host shows it with ShowDialog, plays and saves through the callbacks, and puts the sound back when it
/// closes, however it closes. DialogResult is true only after a successful save. A <see cref="ComparisonPlayer"/> repeats the
/// same four seconds on both sides. The votes of the rounds only make the profile; the one on the result isn't kept.
/// </remarks>
public partial class SoundDnaWindow
{
    private static readonly QuickWords Words = new("Original", "My Sound",
        "You picked the original. Lower the intensity, or discard it.", "You picked My Sound.");
    private static Brush Done => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Accent);
    private static Brush Now => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Secondary);
    private static Brush Ahead => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.TrackBg);

    private readonly string _output;
    private readonly Func<EqPreset, EqPreset, bool> _audition;
    private readonly Func<SoundProfile, double, bool, bool> _compare;
    private readonly Func<SoundProfile, double, bool> _save;
    private readonly Func<bool, ComparisonPlayer> _open;
    private readonly Func<bool> _elsewhere;
    private readonly Func<(string Title, string Artist)?> _song;
    private readonly PreviewThrottle _preview;

    private bool? _wantsSample; // Null until the user chooses.
    private ComparisonPlayer? _player;
    private PreferenceSession? _session;
    private SoundProfile? _profile;
    private QuickCompare? _quick;
    /// <summary>The intensity My Sound last played at, if nothing failed since. Only that can be saved.</summary>
    private double? _readyToSave;
    private bool _syncing, _calling, _closed;

    /// <param name="outputName">The speakers or headphones being calibrated, as shown to the user.</param>
    /// <param name="audition">Plays one version of a round, the first, as loud as the other. False if it couldn't.</param>
    /// <param name="compare">Plays the result: profile, intensity from 0 to 1, and true for My Sound or false for Original.</param>
    /// <param name="save">Keeps the profile with its intensity from 0 to 1. False if it couldn't.</param>
    /// <param name="player">What repeats the same passage, of the app's own sample (true) or of the playing song.</param>
    /// <param name="song">The playing song, or null if none plays. The host calls <see cref="OnMusicChanged"/> when it changes.</param>
    /// <param name="elsewhere">Whether the song is playing on another output, including on the first draw.</param>
    public SoundDnaWindow(string outputName,
        Func<EqPreset, EqPreset, bool> audition,
        Func<SoundProfile, double, bool, bool> compare,
        Func<SoundProfile, double, bool> save,
        Func<bool, ComparisonPlayer> player,
        Func<(string Title, string Artist)?> song,
        Func<bool> elsewhere)
    {
        _elsewhere = elsewhere;
        (_output, _audition, _compare, _save, _open, _song) = (outputName, audition, compare, save, player, song);
        Themes.ThemeManager.EnsureResources();
        InitializeComponent();
        _preview = new PreviewThrottle(PlayIntensity);

        // A small screen at 150% has less room than the usual size.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);

        IntroOutput.Text = outputName;
        IntroRounds.Text = $"It takes 6 to {PreferenceSession.TotalRounds} short rounds, fewer when your answers are clear. Nothing changes until you save.";
        Sides.Loudness.Visibility = Visibility.Visible;
        Sides.Voting = true;
        Sides.Hint = () => _player!.CanAnswer ? "If you can’t tell, say so. It helps too." : "Listen to each one for at least two seconds to answer.";
        Sides.Voted += Vote;
        ShowSources();
        Loaded += (_, _) => StartButton.Focus();
    }

    internal ComparisonPlayer? Player => _player;
    internal QuickCompare? Comparing => _quick;

    private double Intensity01 => Intensity.Value / 100;

    /// <summary>Another song plays, or the music stopped or went on.</summary>
    public void OnMusicChanged()
    {
        if (_closed) return;
        if (_session is null) ShowSources();
        else if (_quick is not null) _quick.MusicChanged();
        else
        {
            ShowSubject();
            _player!.MusicChanged();
        }
    }

    // ---------- Before starting ----------

    private void ShowSources()
    {
        var song = _song();
        SongTitle.Text = song is { } playing ? $"Your song: {playing.Title}" : "Your song";
        SongText.Text = song is null && _elsewhere() ? "Your music is playing on another device. Play it on this PC to compare with it."
            : song is null ? "Nothing is playing. Play a song you know to compare with it."
            : "Repeats four seconds of it on both sides, and goes on to the next four in each round.";
        UseSong.IsEnabled = song is not null;
        _syncing = true;
        (song is null || _wantsSample == true ? UseSample : UseSong).IsChecked = true;
        _syncing = false;
    }

    private void OnSource(object sender, RoutedEventArgs e)
    {
        if (!_syncing) _wantsSample = sender == UseSample;
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        if (_session is not null) return;
        _session = new PreferenceSession(Random.Shared.Next());
        _player = _open(UseSample.IsChecked == true);
        Sides.Use(_player);
        IntroStep.Visibility = StartButton.Visibility = Visibility.Collapsed;
        RoundStep.Visibility = Visibility.Visible;
        UpdateLayout(); // Until then the comparison can't take the focus.
        ShowSubject();
        StartRound(_session);
    }

    // ---------- The rounds ----------

    private void ShowSubject()
    {
        if (_player!.SampleChosen) RoundOutput.Text = $"Built-in sample · {_output}";
        else if (_song() is { } song) RoundOutput.Text = $"{song.Title} · {song.Artist} · {_output}";
        RoundOutput.ToolTip = RoundOutput.Text; // One line only, so a long name may be cut there.
    }

    private void StartRound(PreferenceSession session)
    {
        var pair = session.NextPair();
        RoundHeading.Text = $"Round {session.CompletedRounds + 1} · Up to {session.MaximumRounds}";
        RoundTip.Text = session.ListeningTip;
        Steps.Children.Clear();
        for (var i = 0; i < session.MaximumRounds; i++)
            Steps.Children.Add(new Border
            {
                Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(i == 0 ? 0 : 2.5, 0, i == session.MaximumRounds - 1 ? 0 : 2.5, 0),
                Background = i < session.CompletedRounds ? Done : i == session.CompletedRounds ? Now : Ahead,
            });
        Scroller.ScrollToTop();
        Sides.SideA.Focus();
        Announce(RoundHeading);
        _player!.Start(a => Call(() => a ? _audition(pair.A, pair.B) : _audition(pair.B, pair.A)) == true);
        _player.Listen(true);
    }

    private void Vote(bool? a)
    {
        if (_calling || _session is not { IsComplete: false } session) return;
        session.Vote(a switch { true => PreferenceVote.A, false => PreferenceVote.B, _ => PreferenceVote.NoDifference });
        if (session.IsComplete) ShowResult(session.Finish());
        else StartRound(session);
    }

    // ---------- The result ----------

    private void ShowResult(SoundProfile profile)
    {
        _profile = profile;
        RoundStep.Visibility = Visibility.Collapsed;
        ResultStep.Visibility = SaveButton.Visibility = SaveNote.Visibility = Visibility.Visible;
        CancelButton.Content = "Discard";

        var subtle = profile.OffsetsDb.Max(Math.Abs) < 0.3;
        ResultHeading.Text = subtle ? "No clear preference found" : "Your sound profile";
        ResultText.Text = profile.IsNeutral
            ? "Your answers didn’t lean toward any tone, so this profile changes nothing. Original and My Sound are the same at any intensity."
            : subtle ? "Your choices led to very small changes. Discard to keep your previous settings, or save this subtle profile."
            : $"What your answers added or took away on {_output}.";
        Curve.Offsets = profile.OffsetsDb;
        ShowIntensity();

        Scroller.ScrollToTop();
        ResultHeading.Focus();
        _quick = new QuickCompare(ResultSides, _player!, PlayResult, () => PlayResult(change: false), Words);
        _quick.Changed += () => SaveButton.Appearance = _quick.Favors ? ControlAppearance.Primary : ControlAppearance.Secondary;
        _quick.Begin(); // The last round is still playing: switch to what the screen shows.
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

    private void PlayIntensity()
    {
        if (_closed) return;
        if (_calling) _preview.RunLater(); // The host is still busy with another call; don't lose the latest value.
        else _quick?.Adjust();
    }

    private bool PlayResult(bool change)
    {
        if (_profile is not { } profile) return false;
        var intensity = Intensity01;
        if (Call(() => _compare(profile, intensity, change)) is not { } played) return false;
        // Any failure takes the permission back, even one of the original: the sound may no longer be under control.
        if (!played) _readyToSave = null;
        else if (change) _readyToSave = intensity;
        return played;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_profile is not { } profile || _calling) return;
        var intensity = Intensity01;
        var stale = _preview.Cancel();
        if (_readyToSave != intensity)
        {
            // Only save what could be played: this also covers a slider value that was still waiting.
            stale = true;
            PlayResult(change: true);
            if (_closed) return;
            if (_readyToSave != intensity)
            {
                _quick!.Refresh(); // Back to the side on screen.
                ShowSaveError("Your profile wasn’t saved, because My Sound couldn’t be played. Press Save to try again.");
                return;
            }
        }
        if (Call(() => _save(profile, intensity)) is not { } saved) return;
        if (saved)
        {
            DialogResult = true; // Also closes the window.
            return;
        }
        if (stale) _quick!.Refresh();
        ShowSaveError("Couldn’t save your profile. It’s still here: press Save to try again.");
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
        _preview.Cancel();
        _player?.Dispose();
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

    /// <summary>Stays whatever plays meanwhile: the profile is still unsaved.</summary>
    private void ShowSaveError(string message)
    {
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
        Announce(ErrorText);
    }

    /// <summary>Tells screen readers that a live text changed; WPF doesn't do it by itself.</summary>
    private static void Announce(TextBlock text) =>
        UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
}
