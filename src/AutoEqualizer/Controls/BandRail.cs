using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Core;

namespace AutoEqualizer.Controls;

/// <summary>
/// The rail behind one editor slider: a thin track, a coloured bar from 0 dB to the value, and a dashed 0 dB line
/// across the whole column (neighbouring columns join into one line). Uses the same value-to-y mapping as the
/// slider's Track, so the bar ends at the knob's centre.
/// </summary>
public sealed class BandRail : FrameworkElement
{
    public const double KnobSize = 18;

    private static readonly Brush RailBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x46)));
    private static readonly Brush MarkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC1, 0xBE, 0xCD)));
    private static readonly Pen ZeroPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x58)), 1)
        { DashStyle = new DashStyle([3, 3], 0) });

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(BandRail), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(BandRail), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(double?), typeof(BandRail), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Another value to compare with, as a line across the rail.</summary>
    public double? Mark
    {
        get => (double?)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>Y of a gain's knob centre in a track of this height.</summary>
    public static double YFor(double gain, double height)
    {
        var usable = Math.Max(0, height - KnobSize);
        return (EqPreset.MaxGain - gain) / (EqPreset.MaxGain - EqPreset.MinGain) * usable + KnobSize / 2;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, x = w / 2 - 2;
        if (w <= 0 || h <= 0) return;
        var zero = Math.Round(YFor(0, h)) + 0.5;
        dc.DrawLine(ZeroPen, new Point(0, zero), new Point(w, zero));
        dc.DrawRoundedRectangle(RailBrush, null, new Rect(x, 0, 4, h), 2, 2);
        var y = YFor(Value, h);
        if (Math.Abs(y - zero) > 0.5)
            dc.DrawRoundedRectangle(Fill, null, new Rect(x, Math.Min(y, zero), 4, Math.Abs(y - zero)), 2, 2);
        if (Mark is { } mark) dc.DrawRectangle(MarkBrush, null, new Rect(w / 2 - 12, Math.Round(YFor(mark, h)) - 1, 24, 2));
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

/// <summary>The dB scale to the left of the editor sliders (+12, +6, 0, -6, -12).</summary>
public sealed class BandScale : FrameworkElement
{
    private static readonly Brush TextBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xA9, 0xA9, 0xB6)));
    private static readonly Typeface Face = new("Segoe UI");

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var g in new[] { 12, 6, 0, -6, -12 })
        {
            var text = g > 0 ? $"+{g}" : g.ToString(CultureInfo.InvariantCulture);
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 13, TextBrush, dpi)
                { TextAlignment = TextAlignment.Right };
            dc.DrawText(ft, new Point(w - 8, BandRail.YFor(g, h) - ft.Height / 2));
        }
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
