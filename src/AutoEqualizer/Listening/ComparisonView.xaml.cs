using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.Listening;

/// <summary>
/// What a comparison looks like: the two sounds, how far the four seconds got, the options and the votes. It draws a
/// <see cref="ComparisonPlayer"/>, and whoever uses it decides what the sounds are called and what a vote means.
/// </summary>
public partial class ComparisonView
{
    private ComparisonPlayer? _player;
    private bool _syncing;

    public ComparisonView() => InitializeComponent();

    /// <summary>The user answered: A (true), B (false) or that they sound alike (null).</summary>
    public event Action<bool?>? Voted;

    /// <summary>The user turned Blind mode on or off.</summary>
    public event Action<bool>? BlindChanged;

    public event Action? Again;

    /// <summary>The name of each sound, so nothing is hidden and there's nothing to vote.</summary>
    internal (string A, string B)? Names { get; set; }

    /// <summary>There's a round to answer.</summary>
    internal bool Voting { get; set; }

    /// <summary>The user already answered, so both were heard.</summary>
    internal bool Known { get; set; }

    /// <summary>What to say under it, or empty.</summary>
    internal Func<string> Hint { get; set; } = () => "";

    /// <summary>For a window about the test alone: bigger, always blind, and with the votes before the options.</summary>
    public bool Large
    {
        set
        {
            if (!value) return;
            SideA.Height = SideB.Height = 146;
            NameA.FontSize = NameB.FontSize = 46;
            WordA.FontSize = WordB.FontSize = 14;
            Playback.Margin = new Thickness(0, 14, 0, 0);
            Votes.Margin = new Thickness(-5, 18, -5, 0);
            Tip.Margin = new Thickness(0, 12, 0, 0);
            Options.Margin = new Thickness(0, 16, 0, 0);
            BlindToggle.Visibility = Loudness.Visibility = Visibility.Collapsed;
            Grid.SetRow(Options, 5);
            ((Grid)Content).RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // Tab goes in the order they are seen.
            KeyboardNavigation.SetTabNavigation((Grid)Content, KeyboardNavigationMode.Local);
            foreach (var (control, order) in new Control[] { SideA, SideB, BetterA, Same, BetterB, SampleToggle, AutoToggle }.Select((c, i) => (c, i)))
                control.TabIndex = order;
        }
    }

    internal void Use(ComparisonPlayer player)
    {
        if (_player is not null) _player.Changed -= Draw;
        _player = player;
        player.Changed += Draw;
        Draw();
    }

    internal void Draw()
    {
        if (_player is not { } player) return;
        SideA.IsEnabled = SideB.IsEnabled = AutoToggle.IsEnabled = !player.Paused;
        SampleToggle.IsEnabled = !player.Paused && player.CanChooseSample;
        SetText(NameA, Names?.A ?? "A");
        SetText(NameB, Names?.B ?? "B");
        ShowSide(SideA, NameA, WordA, true);
        ShowSide(SideB, NameB, WordB, false);
        Bar.ScaleX = player.Progress;
        SetText(Time, $"0:{Math.Floor(player.Progress * ComparisonPlayer.Length.TotalSeconds):00} / 0:{ComparisonPlayer.Length.TotalSeconds:00}");
        _syncing = true;
        AutoToggle.IsChecked = player.Auto;
        SampleToggle.IsChecked = player.SameSample || player.Playing is null && player.WillRepeat;
        _syncing = false;
        Votes.Visibility = Voting ? Visibility.Visible : Visibility.Collapsed;
        BetterA.IsEnabled = Same.IsEnabled = BetterB.IsEnabled = player.CanAnswer;
        Say(Tip, player.Failed ? "Couldn’t play it. Check the output in Settings."
            : player.Paused && player.IsElsewhere ? "The music is playing on another device. Play it on this PC to compare."
            : player.Paused ? "The music is paused. Play it to listen." : Hint());
        Tip.Visibility = Tip.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>What the answer means, or null while there's none.</summary>
    internal void ShowResult(string? text)
    {
        Result.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        Say(ResultText, text ?? "");
    }

    internal void ShowBlind(bool on)
    {
        _syncing = true;
        BlindToggle.IsChecked = on;
        _syncing = false;
    }

    private void ShowSide(Button button, TextBlock name, TextBlock word, bool a)
    {
        var playing = _player!.Playing == a;
        button.Tag = playing ? "On" : null;
        SetText(word, playing ? "Playing" : Known || _player.Heard(a) > TimeSpan.Zero ? "Listen again" : "Listen");
        var title = $"Listen to {name.Text}";
        if (AutomationProperties.GetName(button) != title) AutomationProperties.SetName(button, title);
        AutomationProperties.SetItemStatus(button, playing ? "Playing" : "");
    }

    /// <summary>The same text again would be read out again.</summary>
    private static void SetText(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }

    /// <summary>Also tells screen readers; WPF doesn't do it by itself.</summary>
    private static void Say(TextBlock block, string text)
    {
        if (block.Text == text) return;
        block.Text = text;
        if (text.Length > 0) UIElementAutomationPeer.CreatePeerForElement(block)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OnA(object sender, RoutedEventArgs e) => _player!.Listen(true);
    private void OnB(object sender, RoutedEventArgs e) => _player!.Listen(false);

    private void OnAuto(object sender, RoutedEventArgs e)
    {
        if (!_syncing) _player!.SetAuto(AutoToggle.IsChecked == true);
    }

    private void OnSample(object sender, RoutedEventArgs e)
    {
        if (!_syncing) _player!.SetSameSample(SampleToggle.IsChecked == true);
    }

    private void OnBlind(object sender, RoutedEventArgs e)
    {
        if (!_syncing) BlindChanged?.Invoke(BlindToggle.IsChecked == true);
    }

    private void OnBetterA(object sender, RoutedEventArgs e) => Vote(true);
    private void OnBetterB(object sender, RoutedEventArgs e) => Vote(false);
    private void OnSame(object sender, RoutedEventArgs e) => Vote(null);
    private void OnAgain(object sender, RoutedEventArgs e) => Again?.Invoke();

    private void Vote(bool? a)
    {
        if (_player!.CanAnswer) Voted?.Invoke(a);
    }
}
