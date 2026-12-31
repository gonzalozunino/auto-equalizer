using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>
/// Calm, distraction-free Listening Room companion view inside <see cref="MainWindow"/>.
/// Highlights album artwork, editorial typography, real read-only playback progress (when reported),
/// prioritized output status, minimal EQ curve ribbon, and keyboard-accessible auto-hiding controls.
/// </summary>
public partial class LoungeView : UserControl
{
    private AppState? _state;
    private AutoEqController? _controller;
    private Window? _hostWindow;
    private readonly DispatcherTimer _idleTimer;
    private readonly DispatcherTimer _progressTimer;
    private bool _themeSubscribed;
    private bool _stateSubscribed;
    private Point _lastPointer = new(double.NaN, double.NaN);

    public event EventHandler? StudioRequested;
    public event EventHandler? OverlayRequested;
    public event EventHandler? AssistantRequested;
    public event EventHandler? OverrideCallRequested;

    /// <summary>Delay before chrome fades while listening passively. Overridable for deterministic tests.</summary>
    internal TimeSpan IdleTimeout
    {
        get => _idleTimer.Interval;
        set => _idleTimer.Interval = value;
    }

    internal bool IsChromeIdle { get; private set; }
    internal bool IsIdleTimerRunning => _idleTimer.IsEnabled;
    internal bool IsProgressTimerRunning => _progressTimer.IsEnabled;
    internal string BypassActiveState => _state?.HearingBypass == true ? "Original" : "EQ";

    public LoungeView()
    {
        InitializeComponent();
        _idleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
        _idleTimer.Tick += (_, _) => EnterIdle();

        _progressTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _progressTimer.Tick += (_, _) => RefreshTimeline();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnVisibleChanged;
        SizeChanged += (_, _) => UpdateResponsiveLayout();
    }

    internal void Bind(AppState state, AutoEqController controller)
    {
        if (_state is not null && _stateSubscribed)
        {
            _state.PropertyChanged -= OnStateChanged;
            _stateSubscribed = false;
        }
        _state = state;
        _controller = controller;
        DataContext = state;
        _state.PropertyChanged += OnStateChanged;
        _stateSubscribed = true;
        RefreshAll();
    }

