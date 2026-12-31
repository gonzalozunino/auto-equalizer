using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AutoEqualizer.Blind;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace AutoEqualizer.Headphones;

/// <summary>The user finds their headphones, hears the correction measured for them, and uses it on this output.</summary>
public partial class HeadphonesWindow
{
    /// <summary>Room around the window for its shadow.</summary>
    private const double Edge = 24;
    private const int MostResults = 40;
    private const string OpraPage = "https://github.com/opra-project/OPRA";

    private static Brush Soft => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Muted);
    private static Brush Quiet => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Muted);
    private static Brush Lilac => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Accent);

    private readonly AppState _state;
    private readonly AutoEqController _controller;
    private readonly HeadphoneModel? _match;
    private readonly PreviewThrottle _preview;
    private readonly DispatcherTimer _save;
    private readonly Guid? _output;
    private HeadphoneCorrection? _correction;
    private HeadphoneSetting _candidate = null!; // With the amount on the slider.
    private bool _after = true;
    private bool _closed;
    private bool _syncing;

    /// <param name="match">The model that the output's name says it is.</param>
    public HeadphonesWindow(AppState state, AutoEqController controller, HeadphoneModel? match)
    {
        (_state, _controller, _match, _output) = (state, controller, match, state.Output.EndpointId);
        _preview = new PreviewThrottle(Preview);
        Themes.ThemeManager.EnsureResources();
        InitializeComponent();
        _save = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => SaveAmount(), Dispatcher) { IsEnabled = false };
        MaxHeight = SystemParameters.WorkArea.Height + 2 * Edge;
        // The close button must not stick out of the round corner.
        Body.SizeChanged += (_, e) => Body.Clip = new RectangleGeometry(new Rect(e.NewSize), Frame.CornerRadius.TopLeft, Frame.CornerRadius.TopLeft);
        SizeChanged += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            if (Top + ActualHeight - Edge > area.Bottom) Top = Math.Max(area.Top, area.Bottom - ActualHeight + 2 * Edge) - Edge;
        };
        Loaded += (_, _) =>
        {
            if ((InUse?.Correction ?? _state.Headphones?.Correction ?? _match?.Correction()) is { } correction) Show(correction, _state.Headphones?.Amount ?? 1);
            else ShowSearch();
        };
    }

    /// <summary>The user wants to calibrate My Sound with the correction.</summary>
    public bool OpenMySound { get; private set; }

    /// <summary>What to open instead of asking the user. For tests.</summary>
    internal Func<string?>? PickFileForTesting { get; set; }

    private HeadphoneSetting? InUse => _state.Headphones is { Enabled: true } setting ? setting : null;
    private bool ShowsOneInUse => _correction is not null && InUse?.Correction.Id == _correction.Id;

    // ---------- The correction ----------

    private void Show(HeadphoneCorrection correction, double amount)
    {
        _correction = correction;
        _syncing = true;
        Amount.Value = Math.Round(amount * 100);
        _syncing = false;
        ModelName.Text = correction.Name;
        ModelName.ToolTip = correction.Name;
        Origin.Text = correction.IsOwnFile
            ? correction.Filters.Count == 1 ? "1 filter read from your file" : $"{correction.Filters.Count} filters read from your file"
            : correction.Name == _match?.Name ? "Found by the name of this output" : "You chose this model";
        Facts.Children.Clear();
        if (!correction.IsOwnFile)
            foreach (var (part, text) in correction.Describe()) Facts.Children.Add(Fact(part, text));
        if (correction.HasPasses) Facts.Children.Add(Fact("Amount", "Low-pass and high-pass filters always play whole. The amount changes the others."));
        CurveTitle.Text = correction.IsOwnFile ? "What your filters change" : "What the correction changes";
        CreditText.Text = (correction.IsOwnFile ? "" : $"{correction.Credit}. Data from OPRA (CC BY-SA 4.0). ")
            + "Turn off any equalizer in the headphones’ own app, or both will add up.";
        Search.Visibility = Visibility.Collapsed;
        Panel.Visibility = Visibility.Visible;
        ShowCurve();
        ShowUse();
        _after = true;
        _preview.RunNow();
        UseButton.Focus();
    }

    private static Grid Fact(string part, string text)
    {
        var row = new Grid { Margin = new Thickness(0, 7, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new TextBlock { Text = part, FontSize = 14, FontWeight = FontWeights.SemiBold });
        var what = new TextBlock { Text = text, FontSize = 14, Foreground = Soft, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(what, 1);
        row.Children.Add(what);
        return row;
    }

    private void ShowCurve()
    {
        Percent.Text = $"{Amount.Value:0}%";
        _candidate = new HeadphoneSetting(_correction!, Amount.Value / 100);
        ShowBlind();
        var filters = _candidate.Filters!;
        Curve.Show(null, hz => filters.ResponseDb(hz), null);
    }

    private void ShowUse()
    {
        var used = ShowsOneInUse;
        UseButton.Content = used ? "Stop using" : "Use correction";
        UseButton.Appearance = used ? ControlAppearance.Secondary : ControlAppearance.Primary;
        var loss = Math.Round(_controller.HeadphoneLoudnessLoss(_candidate));
        KeepText.Text = used ? "In use on this output. Your presets play on top."
            : "Only on this output, under your presets."
                + (loss >= 1 ? $" It plays about {loss:0} dB quieter, so you may need more volume." : "")
                + (_state.ProfileEnabled ? " My Sound waits until you calibrate it again." : "");
        Retune.Visibility = used && (_state.ProfileWaits || _state.ProfileCalibratedAt is not null) ? Visibility.Visible : Visibility.Collapsed;
        RetuneTitle.Text = _state.ProfileWaits ? "My Sound is off for now" : "Calibrate My Sound again?";
        RetuneText.Text = _state.ProfileWaits ? "You calibrated it without this correction. Calibrate again so nothing is corrected twice."
            : $"You calibrated it with this correction at {_state.ProfileCalibratedAt * 100:0}%. This amount sounds quite different.";
        CalibrateButton.IsEnabled = _controller.CanCalibrate;
    }

    private void OnAmount(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || _correction is null) return;
        ShowCurve();
        _after = true;
        _preview.Request();
        if (!ShowsOneInUse) return;
        _save.Stop();
        _save.Start();
    }

    /// <summary>The correction is already in use, so its new amount needs no button.</summary>
    private void SaveAmount()
    {
        if (!_save.IsEnabled) return;
        _save.Stop();
        if (_state.Output.EndpointId != _output) return; // It was for the previous one.
        if (ShowsOneInUse && InUse!.Amount != _candidate.Amount) _controller.SetHeadphones(_candidate);
        if (!_closed) ShowUse();
    }

    private void ShowBlind()
    {
        var test = _controller.HeadphoneTest(_candidate);
        BlindDone.Text = test.Verdict switch
        {
            Verdict.Change => ", you prefer the correction",
            Verdict.Original => ", you prefer the original",
            Verdict.NoDifference => ", no clear difference",
            Verdict.NoPreference => ", no clear preference",
            _ => test.Done > 0 ? $", {test.Done} {(test.Done == 1 ? "round" : "rounds")} done" : "",
        };
    }

    private void OnBlind(object sender, RoutedEventArgs e)
    {
        SaveAmount();
        _preview.Cancel();
        new BlindTestWindow(_state, _controller, _candidate) { Owner = this }.ShowDialog();
        if (_closed) return; // The output changed or a call started.
        ShowUse(); // Its result can turn the correction on or off.
        ShowBlind();
        _preview.RunNow();
    }

    private void OnBefore(object sender, RoutedEventArgs e) { _after = false; _preview.RunNow(); }
    private void OnAfter(object sender, RoutedEventArgs e) { _after = true; _preview.RunNow(); }

    private void Preview()
    {
        if (_closed || _correction is null) return;
        Before.Appearance = _after ? ControlAppearance.Secondary : ControlAppearance.Primary;
        After.Appearance = _after ? ControlAppearance.Primary : ControlAppearance.Secondary;
        AutomationProperties.SetItemStatus(Before, _after ? "" : "Playing");
        AutomationProperties.SetItemStatus(After, _after ? "Playing" : "");
        ShowUse();
        Notice.Text = _controller.CompareHeadphones(_candidate, _after) ? "Same loudness" : "Preview unavailable. Check the output in Settings.";
    }

    private void OnUse(object sender, RoutedEventArgs e)
    {
        _save.Stop();
        var stop = ShowsOneInUse;
        if (!_controller.SetHeadphones(stop ? _candidate with { Enabled = false } : _candidate)) KeepText.Text = _state.Status;
        else
        {
            ShowUse();
            _after = !stop;
            _preview.RunNow();
        }
    }

    private void OnCalibrate(object sender, RoutedEventArgs e)
    {
        OpenMySound = true;
        Close();
    }

    // ---------- Another model ----------

    private void OnChange(object sender, RoutedEventArgs e) => ShowSearch();

    private void ShowSearch()
    {
        SaveAmount();
        _preview.Cancel();
        _controller.EndSuggestion();
        _correction = null;
        Panel.Visibility = Visibility.Collapsed;
        Search.Visibility = Visibility.Visible;
        ImportError.Visibility = Visibility.Collapsed;
        Words.Clear();
        ShowResults();
        Words.Focus();
    }

    private void OnWords(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Words.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowResults();
    }

    private void OnWordsKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || Results.Children.Count == 0) return;
        ((Button)Results.Children[0]).Focus();
        e.Handled = true;
    }

    private void ShowResults()
    {
        var nothingTyped = string.IsNullOrWhiteSpace(Words.Text);
        IReadOnlyList<HeadphoneModel> found = !nothingTyped ? HeadphoneCatalog.Default.Search(Words.Text, MostResults) : _match is null ? [] : [_match];
        Results.Children.Clear();
        foreach (var model in found) Results.Children.Add(Row(model));
        NoResults.Visibility = found.Count == 0 && !nothingTyped ? Visibility.Visible : Visibility.Collapsed;
        ResultsScroll.ScrollToTop();
    }

    private Button Row(HeadphoneModel model)
    {
        var content = new DockPanel();
        if (model == _match)
        {
            var note = new TextBlock { Text = "Matches this output", FontSize = 13, Foreground = Lilac, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            DockPanel.SetDock(note, Dock.Right);
            content.Children.Add(note);
        }
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = model.Name, FontSize = 15.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = model.Source, FontSize = 13, Foreground = Quiet, TextTrimming = TextTrimming.CharacterEllipsis });
        content.Children.Add(words);
        var row = new Button { Content = content, Style = (Style)FindResource("Model") };
        AutomationProperties.SetName(row, $"{model.Name}, {model.Source}");
        row.Click += (_, _) => Show(model.Correction(), 1);
        return row;
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        if (PickFile() is not { } path) return;
        string? error;
        try
        {
            // Read no more than it takes to know that it's something else.
            using var reader = new StreamReader(path);
            var text = new char[FilterFile.MaxLength + 1];
            (var filters, error) = FilterFile.Read(new string(text, 0, reader.ReadBlock(text)));
            if (error is null)
            {
                Show(new HeadphoneCorrection(Path.GetFileName(path), "", filters), 1);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Debug.WriteLine(ex);
            error = "Couldn’t open that file.";
        }
        ImportError.Text = error;
        ImportError.Visibility = Visibility.Visible;
    }

    private string? PickFile()
    {
        if (PickFileForTesting is { } pick) return pick();
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Import filters", Filter = "Equalizer filters (*.txt)|*.txt|All files|*.*" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void OnOpra(object sender, RoutedEventArgs e)
    {
        try
        {
            using var page = Process.Start(new ProcessStartInfo(OpraPage) { UseShellExecute = true });
        }
        catch (Win32Exception ex) { Debug.WriteLine(ex); }
    }

    // ---------- The window ----------

    private void OnDrag(object sender, MouseButtonEventArgs e) => DragMove();
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // The blind test's ShowDialog doesn't return if it closes only because its owner did, and the app would stay blocked.
        foreach (var window in OwnedWindows.Cast<Window>().ToArray()) window.Close();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _preview.Cancel();
        if (_correction is not null) SaveAmount();
        base.OnClosed(e);
    }
}
