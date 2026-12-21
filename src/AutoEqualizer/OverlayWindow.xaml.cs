using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using AutoEqualizer.Services;

namespace AutoEqualizer;

/// <summary>Small always-on-top panel that shows only the equalizer and current genre.</summary>
public partial class OverlayWindow : Window
{
    private readonly AppState _state;

    public event EventHandler? OpenAppRequested;

    public OverlayWindow(AppState state)
    {
        _state = state;
        DataContext = state;
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            NativeMethods.SetToolWindow(this);
            ApplyClickThrough();
        };
        state.PropertyChanged += OnStateChanged;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.OverlayClickThrough)) ApplyClickThrough();
    }

    private void ApplyClickThrough() => NativeMethods.SetClickThrough(this, _state.OverlayClickThrough);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        OpenAppRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts the overlay at the saved spot, or the top-right corner of the screen if none or off-screen.</summary>
    public void PlaceAt(double? left, double? top)
    {
        var area = SystemParameters.WorkArea;
        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var fits = left is { } l && top is { } t
                   && l >= virtualLeft && t >= virtualTop
                   && l + Width <= virtualLeft + SystemParameters.VirtualScreenWidth
                   && t + Height <= virtualTop + SystemParameters.VirtualScreenHeight;
        Left = fits ? left!.Value : area.Right - Width - 24;
        Top = fits ? top!.Value : area.Top + 24;
    }

    private void OnOpenApp(object sender, RoutedEventArgs e) => OpenAppRequested?.Invoke(this, EventArgs.Empty);

    private void OnClickThrough(object sender, RoutedEventArgs e) => _state.OverlayClickThrough = true;

    private void OnHide(object sender, RoutedEventArgs e) => _state.OverlayVisible = false;
}
