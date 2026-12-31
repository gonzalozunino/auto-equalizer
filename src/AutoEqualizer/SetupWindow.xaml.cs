using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;

namespace AutoEqualizer;

/// <summary>
/// First-run screen of the Store build: install Equalizer APO, restart, allow access once.
/// The GitHub installer bundles APO, so that build never shows it.
/// </summary>
public partial class SetupWindow
{
    private readonly AutoEqController _controller;
    private readonly Settings _settings;
    private readonly DispatcherTimer _poll;
    private ApoSetupStep _step;

    /// <summary>Raised when the user leaves the screen, by finishing or by "Set up later".</summary>
    public event EventHandler? Finished;

    public SetupWindow(AutoEqController controller, Settings settings)
    {
        _controller = controller;
        _settings = settings;
        ThemeManager.EnsureResources();
        InitializeComponent();

        // While waiting for the APO installer, look again every couple of seconds.
        _poll = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) =>
        {
            if (_step != ApoSetupStep.Install) return;
            _controller.CheckApo();
            Refresh();
        }, Dispatcher);
        ThemeManager.Changed += OnThemeChanged;
        Closed += (_, _) =>
        {
            _poll.Stop();
            ThemeManager.Changed -= OnThemeChanged;
        };
        Refresh();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Refresh();

    public static ApoSetupStep CurrentStep(AutoEqController controller) => controller.Apo.SetupStep;

    private void Refresh()
    {
        _step = CurrentStep(_controller);
        Steps.Children.Clear();
        AddStep(ApoSetupStep.Install, "Install Equalizer APO",
            "Download it from its official page and run it. When it shows a list of devices, tick the speakers or headphones you listen on.",
            "Download Equalizer APO", "Waiting for Equalizer APO… this updates by itself", OnDownload);
        AddStep(ApoSetupStep.Restart, "Restart Windows",
            "Equalizer APO starts working after a restart. AutoEqualizer reopens and carries on from here.",
            "Restart now", "Equalizer APO found. Save your work first.", OnRestart);
        AddStep(ApoSetupStep.Access, "Allow AutoEqualizer to change the EQ",
            "Windows asks for administrator permission once, so AutoEqualizer can write Equalizer APO's settings. Your current settings are backed up.",
            "Allow access", "Windows will show a permission prompt", OnAllow);

        var done = _step == ApoSetupStep.Done;
        Footer.Text = done ? "All set. Press play in Spotify." : "Until then, AutoEqualizer shows genres but can't change the sound.";
        SkipButton.Content = done ? "Start listening" : "Set up later";
        SkipButton.Appearance = done ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
        if (done) _settings.SetupPending = false;
        _poll.IsEnabled = _step == ApoSetupStep.Install;
    }

    private void AddStep(ApoSetupStep step, string title, string text, string action, string note, RoutedEventHandler onAction)
    {
        var isDone = _step > step;
        var isCurrent = _step == step;
        var p = ThemeManager.Current;
        var muted = ThemeManager.FrozenBrush(p.Muted);

        var mark = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), VerticalAlignment = VerticalAlignment.Top,
            Background = isDone ? Brush("#1F6E43") : isCurrent ? ThemeManager.FrozenBrush(p.Accent) : ThemeManager.FrozenBrush(p.TrackBg),
            Child = new TextBlock
            {
                Text = isDone ? "✓" : ((int)step + 1).ToString(), FontWeight = FontWeights.Bold, FontSize = 14,
                Foreground = isDone ? Brushes.White : isCurrent ? ThemeManager.FrozenBrush(p.OnAccent) : ThemeManager.FrozenBrush(p.Ink),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var body = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        body.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = ThemeManager.FrozenBrush(p.Ink) });
        body.Children.Add(new TextBlock
        {
            Text = text, FontSize = 13, LineHeight = 20, Margin = new Thickness(0, 4, 0, 0),
            TextWrapping = TextWrapping.Wrap, Foreground = muted,
        });

        if (isCurrent)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            var button = new Wpf.Ui.Controls.Button { Content = action, Appearance = Wpf.Ui.Controls.ControlAppearance.Primary };
            button.Click += onAction;
            row.Children.Add(button);
            if (step == ApoSetupStep.Install) row.Children.Add(Spinner());
            row.Children.Add(new TextBlock
            {
                Text = note, FontSize = 12.5, Foreground = muted, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(step == ApoSetupStep.Install ? 8 : 14, 0, 0, 0),
            });
            body.Children.Add(row);
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(mark);
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);

        Steps.Children.Add(new Border
        {
            Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(18, 16, 18, 16), CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Background = ThemeManager.FrozenBrush(isCurrent ? p.Elevated : p.Surface),
            BorderBrush = ThemeManager.FrozenBrush(isCurrent ? p.AccentBorder : p.Line),
            Opacity = isDone || isCurrent ? 1 : 0.65,
            Child = grid,
        });
    }

    private static FrameworkElement Spinner()
    {
        var arc = new Ellipse
        {
            Width = 12, Height = 12, StrokeThickness = 2, Margin = new Thickness(14, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Stroke = new LinearGradientBrush(ThemeManager.ToMediaColor(ThemeManager.Current.Accent), Colors.Transparent, 90),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(),
        };
        if (ThemeManager.CurrentMotion.AllowsCurveTransitions)
            arc.RenderTransform.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
        return arc;
    }

    private void OnDownload(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(ApoService.DownloadUrl) { UseShellExecute = true });

    private void OnRestart(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(this, "Restart Windows now? Save your work in other apps first.",
                "AutoEqualizer", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _settings.SetupPending = true; // The Store startup task reopens the app at sign-in, straight to this screen.
        _settings.Save();
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            System.Windows.MessageBox.Show(this, "Couldn't restart Windows. Restart manually to finish setup.", "AutoEqualizer");
        }
    }

    private void OnAllow(object sender, RoutedEventArgs e)
    {
        _controller.FixApoPermissions();
        Refresh();
    }

    private void OnSkip(object sender, RoutedEventArgs e)
    {
        _settings.SetupPending = false;
        _settings.Save();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        Finished?.Invoke(this, EventArgs.Empty);
    }

    private static SolidColorBrush Brush(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
}
