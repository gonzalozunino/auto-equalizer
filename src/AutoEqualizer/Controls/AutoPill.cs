using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>
/// The "Auto by genre" switch. On hover or keyboard focus it lights up with the theme's colors and a sheen crosses it once.
/// The sheen also marks when Auto turns on or off. Follows the motion setting: Reduced only fades, Off changes at once.
/// </summary>
[TemplatePart(Name = "PART_Glow", Type = typeof(UIElement))]
[TemplatePart(Name = "PART_Sheen", Type = typeof(System.Windows.Controls.Border))]
[TemplatePart(Name = "PART_On", Type = typeof(UIElement))]
[TemplatePart(Name = "PART_Knob", Type = typeof(UIElement))]
public sealed class AutoPill : ToggleButton
{
    private const double KnobTravel = 14;
    private UIElement? _glow, _on, _knob;
    private System.Windows.Controls.Border? _sheen;

    /// <summary>Whether the pill is lit, or on its way. Exposed for UI tests.</summary>
    internal bool IsLit { get; private set; }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _glow = GetTemplateChild("PART_Glow") as UIElement;
        _on = GetTemplateChild("PART_On") as UIElement;
        _knob = GetTemplateChild("PART_Knob") as UIElement;
        _sheen = GetTemplateChild("PART_Sheen") as System.Windows.Controls.Border;
        if (_knob != null) _knob.RenderTransform = new TranslateTransform();
        ShowState(0);
        Light(0);
    }

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Light(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); Light(); }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsKeyboardFocusedProperty) Light();
    }

    protected override void OnChecked(RoutedEventArgs e) { base.OnChecked(e); Switched(); }
    protected override void OnUnchecked(RoutedEventArgs e) { base.OnUnchecked(e); Switched(); }

    private void Switched()
    {
        ShowState(ThemeManager.CurrentMotion.ControlMs);
        if (IsVisible) Sweep();
    }

    private void ShowState(int ms)
    {
        bool on = IsChecked == true;
        Animate(_on, OpacityProperty, on ? 1 : 0, ms);
        if (_knob?.RenderTransform is TranslateTransform move)
        {
            // Reduced motion: the knob jumps and only the color fades.
            if (ThemeManager.CurrentMotion.EffectiveMode != MotionMode.Full) ms = 0;
            Animate(move, TranslateTransform.XProperty, on ? KnobTravel : 0, ms);
        }
    }

    private void Light() => Light(ThemeManager.CurrentMotion.SurfaceMs);

    private void Light(int ms)
    {
        bool lit = IsMouseOver || IsKeyboardFocused;
        bool started = lit && !IsLit;
        IsLit = lit;
        if (started && _glow != null && !SystemParameters.HighContrast)
            _glow.Effect = new DropShadowEffect
            {
                Color = ThemeManager.ToMediaColor(ThemeManager.Current.Accent), BlurRadius = 16, ShadowDepth = 0, Opacity = 0.75,
            };
        Animate(_glow, OpacityProperty, lit ? 1 : 0, ms);
        if (started) Sweep();
    }

    /// <summary>A band of the theme's two colors crosses the pill once.</summary>
    private void Sweep()
    {
        if (_sheen == null || ThemeManager.CurrentMotion.EffectiveMode != MotionMode.Full || SystemParameters.HighContrast) return;
        var palette = ThemeManager.Current;
        var move = new TranslateTransform(-1, 0);
        _sheen.Background = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.25), RelativeTransform = move,
            GradientStops =
            {
                new GradientStop(ThemeManager.ToMediaColor(palette.Accent, 0), 0.1),
                new GradientStop(ThemeManager.ToMediaColor(palette.Accent, 0.5), 0.42),
                new GradientStop(ThemeManager.ToMediaColor(palette.Secondary, 0.5), 0.58),
                new GradientStop(ThemeManager.ToMediaColor(palette.Secondary, 0), 0.9),
            },
        };
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(650))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    private static void Animate(IAnimatable? target, DependencyProperty property, double to, int ms)
    {
        if (target == null) return;
        // Also with 0 ms: it replaces whatever animation was still holding the value.
        target.BeginAnimation(property, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }
}