    internal void EnterIdleForTesting() => EnterIdle();
    internal void WakeChromeForTesting() => WakeChrome();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachHostWindow();
        if (!_themeSubscribed)
        {
            _themeSubscribed = true;
            ThemeManager.Changed += OnThemeChanged;
        }
        if (_state is not null && !_stateSubscribed)
        {
            _state.PropertyChanged += OnStateChanged;
            _stateSubscribed = true;
        }
        RefreshAll();
        UpdateResponsiveLayout();
        SyncTimers();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        StopTimers();
        DetachHostWindow();
        if (_themeSubscribed)
        {
            _themeSubscribed = false;
            ThemeManager.Changed -= OnThemeChanged;
        }
        if (_state is not null && _stateSubscribed)
        {
            _state.PropertyChanged -= OnStateChanged;
            _stateSubscribed = false;
        }
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            RefreshAll();
            UpdateResponsiveLayout();
            WakeChrome(immediate: true);
            SyncTimers();
        }
        else
        {
            StopTimers();
        }
    }

    private void AttachHostWindow()
    {
        DetachHostWindow();
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is not null) _hostWindow.StateChanged += OnHostWindowStateChanged;
    }

    private void DetachHostWindow()
    {
        if (_hostWindow is null) return;
        _hostWindow.StateChanged -= OnHostWindowStateChanged;
        _hostWindow = null;
    }

    private void OnHostWindowStateChanged(object? sender, EventArgs e)
    {
        if (_hostWindow?.WindowState == WindowState.Minimized)
        {
            StopTimers();
        }
        else if (IsVisible)
        {
            RefreshTimeline();
            WakeChrome(immediate: true);
            SyncTimers();
        }
    }

    private bool IsActiveAndShown => IsVisible && _hostWindow?.WindowState != WindowState.Minimized;

    private bool IsChromeFocused => TopChrome.IsKeyboardFocusWithin || ActionChrome.IsKeyboardFocusWithin;

    private bool CanAutoHide =>
        IsActiveAndShown
        && _state is { HasTrack: true, InCall: false }
        && !IsChromeFocused;

    private void SyncTimers()
    {
        if (!IsActiveAndShown)
        {
            StopTimers();
            return;
        }

        RefreshTimeline();
        bool shouldTickProgress = _state is { HasTrack: true, IsPlaying: true };
        if (shouldTickProgress)
        {
            if (!_progressTimer.IsEnabled) _progressTimer.Start();
        }
        else
        {
            _progressTimer.Stop();
        }

        if (CanAutoHide)
        {
            if (!IsChromeIdle && !_idleTimer.IsEnabled) _idleTimer.Start();
        }
        else
        {
            _idleTimer.Stop();
            if (IsChromeIdle) WakeChrome(immediate: false);
        }
    }

    private void StopTimers()
    {
        _idleTimer.Stop();
        _progressTimer.Stop();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_state is null) return;
        switch (e.PropertyName)
        {
            case nameof(AppState.TrackTitle):
            case nameof(AppState.Artist):
            case nameof(AppState.Album):
            case nameof(AppState.HasTrack):
            case nameof(AppState.CoverSeed):
                RefreshMetadata();
                RefreshCoverHalo();
                RefreshTimeline();
                if (!_state.HasTrack) WakeChrome(immediate: false);
                SyncTimers();
                break;
            case nameof(AppState.IsPlaying):
                RefreshTimeline();
                SyncTimers();
                break;
            case nameof(AppState.Genre):
            case nameof(AppState.GenreName):
            case nameof(AppState.ActiveCustom):
            case nameof(AppState.AutoMode):
                RefreshKicker();
                break;
            case nameof(AppState.HearingBypass):
            case nameof(AppState.CanBypass):
            case nameof(AppState.TrueBypass):
                RefreshBypass();
                break;
            case nameof(AppState.AudioContext):
            case nameof(AppState.HasSession):
            case nameof(AppState.Session):
                RefreshKicker();
                RefreshContextChip();
                RefreshBypass();
                if (_state.InCall) WakeChrome(immediate: false);
                SyncTimers();
                break;
            case nameof(AppState.Output):
            case nameof(AppState.ApoState):
            case nameof(AppState.Headphones):
            case nameof(AppState.ProfileEnabled):
            case nameof(AppState.ProfileIntensity):
            case nameof(AppState.ProfileWaits):
                RefreshOutputSummary();
                break;
            case nameof(AppState.Theme):
            case nameof(AppState.Appearance):
            case nameof(AppState.AlbumTint):
            case nameof(AppState.Motion):
                RefreshCoverHalo();
                break;
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        RefreshCoverHalo();
        RefreshBypass();
        RefreshOutputSummary();
        RefreshContextChip();
    }

    internal void RefreshAll()
    {
        if (_state is null) return;
        RefreshMetadata();
        RefreshKicker();
        RefreshContextChip();
        RefreshBypass();
        RefreshOutputSummary();
        RefreshCoverHalo();
        RefreshTimeline();
    }

    private void RefreshMetadata()
    {
        if (_state is null) return;
        if (!_state.HasTrack)
        {
            LoungeArtist.Text = _state.Artist;
            return;
        }
        var artist = _state.Artist;
        var album = _state.Album;
        LoungeArtist.Text = !string.IsNullOrWhiteSpace(album)
            && !artist.Contains(album, StringComparison.OrdinalIgnoreCase)
            ? $"{artist}  ·  {album}"
            : artist;
    }

    private void RefreshKicker()
    {
        if (_state is null) return;
        if (_state.InCall)
        {
            KickerText.Text = "EQ PAUSED FOR CALL";
            KickerText.SetResourceReference(TextBlock.ForegroundProperty, "AeWarnInkBrush");
            return;
        }
        if (_state.SpokenMode)
        {
            KickerText.Text = "VOICE CLARITY  ·  SPOKEN";
            KickerText.SetResourceReference(TextBlock.ForegroundProperty, "AeSecondaryBrush");
            return;
        }
        if (!_state.HasTrack)
        {
            KickerText.Text = $"{_state.GenreName.ToUpperInvariant()}  ·  READY";
            KickerText.SetResourceReference(TextBlock.ForegroundProperty, "AeAccentBrush");
            return;
        }

        string mode = _state.ActiveCustom is { IsDefault: false }
            ? "PERSONAL PRESET"
            : _state.AutoMode ? "AUTO BY GENRE" : "MANUAL";
        KickerText.Text = $"{_state.GenreName.ToUpperInvariant()}  ·  {mode}";
        KickerText.SetResourceReference(TextBlock.ForegroundProperty, "AeAccentBrush");
    }

    private void RefreshContextChip()
    {
        if (_state is null) return;
        if (_state.InCall)
        {
            LoungeContextChip.Visibility = Visibility.Visible;
            LoungeContextChip.SetResourceReference(Border.BackgroundProperty, "AeWarnSoftBrush");
            LoungeContextChip.SetResourceReference(Border.BorderBrushProperty, "AeWarnBorderBrush");
            LoungeContextDot.SetResourceReference(Shape.FillProperty, "AeWarnInkBrush");
            LoungeContextText.SetResourceReference(TextBlock.ForegroundProperty, "AeWarnInkBrush");
            LoungeContextText.Text = string.IsNullOrWhiteSpace(_state.AudioContextDetail)
                ? _state.AudioContextLabel
                : $"{_state.AudioContextLabel} · {_state.AudioContextDetail}";
            LoungeResumeEqButton.Visibility = Visibility.Visible;
            return;
        }

        LoungeResumeEqButton.Visibility = Visibility.Collapsed;
        if (_state.SpokenMode)
        {
            LoungeContextChip.Visibility = Visibility.Visible;
            LoungeContextChip.SetResourceReference(Border.BackgroundProperty, "AeAccentSoftBrush");
            LoungeContextChip.SetResourceReference(Border.BorderBrushProperty, "AeAccentBorderBrush");
            LoungeContextDot.SetResourceReference(Shape.FillProperty, "AeSecondaryBrush");
            LoungeContextText.SetResourceReference(TextBlock.ForegroundProperty, "AeInkBrush");
            LoungeContextText.Text = string.IsNullOrWhiteSpace(_state.AudioContextDetail)
                ? _state.AudioContextLabel
                : $"{_state.AudioContextLabel} · {_state.AudioContextDetail}";
            return;
        }

        if (_state.Session is { } session)
        {
            LoungeContextChip.Visibility = Visibility.Visible;
            LoungeContextChip.SetResourceReference(Border.BackgroundProperty, "AeAccentSoftBrush");
            LoungeContextChip.SetResourceReference(Border.BorderBrushProperty, "AeAccentBorderBrush");
            LoungeContextDot.SetResourceReference(Shape.FillProperty, "AeAccentBrush");
            LoungeContextText.SetResourceReference(TextBlock.ForegroundProperty, "AeInkBrush");
            LoungeContextText.Text = session.Phrase;
            return;
        }

        LoungeContextChip.Visibility = Visibility.Collapsed;
    }

    private void RefreshBypass()
    {
        if (_state is null) return;
        var bypassed = _state.HearingBypass;
        var inCall = _state.InCall;

        LoungeBypassContainer.IsEnabled = _state.CanBypass;
        LoungeAssistantButton.IsEnabled = !inCall;
        LoungeBypassContainer.ToolTip = inCall ? "The equalizer is paused for your call"
            : _state.PreviewGains != null ? "Finish editing the preset to compare"
            : _state.ApoState != ApoState.Ready ? "Set up Equalizer APO to compare"
            : bypassed ? "Hearing Original (bypassed). Select EQ to restore"
            : "Compare original vs AutoEqualizer";

        AutomationProperties.SetName(LoungeBypassContainer, inCall
            ? "Audio processing paused for call"
            : bypassed ? "Audio processing: Original active"
            : "Audio processing: EQ active");
        AutomationProperties.SetName(LoungeEqButton,
            !inCall && !bypassed ? "EQ audio processing, selected" : "EQ audio processing");
        AutomationProperties.SetName(LoungeOriginalButton,
            !inCall && bypassed ? "Original audio, selected" : "Original audio, bypass EQ");

        LoungeCallOutline.Visibility = inCall ? Visibility.Visible : Visibility.Collapsed;

        if (inCall)
        {
            LoungeEqSegment.Background = Brushes.Transparent;
            LoungeEqSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
            LoungeOriginalSegment.Background = Brushes.Transparent;
            LoungeOriginalSegment.BorderBrush = Brushes.Transparent;
            LoungeOriginalSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
        }
        else if (bypassed)
        {
            LoungeEqSegment.Background = Brushes.Transparent;
            LoungeEqSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
            LoungeOriginalSegment.SetResourceReference(Border.BackgroundProperty, "AeWarnSoftBrush");
            LoungeOriginalSegment.SetResourceReference(Border.BorderBrushProperty, "AeWarnBorderBrush");
            LoungeOriginalSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeWarnInkBrush");
        }
        else
        {
            LoungeEqSegment.SetResourceReference(Border.BackgroundProperty, "AeAccentBrush");
            LoungeEqSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeOnAccentBrush");
            LoungeOriginalSegment.Background = Brushes.Transparent;
            LoungeOriginalSegment.BorderBrush = Brushes.Transparent;
            LoungeOriginalSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
        }

        LoungeEq.Opacity = bypassed ? 0.45 : 1.0;
        RefreshOutputSummary();
    }

    private void RefreshOutputSummary()
    {
        if (_state is null || _state.Output == OutputDevice.Unknown || string.IsNullOrWhiteSpace(_state.Output.Name))
        {
            LoungeOutputBar.Visibility = Visibility.Collapsed;
            return;
        }

        LoungeOutputBar.Visibility = Visibility.Visible;
        LoungeOutputDeviceText.Text = _state.Output.Name;

        string status;
        string statusBrush = "AeAccentBrush";
        string dotBrush = _state.ApoState == ApoState.Ready && !_state.Output.NeedsSetup ? "AeSecondaryBrush" : "AeMutedBrush";

        if (_state.InCall)
        {
            status = " · Paused for call";
            statusBrush = "AeWarnInkBrush";
            dotBrush = "AeWarnInkBrush";
        }
        else if (_state.HearingBypass)
        {
            status = _state.TrueBypass ? " · True 0 dB bypass" : " · Original";
            statusBrush = "AeWarnInkBrush";
            dotBrush = "AeWarnInkBrush";
        }
        else
        {
            bool hpActive = _state.Headphones is { Enabled: true };
            bool dnaActive = _state.ProfileEnabled && _state.ProfileIntensity.HasValue && !_state.ProfileWaits;
            if (hpActive && dnaActive)
                status = $" · Headphone correction · My Sound {_state.ProfileIntensity!.Value * 100:0}%";
            else if (hpActive)
                status = " · Headphone correction on";
            else if (dnaActive)
                status = $" · My Sound {_state.ProfileIntensity!.Value * 100:0}%";
            else
                status = "";
        }

        LoungeOutputStatusText.Text = status;
        LoungeOutputStatusText.Visibility = string.IsNullOrEmpty(status) ? Visibility.Collapsed : Visibility.Visible;
        LoungeOutputStatusText.SetResourceReference(TextBlock.ForegroundProperty, statusBrush);
        LoungeOutputDot.SetResourceReference(Shape.FillProperty, dotBrush);

        var summary = string.IsNullOrEmpty(status) ? _state.Output.Name : $"{_state.Output.Name}{status}";
        LoungeOutputBar.ToolTip = _state.Headphones is { Enabled: true } hp && !_state.InCall && !_state.HearingBypass
            ? $"{_state.Output.Name} · {hp.Correction.Name} ({hp.Amount * 100:0}%)"
            : summary;
        AutomationProperties.SetName(LoungeOutputBar, $"Output: {summary}");
    }

    private void RefreshCoverHalo()
    {
        if (_state is null || !_state.HasTrack)
        {
            CoverHalo.Background = Brushes.Transparent;
            return;
        }
        var p = ThemeManager.Current;
        var coreRgb = p.HasAlbumTint ? p.GlowPrimary : p.Accent;
        double peakOpacity = p.IsDark ? (p.HasAlbumTint ? 0.28 : 0.16) : (p.HasAlbumTint ? 0.20 : 0.11);
        var inner = ThemeManager.ToMediaColor(coreRgb, peakOpacity);
        var outer = Color.FromArgb(0, coreRgb.R, coreRgb.G, coreRgb.B);
        var halo = new RadialGradientBrush(inner, outer)
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.52,
            RadiusY = 0.52,
        };
        halo.Freeze();
        CoverHalo.Background = halo;
    }

    internal void RefreshTimeline()
    {
        if (_state is null || !_state.HasTrack || _controller?.ReadTimeline() is not { } line || line.Duration <= TimeSpan.Zero)
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            ProgressFill.ScaleX = 0;
            return;
        }

        ProgressPanel.Visibility = Visibility.Visible;
        double ratio = Math.Clamp(line.Position.TotalSeconds / line.Duration.TotalSeconds, 0, 1);
        ProgressFill.ScaleX = ratio;
        ElapsedText.Text = FormatTime(line.Position);
        DurationText.Text = FormatTime(line.Duration);
    }

    private static string FormatTime(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", (int)t.TotalMinutes, t.Seconds);
    }

    private void UpdateResponsiveLayout()
    {
        double w = ActualWidth > 0 ? ActualWidth : 800;
        double h = ActualHeight > 0 ? ActualHeight : 650;
        bool narrow = w < 580;
        bool compact = w < 750 || h < 600;
        bool spacious = w >= 1060 && h >= 680;

        if (narrow)
        {
            HeroCoverColumn.Width = new GridLength(1, GridUnitType.Star);
            HeroTextColumn.Width = new GridLength(0);
            Grid.SetRow(CoverHost, 0);
            Grid.SetColumn(CoverHost, 0);
            Grid.SetRow(HeroMeta, 1);
            Grid.SetColumn(HeroMeta, 0);
            CoverHost.Margin = new Thickness(0, 0, 0, 16);
            HeroMeta.HorizontalAlignment = HorizontalAlignment.Center;
            KickerText.TextAlignment = TextAlignment.Center;
            LoungeTitle.TextAlignment = TextAlignment.Center;
            LoungeArtist.TextAlignment = TextAlignment.Center;
            LoungeOutputBar.HorizontalAlignment = HorizontalAlignment.Center;
            ActionChrome.HorizontalAlignment = HorizontalAlignment.Center;
        }
        else
        {
            HeroCoverColumn.Width = GridLength.Auto;
            HeroTextColumn.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetRow(CoverHost, 0);
            Grid.SetColumn(CoverHost, 0);
            Grid.SetRow(HeroMeta, 0);
            Grid.SetColumn(HeroMeta, 1);
            CoverHost.Margin = new Thickness(0, 0, compact ? 24 : spacious ? 44 : 34, 0);
            HeroMeta.HorizontalAlignment = HorizontalAlignment.Stretch;
            KickerText.TextAlignment = TextAlignment.Left;
            LoungeTitle.TextAlignment = TextAlignment.Left;
            LoungeArtist.TextAlignment = TextAlignment.Left;
            LoungeOutputBar.HorizontalAlignment = HorizontalAlignment.Left;
            ActionChrome.HorizontalAlignment = HorizontalAlignment.Left;
        }

        double cover = narrow ? 156 : compact ? 184 : spacious ? 264 : 228;
        CoverFrame.Width = CoverFrame.Height = cover;
        CoverHalo.Width = CoverHalo.Height = cover + 56;
        CoverHalo.CornerRadius = new CornerRadius((cover + 56) / 2);

        LoungeTitle.FontSize = narrow ? 24 : compact ? 27 : spacious ? 40 : 34;
        LoungeTitle.LineHeight = narrow ? 28 : compact ? 31 : spacious ? 44 : 38;
        LoungeTitle.MaxHeight = LoungeTitle.LineHeight * 3 + 2;
        bool tight = narrow || compact;
        LoungeTitle.Margin = new Thickness(0, tight ? 8 : 14, 0, 0);
        LoungeArtist.Margin = new Thickness(0, tight ? 8 : 12, 0, 0);
        LoungeOutputBar.Margin = new Thickness(0, tight ? 10 : 16, 0, 0);
        ProgressPanel.Margin = new Thickness(0, tight ? 14 : 20, 0, 0);
        ActionChrome.Margin = new Thickness(0, tight ? 16 : 24, 0, 0);
        LoungeArtist.FontSize = compact ? 14.5 : spacious ? 17.5 : 16;

        LoungeEq.Height = narrow ? 98 : compact ? 124 : spacious ? 196 : 160;
        RootGrid.Margin = compact ? new Thickness(20, 6, 20, 12) : spacious ? new Thickness(40, 12, 40, 22) : new Thickness(28, 8, 28, 16);
    }

    // ---------- Auto-hiding idle chrome ----------

    private void OnPointerActivity(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (!IsChromeIdle && e.RoutedEvent == Mouse.PreviewMouseMoveEvent && !double.IsNaN(_lastPointer.X)
            && Math.Abs(pos.X - _lastPointer.X) < 2 && Math.Abs(pos.Y - _lastPointer.Y) < 2)
            return;
        _lastPointer = pos;
        WakeChrome(immediate: false);
    }

    private void OnKeyActivity(object sender, KeyEventArgs e) => WakeChrome(immediate: false);

    private void OnChromeFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsChromeFocused)
        {
            WakeChrome(immediate: false);
            _idleTimer.Stop();
        }
        else if (CanAutoHide)
        {
            _idleTimer.Stop();
            _idleTimer.Start();
        }
    }

    private void WakeChrome(bool immediate = false)
    {
        bool wasIdle = IsChromeIdle;
        IsChromeIdle = false;
        TopChrome.IsHitTestVisible = true;
        ActionChrome.IsHitTestVisible = true;

        if (wasIdle || TopChrome.Opacity < 0.99 || ActionChrome.Opacity < 0.99)
        {
            var ms = immediate ? 0 : ThemeManager.CurrentMotion.SurfaceMs;
            FadeChrome(1.0, ms);
        }

        _idleTimer.Stop();
        if (CanAutoHide) _idleTimer.Start();
    }

    private void EnterIdle()
    {
        _idleTimer.Stop();
        if (!CanAutoHide) return;

        IsChromeIdle = true;
        TopChrome.IsHitTestVisible = false;
        ActionChrome.IsHitTestVisible = false;

        FadeChrome(0.0, ThemeManager.CurrentMotion.LoungeChromeMs);
    }

    private void FadeChrome(double targetOpacity, int durationMs)
    {
        if (durationMs <= 0)
        {
            TopChrome.BeginAnimation(OpacityProperty, null);
            ActionChrome.BeginAnimation(OpacityProperty, null);
            TopChrome.Opacity = targetOpacity;
            ActionChrome.Opacity = targetOpacity;
            return;
        }

        var anim = new DoubleAnimation(targetOpacity, new Duration(TimeSpan.FromMilliseconds(durationMs)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd,
        };
        TopChrome.BeginAnimation(OpacityProperty, anim);
        ActionChrome.BeginAnimation(OpacityProperty, anim);
    }

    // ---------- Actions ----------

    private void OnStudio(object sender, RoutedEventArgs e) => StudioRequested?.Invoke(this, EventArgs.Empty);
    private void OnOverlay(object sender, RoutedEventArgs e) => OverlayRequested?.Invoke(this, EventArgs.Empty);
    private void OnAssistant(object sender, RoutedEventArgs e) => AssistantRequested?.Invoke(this, EventArgs.Empty);
    private void OnResumeEq(object sender, RoutedEventArgs e) => OverrideCallRequested?.Invoke(this, EventArgs.Empty);

    private void OnSelectEq(object sender, RoutedEventArgs e)
    {
        if (_state?.Bypassed == true) _controller?.SetBypass(false);
    }

    private void OnSelectOriginal(object sender, RoutedEventArgs e)
    {
        if (_state is { Bypassed: false }) _controller?.SetBypass(true);
    }

    private void OnBypassKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Right && LoungeEqButton.IsKeyboardFocused)
        {
            LoungeOriginalButton.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Left && LoungeOriginalButton.IsKeyboardFocused)
        {
            LoungeEqButton.Focus();
            e.Handled = true;
        }
    }
}
