using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>
/// Fades the buttons of a view out after a while without activity, and back in with any action. Lounge and the overlay share
/// it, and everything in a view goes through one of these, so nothing leaves at a different time.
/// </summary>
internal sealed class IdleChrome
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    private readonly Func<bool> _canHide;
    private readonly UIElement[] _buttons;
    private readonly EqVisualizer _curve;

    /// <param name="canHide">False while the buttons must stay, such as with the keyboard on one of them.</param>
    public IdleChrome(Func<bool> canHide, EqVisualizer curve, params UIElement[] buttons)
    {
        (_canHide, _curve, _buttons) = (canHide, curve, buttons);
        _timer.Tick += (_, _) => Hide();
        curve.DraggingChanged += (_, _) => Wake();
    }

    public TimeSpan Timeout { get => _timer.Interval; set => _timer.Interval = value; }
    public bool IsIdle { get; private set; }
    public bool IsWaiting => _timer.IsEnabled;

    /// <summary>It became idle or awake, with the milliseconds that the fade takes.</summary>
    public event Action<bool, int>? Changed;

    private bool CanHide => !_curve.IsDragging && _canHide();

    public void Wake(bool immediate = false)
    {
        var wasIdle = IsIdle;
        IsIdle = false;
        foreach (var part in _buttons) part.IsHitTestVisible = true;
        var ms = immediate ? 0 : ThemeManager.CurrentMotion.SurfaceMs;
        if (wasIdle || _buttons.Any(part => part.Opacity < 0.99)) Fade(1, ms);
        if (wasIdle) Changed?.Invoke(false, ms);
        _timer.Stop();
        if (CanHide) _timer.Start();
    }

    private Point _pointer = new(double.NaN, double.NaN);

    /// <summary>
    /// The pointer is there, on the screen. False if it was there already: Windows also reports a move when something under a
    /// still pointer changes, such as the buttons leaving, and that would bring them straight back. The first report only says
    /// where it is.
    /// </summary>
    public bool PointerMoved(Point at)
    {
        if (Math.Abs(at.X - _pointer.X) < 2 && Math.Abs(at.Y - _pointer.Y) < 2) return false;
        var known = !double.IsNaN(_pointer.X);
        _pointer = at;
        return known;
    }

    public void Hide()
    {
        _timer.Stop();
        if (!CanHide) return;
        IsIdle = true;
        // Nobody can press by mistake what they don't see.
        foreach (var part in _buttons) part.IsHitTestVisible = false;
        var ms = ThemeManager.CurrentMotion.LoungeChromeMs;
        Fade(0, ms);
        Changed?.Invoke(true, ms);
    }

    /// <summary>Something that <c>canHide</c> looks at changed.</summary>
    public void Refresh()
    {
        if (!CanHide)
        {
            _timer.Stop();
            if (IsIdle) Wake();
        }
        else if (!IsIdle && !_timer.IsEnabled) _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private void Fade(double opacity, int ms)
    {
        var fade = ms <= 0 ? null : new DoubleAnimation(opacity, new Duration(TimeSpan.FromMilliseconds(ms)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        foreach (var part in _buttons)
        {
            part.BeginAnimation(UIElement.OpacityProperty, fade);
            if (fade is null) part.Opacity = opacity;
        }
        _curve.BeginAnimation(EqVisualizer.HandleOpacityProperty, fade);
        if (fade is null) _curve.HandleOpacity = opacity;
    }
}
