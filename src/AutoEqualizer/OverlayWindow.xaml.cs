using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

    public OverlayWindow(AppState state, Func<bool, bool>? setBypass = null)
    {
        _state = state;
        _setBypass = setBypass;
        DataContext = state;
        ThemeManager.EnsureResources();
        InitializeComponent();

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
    }

    private void ApplyBypassVisual() => OverlayEq.Opacity = _state.HearingBypass ? 0.35 : 1;

    private void ApplyClickThrough() => NativeMethods.SetClickThrough(this, _state.OverlayClickThrough);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Shapes.Path) DragMove();
    }

    protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnMouseDoubleClick(e);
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
