using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using AutoEqualizer.Controls;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;

namespace AutoEqualizer;

/// <summary>Overlay mode: the app shrunk to a small always-on-top panel with only the equalizer and genre.</summary>
public partial class OverlayWindow : Window
{
    private static readonly double[] OpacityLevels = [1.0, 0.9, 0.75, 0.6, 0.5, 0.4, 0.3];
    private readonly AppState _state;
    private readonly Func<bool, bool>? _setBypass;

    public event EventHandler? HideRequested;
    public event EventHandler? ExitRequested;

    /// <param name="live">Lets the user move the curve here. Null leaves it only to look at.</param>
    public OverlayWindow(AppState state, Func<bool, bool>? setBypass = null, ILiveEq? live = null)
    {
        _state = state;
        _setBypass = setBypass;
        DataContext = state;
        ThemeManager.EnsureResources();
        InitializeComponent();
        _live = live;
        OverlayEq.Live = live;
        Chrome = new IdleChrome(CanHideButtons, OverlayEq, TopButtons, BottomButtons);
        Chrome.Changed += (idle, ms) =>
        {
            if (idle) Shrink(ms);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Chrome.Wake(immediate: true);
            else
            {
                Chrome.Stop();
                Shrink(0);
            }
        };
        Menu.Closed += (_, _) => Chrome.Wake();

        foreach (var level in OpacityLevels)
        {
            var item = new MenuItem { Header = $"{level:P0}", IsCheckable = true, Tag = level };
            item.Click += (_, _) => _state.OverlayOpacity = level;
            OpacityMenu.Items.Add(item);
        }
        Menu.Opened += (_, _) =>
        {
            BypassMenuItem.IsChecked = _state.Bypassed;
            BypassMenuItem.IsEnabled = _state.CanBypass;
            foreach (MenuItem item in OpacityMenu.Items)
                item.IsChecked = Math.Abs((double)item.Tag - _state.OverlayOpacity) < 0.01;
        };

        SourceInitialized += (_, _) =>
        {
            NativeMethods.SetToolWindow(this);
            ApplyClickThrough();
        };
        state.PropertyChanged += OnStateChanged;
        ApplyBypassVisual();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.OverlayClickThrough)) ApplyClickThrough();
        else if (e.PropertyName == nameof(AppState.HearingBypass)) ApplyBypassVisual();
        else if (e.PropertyName is nameof(AppState.AudioContext) or nameof(AppState.CanAdjust))
        {
            if (IsVisible) Chrome.Refresh();
            if (!_state.CanAdjust) Shrink(0);
        }
    }

    private void ApplyBypassVisual() => OverlayEq.Opacity = _state.HearingBypass ? 0.35 : 1;

    private void ApplyClickThrough() => NativeMethods.SetClickThrough(this, _state.OverlayClickThrough);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Shapes.Path)
        {
            _moving = true;
            try { DragMove(); }
            finally
            {
                _moving = false;
                Chrome.Wake();
            }
        }
    }

    protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        // There it puts a band back, and two quick clicks on a button are two clicks.
        if ((OverlayEq.IsMouseOver && OverlayEq.CanMove) || TopButtons.IsMouseOver || BottomButtons.IsMouseOver) return;
        _state.OverlayVisible = false;
    }

    /// <summary>Puts the overlay at the saved spot, or the top-right corner of the screen if none or off-screen.</summary>
    public void PlaceAt(double? left, double? top)
    {
        var area = SystemParameters.WorkArea;
        var fits = left is { } l && top is { } t
                   && l >= SystemParameters.VirtualScreenLeft && t >= SystemParameters.VirtualScreenTop
                   && l + Width <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
                   && t + Height <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        Left = fits ? left!.Value : area.Right - Width - 16;
        Top = fits ? top!.Value : area.Top + 16;
    }

    // ---------- Hiding the buttons, and growing to move the curve ----------

    private const double RestHeight = 156, GrownHeight = 266, Shadow = 16;
    private readonly ILiveEq? _live;
    private bool _moving;
    private double _lift;

    internal IdleChrome Chrome { get; }
    internal bool IsGrown { get; private set; }

    /// <summary>Where the top is at rest. Near the bottom of the screen it grows upwards.</summary>
    public double RestTop => Top + _lift;

    // They stay during a call, as in Lounge. Without a song too they go, or the panel would stay grown over other windows.
    private bool CanHideButtons() => IsVisible && !_state.InCall && !_moving && !Menu.IsOpen
        && !TopButtons.IsKeyboardFocusWithin && !BottomButtons.IsKeyboardFocusWithin;

    private Point _lastPointer = new(double.NaN, double.NaN);

    private void OnPointerActivity(object sender, MouseEventArgs e)
    {
        var at = PointToScreen(e.GetPosition(this));
        // Windows also reports a move when only the window changes.
        if (e.RoutedEvent == Mouse.PreviewMouseMoveEvent && Math.Abs(at.X - _lastPointer.X) < 2 && Math.Abs(at.Y - _lastPointer.Y) < 2) return;
        _lastPointer = at;
        Activity(pressed: e.RoutedEvent == Mouse.PreviewMouseDownEvent);
    }

    private void OnKeyActivity(object sender, KeyEventArgs e) => Activity(pressed: false);

    private void OnButtonFocusChanged(object sender, DependencyPropertyChangedEventArgs e) => Chrome.Wake();

    internal void Activity(bool pressed)
    {
        Chrome.Wake();
        Grow(pressed ? 0 : ThemeManager.CurrentMotion.SurfaceMs);
        if (pressed) UpdateLayout(); // A finger that lands on the curve grabs it where it is now.
    }

    private void Grow(int ms)
    {
        if (IsGrown)
        {
            if (ms == 0) Resize(GrownHeight, 0);
            return;
        }
        if (!OverlayEq.CanMove) return;
        IsGrown = true;
        if (_lift == 0 && Height < GrownHeight)
        {
            var area = SystemParameters.WorkArea;
            // Only if it fits above. Another screen than the main one can't be told from here, and there it grows down.
            if (Top + GrownHeight > area.Bottom && Top + RestHeight <= area.Bottom + 1 && Left < area.Right && Left + Width > area.Left
                && Top - (GrownHeight - RestHeight) >= area.Top)
            {
                _lift = GrownHeight - RestHeight;
                Top -= _lift;
            }
        }
        Panel.VerticalAlignment = _lift > 0 ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Height = GrownHeight;
        Resize(GrownHeight, ms);
    }

    private void Shrink(int ms)
    {
        if (!IsGrown) return;
        IsGrown = false;
        Resize(RestHeight, ms);
    }

    /// <summary>The window is transparent, so only the panel has to move. The window follows once the panel is small.</summary>
    private void Resize(double window, int ms)
    {
        var height = window - Shadow;
        if (ms <= 0)
        {
            Panel.BeginAnimation(HeightProperty, null);
            Panel.Height = height;
            Settle();
            return;
        }
        var move = new DoubleAnimation(height, new Duration(TimeSpan.FromMilliseconds(ms)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        move.Completed += (_, _) => Settle();
        Panel.BeginAnimation(HeightProperty, move);
    }

    private void Settle()
    {
        if (IsGrown || Height == RestHeight) return;
        Height = RestHeight;
        Panel.VerticalAlignment = VerticalAlignment.Top;
        var lift = _lift;
        _lift = 0;
        if (lift > 0) Top += lift;
    }

    private void OnResetAdjustment(object sender, RoutedEventArgs e) => _live?.ResetAdjustment();
    private void OnSaveAdjustment(object sender, RoutedEventArgs e) => _live?.SaveAdjustment();
    private void OnUndoAdjustment(object sender, RoutedEventArgs e) => _live?.UndoAdjustment();

    private void OnExpand(object sender, RoutedEventArgs e) => _state.OverlayVisible = false;

    private void OnLounge(object sender, RoutedEventArgs e)
    {
        _state.LoungeMode = true;
        _state.OverlayVisible = false;
    }

    private void OnQuickBypass(object sender, RoutedEventArgs e)
    {
        if (!_state.CanBypass) return;
        if (_setBypass != null) _setBypass(!_state.Bypassed);
        else _state.Bypassed = !_state.Bypassed;
    }

    private void OnBypass(object sender, RoutedEventArgs e)
    {
        if (_setBypass is not null)
        {
            if (!_setBypass(BypassMenuItem.IsChecked)) BypassMenuItem.IsChecked = _state.Bypassed;
            return;
        }
        _state.Bypassed = BypassMenuItem.IsChecked;
    }

    private void OnClickThrough(object sender, RoutedEventArgs e) => _state.OverlayClickThrough = true;

    private void OnHide(object sender, RoutedEventArgs e) => HideRequested?.Invoke(this, EventArgs.Empty);

    private void OnExit(object sender, RoutedEventArgs e) => ExitRequested?.Invoke(this, EventArgs.Empty);
}
