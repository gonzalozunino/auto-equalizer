using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;

namespace AutoEqualizer.SoundDna;

internal enum QuickToastKind { Listening, Thinking, Success, BypassOn, BypassOff, Warning }

/// <summary>
/// Compact bottom-right toast that never steals focus or intercepts mouse clicks.
/// Used by background Quick Voice (Ctrl+Shift+F10) and background A/B bypass (Ctrl+Shift+F9).
/// </summary>
public partial class QuickToastWindow : Window
{
    private readonly DispatcherTimer _hideTimer;
    private bool _closed;

    public QuickToastWindow()
    {
        ThemeManager.EnsureResources();
        InitializeComponent();
        _hideTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        _hideTimer.Tick += (_, _) => HideToast();

        SourceInitialized += (_, _) =>
        {
            NativeMethods.SetToolWindow(this);
            NativeMethods.SetNoActivate(this);
            NativeMethods.SetClickThrough(this, true);
        };
        SizeChanged += (_, _) => PlaceBottomRight();
    }

    internal void ShowToast(QuickToastKind kind, string title, string? detail = null, TimeSpan? autoHide = null)
    {
        if (_closed) return;
        _hideTimer.Stop();

        TitleText.Text = title;
        DetailText.Text = detail ?? "";
        DetailText.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;

        MicIcon.Visibility = Visibility.Collapsed;
        SparkleIcon.Visibility = Visibility.Collapsed;
        BadgeText.Visibility = Visibility.Collapsed;
        Badge.BeginAnimation(OpacityProperty, null);
        Badge.Opacity = 1;

        switch (kind)
        {
            case QuickToastKind.Listening:
                MicIcon.Visibility = Visibility.Visible;
                Badge.SetResourceReference(BackgroundProperty, "AeAccentSoftHoverBrush");
                Card.SetResourceReference(BorderBrushProperty, "AeAccentBrush");
                if (SystemParameters.ClientAreaAnimation)
                {
                    Badge.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.45, TimeSpan.FromMilliseconds(650))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                    });
                }
                break;
            case QuickToastKind.Thinking:
                MicIcon.Visibility = Visibility.Visible;
                Badge.SetResourceReference(BackgroundProperty, "AeAccentSoftBrush");
                Card.SetResourceReference(BorderBrushProperty, "AeAccentBorderBrush");
                break;
            case QuickToastKind.Success:
                SparkleIcon.Visibility = Visibility.Visible;
                Badge.SetResourceReference(BackgroundProperty, "AeAccentSoftBrush");
                Card.SetResourceReference(BorderBrushProperty, "AeAccentBorderBrush");
                break;
            case QuickToastKind.BypassOn:
                BadgeText.Text = "A/B";
                BadgeText.SetResourceReference(ForegroundProperty, "AeWarnInkBrush");
                BadgeText.Visibility = Visibility.Visible;
                Badge.SetResourceReference(BackgroundProperty, "AeWarnSoftBrush");
                Card.SetResourceReference(BorderBrushProperty, "AeWarnBorderBrush");
                break;
            case QuickToastKind.BypassOff:
                BadgeText.Text = "A/B";
                BadgeText.SetResourceReference(ForegroundProperty, "AeAccentBrush");
                BadgeText.Visibility = Visibility.Visible;
                Badge.SetResourceReference(BackgroundProperty, "AeAccentSoftBrush");
                Card.SetResourceReference(BorderBrushProperty, "AeAccentBorderBrush");
                break;
            case QuickToastKind.Warning:
                BadgeText.Text = "!";
                BadgeText.SetResourceReference(ForegroundProperty, "AeWarnInkBrush");
                BadgeText.Visibility = Visibility.Visible;
                Badge.SetResourceReference(BackgroundProperty, "AeWarnSoftBrush");
                Card.SetResourceReference(BorderBrushProperty, "AeLineStrongBrush");
                break;
        }

        if (!IsVisible) Show();
        UpdateLayout();
        PlaceBottomRight();

        if (autoHide is { } delay)
        {
            _hideTimer.Interval = delay;
            _hideTimer.Start();
        }
    }

    public void HideToast()
    {
        _hideTimer.Stop();
        Badge.BeginAnimation(OpacityProperty, null);
        if (!_closed && IsVisible) Hide();
    }

    private void PlaceBottomRight()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 6;
        Top = area.Bottom - ActualHeight - 6;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _hideTimer.Stop();
        base.OnClosed(e);
    }
}
