using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.SoundDna;

/// <summary>
/// The offsets of a <see cref="SoundProfile"/> over the ten bands, with a 0 dB line and the value of each band. Its scale
/// is ±3 dB, because on the ±12 dB of the main EQ a profile looks flat. Below full intensity, a faint line keeps
/// showing the whole profile.
/// </summary>
public sealed class ProfileCurve : FrameworkElement
{
    private static readonly Brush CurveBrush = Freeze(new LinearGradientBrush(
        [new(EqVisualizer.ColorAt(0), 0), new(EqVisualizer.ColorAt(0.5), 0.5), new(EqVisualizer.ColorAt(1), 1)],
        new Point(0, 0), new Point(1, 0)));
    private static readonly Pen CurvePen = Freeze(new Pen(CurveBrush, 2.5) { LineJoin = PenLineJoin.Round });
    private static readonly Pen FullPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1.5));
    private static readonly Pen ZeroPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(130, 255, 255, 255)), 1)
        { DashStyle = new DashStyle([4, 4], 0) });
    private static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), 1));
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xCF, 0xCF, 0xD8)));
    private static readonly Typeface LabelFace = new("Segoe UI Variable Text, Segoe UI");
    private static readonly Typeface ValueFace = new(new FontFamily("Segoe UI Variable Text, Segoe UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private const double LabelSize = 13;

    public static readonly DependencyProperty OffsetsProperty = DependencyProperty.Register(
        nameof(Offsets), typeof(IReadOnlyList<double>), typeof(ProfileCurve),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Offsets
    {
        get => (IReadOnlyList<double>?)GetValue(OffsetsProperty);
        set => SetValue(OffsetsProperty, value);
    }

    public static readonly DependencyProperty IntensityProperty = DependencyProperty.Register(
        nameof(Intensity), typeof(double), typeof(ProfileCurve),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>How much of the offsets is applied, from 0 to 1.</summary>
    public double Intensity
    {
        get => (double)GetValue(IntensityProperty);
        set => SetValue(IntensityProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (Offsets is not { } offsets || w < 100 || h < 80) return;

        const double left = 46, labels = 42;
        var plot = new Rect(left, 8, w - left, h - labels - 8);
        var zeroY = Math.Round(plot.Top + plot.Height / 2) + 0.5;
        // Room above ±3 so the curve and its dots aren't cut there.
        double Y(double db) => zeroY - db / (SoundProfile.MaxOffset + 0.4) * (plot.Height / 2);
        var slot = plot.Width / offsets.Count;
        double X(int band) => plot.Left + slot * (band + 0.5);

        foreach (var db in new[] { SoundProfile.MaxOffset, -SoundProfile.MaxOffset })
        {
            dc.DrawLine(GridPen, new Point(plot.Left, Y(db)), new Point(plot.Right, Y(db)));
            DrawText(dc, $"{db:+0;-0} dB", 0, Y(db) - 9, LabelFace, TextAlignment.Left);
        }
        dc.DrawLine(ZeroPen, new Point(plot.Left, zeroY), new Point(plot.Right, zeroY));
        DrawText(dc, "0 dB", 0, zeroY - 9, LabelFace, TextAlignment.Left);

        var points = offsets.Select((db, i) => new Point(X(i), Y(db * Intensity))).ToArray();
        if (Intensity < 1)
            dc.DrawGeometry(null, FullPen, MiniCurve.Smooth(offsets.Select((db, i) => new Point(X(i), Y(db))).ToArray()));
        dc.DrawGeometry(null, CurvePen, MiniCurve.Smooth(points));
        for (var i = 0; i < points.Length; i++)
        {
            dc.DrawEllipse(Brushes.White, null, points[i], 3, 3);
            DrawText(dc, Value(offsets[i]), X(i), plot.Bottom + 4, ValueFace, TextAlignment.Center);
            DrawText(dc, EqBands.Label(EqBands.Frequencies[i]), X(i), plot.Bottom + 22, LabelFace, TextAlignment.Center);
        }
        DrawText(dc, "Hz", 0, plot.Bottom + 22, LabelFace, TextAlignment.Left);
    }

    /// <summary>What a band gets at the current intensity, to a tenth of a dB.</summary>
    private string Value(double offset) =>
        Math.Round(offset * Intensity, 1, MidpointRounding.AwayFromZero).ToString("+0.0;-0.0;0", CultureInfo.InvariantCulture);

    private void DrawText(DrawingContext dc, string text, double x, double y, Typeface face, TextAlignment align) =>
        dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, LabelSize, LabelBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip) { TextAlignment = align }, new Point(x, y));

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    /// <summary>Reads the drawing aloud as an image described by its values.</summary>
    private sealed class Peer(ProfileCurve owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetClassNameCore() => nameof(ProfileCurve);

        protected override string GetNameCore() => owner.Offsets is { } offsets
            ? "Profile curve in dB. " + string.Join(", ", offsets.Select((db, i) => $"{EqBands.Frequencies[i]} Hz {owner.Value(db)}"))
            : "Profile curve";
    }
}
