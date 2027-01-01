using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>Moving the bands by hand, with the mouse, a finger or the keyboard.</summary>
public sealed partial class EqVisualizer
{
    /// <summary>What a drag or an arrow key moves at a time, in dB. The same as the preset editor.</summary>
    private const double Step = 0.5;

    private sealed record Grab(int Band, double Y, double Start, double Change, double Gain, bool Moved);

    private ILiveEq? _live;
    private Grab? _drag;
    private bool _adjusting;

    /// <summary>Lets the user move the curve. Null leaves it only to look at.</summary>
    public ILiveEq? Live
    {
        get => _live;
        set
        {
            _live = value;
            RefreshLive();
        }
    }

    /// <summary>A drag started or ended.</summary>
    public event EventHandler? DraggingChanged;
    public bool IsDragging => _drag is not null;

    /// <summary>The user can move the curve now. Not while it explains a change.</summary>
    public bool CanMove => _live is not null && CanAdjust && _change is null;

    public static readonly DependencyProperty CanAdjustProperty = DependencyProperty.Register(
        nameof(CanAdjust), typeof(bool), typeof(EqVisualizer),
        new PropertyMetadata(true, (d, _) => ((EqVisualizer)d).RefreshLive()));

    public bool CanAdjust
    {
        get => (bool)GetValue(CanAdjustProperty);
        set => SetValue(CanAdjustProperty, value);
    }

    public static readonly DependencyProperty AdjustedProperty = DependencyProperty.Register(
        nameof(Adjusted), typeof(IReadOnlyList<double>), typeof(EqVisualizer),
        new PropertyMetadata(null, (d, _) => ((EqVisualizer)d).OnGainsChanged()));

    /// <summary>What the user made of <see cref="Gains"/>, or null if they already have it.</summary>
    public IReadOnlyList<double>? Adjusted
    {
        get => (IReadOnlyList<double>?)GetValue(AdjustedProperty);
        set => SetValue(AdjustedProperty, value);
    }

    public static readonly DependencyProperty DefaultsProperty = DependencyProperty.Register(
        nameof(Defaults), typeof(IReadOnlyList<double>), typeof(EqVisualizer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The preset's original sound, dashed while <see cref="CanReset"/>.</summary>
    public IReadOnlyList<double>? Defaults
    {
        get => (IReadOnlyList<double>?)GetValue(DefaultsProperty);
        set => SetValue(DefaultsProperty, value);
    }

    public static readonly DependencyProperty CanResetProperty = DependencyProperty.Register(
        nameof(CanReset), typeof(bool), typeof(EqVisualizer),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool CanReset
    {
        get => (bool)GetValue(CanResetProperty);
        set => SetValue(CanResetProperty, value);
    }

    public static readonly DependencyProperty HandleOpacityProperty = DependencyProperty.Register(
        nameof(HandleOpacity), typeof(double), typeof(EqVisualizer),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Fades the points to grab and, in a ribbon, the frequencies and the dashed line, together with the buttons around it.</summary>
    public double HandleOpacity
    {
        get => (double)GetValue(HandleOpacityProperty);
        set => SetValue(HandleOpacityProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void RefreshLive()
    {
        if (!CanMove) EndDrag();
        Focusable = Compares || CanMove;
        Cursor = CanMove ? Cursors.SizeNS : null;
        Stylus.SetIsPressAndHoldEnabled(this, !CanMove); // Holding a finger still would be a right click.
        if (!Compares && !CanMove && _band >= 0) SelectBand(-1);
        InvalidateVisual();
    }

    private static string BandName(int band)
    {
        var hz = EqBands.Frequencies[band];
        return hz >= 1000 ? $"{hz / 1000} kHz" : $"{hz} Hz";
    }

    private Rect MoveArea => Ribbon ? new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight - LabelRoom)) : Plot();

    private double PixelsPerDb => Ribbon ? MoveArea.Height * 0.42 / EqPreset.MaxGain : MoveArea.Height / 2 / CurrentDisplayRange();

    private int BandAt(Point at)
    {
        var area = MoveArea;
        return at.X < area.Left || at.X >= area.Right ? -1 : (int)((at.X - area.Left) / area.Width * EqBands.Count);
    }

    /// <summary>Where the solid curve is, or where it's going if it still moves there.</summary>
    private double ShownGain(int band) => _drag is { } drag && drag.Band == band ? drag.Gain
        : _outputGains is { } output ? output[band] : _target[band];

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!CanMove) return;
        e.Handled = true; // The overlay would move with it.
        Press(e.GetPosition(this), e.ClickCount);
    }

    internal void Press(Point at, int clicks = 1)
    {
        var band = BandAt(at);
        if (!CanMove || band < 0) return;
        if (clicks == 2)
        {
            EndDrag();
            Tell(() => _live!.ResetBand(band));
            SelectBand(band);
            return;
        }
        var gain = ShownGain(band);
        _drag = new Grab(band, at.Y, gain, _live!.ChangeAt(band), gain, Moved: false);
        CaptureMouse();
        SelectBand(band);
        DraggingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The band moves as far as the pointer does, so grabbing it away from the curve doesn't make it jump.</summary>
    internal void Drag(Point at)
    {
        if (_drag is not { } drag) return;
        if (!drag.Moved && Math.Abs(at.Y - drag.Y) <= 2) return; // A click isn't a drag.
        MoveTo(drag with { Moved = true }, drag.Start + (drag.Y - at.Y) / PixelsPerDb);
    }

    private void MoveTo(Grab drag, double gain)
    {
        gain = Math.Clamp(Math.Round(gain / Step) * Step, EqPreset.MinGain, EqPreset.MaxGain);
        if (drag.Moved && gain == drag.Gain)
        {
            _drag = drag;
            return;
        }
        var was = _drag;
        _drag = drag with { Gain = gain };
        var moved = false;
        Tell(() => moved = _live!.AdjustBand(drag.Band, drag.Change + gain - drag.Start));
        if (!moved)
        {
            _drag = was;
            EndDrag();
            return;
        }
        _display[drag.Band] = gain;
        SelectBand(drag.Band);
    }

    private void Tell(Action change)
    {
        _adjusting = true;
        try { change(); }
        finally { _adjusting = false; }
    }

    private bool MoveByKey(Key key)
    {
        if (_band < 0 || _drag is not null) return false;
        switch (key)
        {
            case Key.Up or Key.Down:
                var gain = ShownGain(_band);
                _drag = new Grab(_band, 0, gain, _live!.ChangeAt(_band), gain, Moved: false);
                MoveTo(_drag, gain + (key == Key.Up ? Step : -Step));
                _drag = null;
                SelectBand(_band);
                return true;
            case Key.Delete or Key.Back:
                Tell(() => _live!.ResetBand(_band));
                SelectBand(_band);
                return true;
            default:
                return false;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag is null) return;
        e.Handled = true;
        EndDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag();
    }

    internal void EndDrag()
    {
        if (_drag is null) return;
        _drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        SelectBand(IsMouseOver || IsKeyboardFocused ? _band : -1);
        EnsureAnimation();
        DraggingChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------- Drawing ----------

    /// <summary>A ribbon keeps room for the frequencies, also while they're hidden, so it doesn't move when they show.</summary>
    private double LabelRoom => Ribbon && _live is not null && ActualHeight >= 90 ? 18 : 0;

    /// <summary>The preset's original sound, under the curve.</summary>
    private void DrawDefault(DrawingContext dc, Point[] points, Func<double, double> y)
    {
        if (!CanMove || !CanReset || Defaults is not { } defaults) return;
        dc.PushOpacity(0.9 * (Ribbon ? HandleOpacity : 1));
        dc.DrawGeometry(null, _presetPen, MiniCurve.Smooth([.. points.Select((point, i) => new Point(point.X, y(defaults[i])))]));
        dc.Pop();
    }

    private void DrawHandles(DrawingContext dc, Point[] points, double top, double bottom)
    {
        if (!CanMove || HandleOpacity <= 0 || (Ribbon && ActualHeight < 90)) return;
        dc.PushOpacity(HandleOpacity);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var big = ActualHeight >= 140;
        var size = big ? 6.5 : 5;
        var selected = _band;
        // With two curves the numbers are already there, so only the one that moves gets this.
        var bubble = selected >= 0 && (!Compares || _drag is not null);
        if (bubble) dc.DrawLine(_gridPen, new Point(points[selected].X, top), new Point(points[selected].X, bottom));
        for (var i = 0; i < points.Length; i++)
        {
            if (i == selected)
            {
                dc.PushOpacity(0.3);
                dc.DrawEllipse(_dotStroke.Brush, null, points[i], size + 7, size + 7);
                dc.Pop();
            }
            var radius = i == selected ? size + 2 : size;
            dc.DrawEllipse(i == selected ? _zeroLabelBrush : _dotFill, _dotStroke, points[i], radius, radius);
            if (Ribbon)
                DrawText(dc, EqBands.Label(EqBands.Frequencies[i]), new Point(points[i].X, bottom + 2), dpi, TextAlignment.Center, big ? 12.5 : 11);
        }
        if (bubble) DrawBubble(dc, selected, points[selected], size, dpi);
        dc.Pop();
    }

    private void DrawBubble(DrawingContext dc, int band, Point point, double size, double dpi)
    {
        FormattedText Text(string text, Typeface face) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 13, _dotFill, dpi);
        var name = Text(BandName(band), LabelFace);
        var value = Text($"{Db(ShownGain(band))} dB", BoldLabelFace);
        const double pad = 10, gap = 7, height = 26;
        var width = pad + name.Width + gap + value.Width + pad;
        var x = Math.Clamp(point.X - width / 2, 0, Math.Max(0, ActualWidth - width));
        var y = point.Y - size - 10 - height;
        if (y < 0) y = point.Y + size + 10;
        dc.DrawRoundedRectangle(_zeroLabelBrush, null, new Rect(x, y, width, height), 8, 8);
        dc.DrawText(name, new Point(x + pad, y + (height - name.Height) / 2));
        dc.DrawText(value, new Point(x + pad + name.Width + gap, y + (height - value.Height) / 2));
    }
}
