using System.Windows;
using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.SoundDna;

public partial class AssistantWindow
{
    private readonly double[] _basis;
    private readonly Func<double[], bool, bool> _play;
    private readonly PreviewThrottle _preview;
    private SoundSuggestion? _suggestion;
    private bool? _after;
    private bool _closed;
    private int _revision;

    public AssistantWindow(string preset, double[] basis, Func<double[], bool, bool> play)
    {
        _basis = basis;
        _play = play;
        _preview = new PreviewThrottle(Preview);
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SourceLabel.Text = $"Starting from {preset}. Requests stay on this PC. Your original preset stays untouched.";
        Curve.Gains = basis;
        Loaded += (_, _) => Request.Focus();
        Request.TextChanged += (_, _) =>
        {
            _revision++;
            if (_suggestion != null)
            {
                _preview.Cancel();
                if (_after != null) _play(_basis, false);
                _after = null;
                _suggestion = null;
                Result = null;
                Controls.IsEnabled = UseButton.IsEnabled = false;
                Curve.OutputGains = null;
                Notice.Text = "";
            }
            Summary.Text = "Press Suggest to see the changes.";
        };
    }

    public double[]? Result { get; private set; }

    private void OnExample(object sender, RoutedEventArgs e)
    {
        Request.Text = ((Wpf.Ui.Controls.Button)sender).Content.ToString()!;
        OnSuggest(sender, e);
    }

    private async void OnSuggest(object sender, RoutedEventArgs e)
    {
        var request = Request.Text;
        var revision = ++_revision;
        Summary.Text = "Checking your request on this PC…";
        var (suggestion, feedback) = await Task.Run(() =>
        {
            var result = SoundAssistant.Suggest(request, out var message);
            return (result, message);
        });
        if (_closed || revision != _revision) return;
        _suggestion = suggestion;
        if (_suggestion == null)
        {
            Summary.Text = feedback;
            return;
        }
        Summary.Text = _suggestion.Description;
        Controls.IsEnabled = UseButton.IsEnabled = true;
        UpdateCurve();
        if (_after == null) Notice.Text = "Press After to listen.";
    }

    private void UpdateCurve()
    {
        Percent.Text = $"{Strength.Value:0}%";
        Result = _suggestion!.Apply(_basis, Strength.Value / 100);
        Curve.OutputGains = Result;
    }

    private void OnStrength(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suggestion == null) return;
        UpdateCurve();
        if (_after.HasValue) _preview.Request();
    }

    private void OnBefore(object sender, RoutedEventArgs e) { _after = false; _preview.RunNow(); }
    private void OnAfter(object sender, RoutedEventArgs e) { _after = true; _preview.RunNow(); }

    private void Preview()
    {
        if (_closed || Result == null || !_after.HasValue) return;
        Notice.Text = _play(Result, _after.Value)
            ? _after.Value ? "Playing suggestion" : "Playing original"
            : "Preview unavailable. Check the output in Settings.";
    }

    private void OnUse(object sender, RoutedEventArgs e)
    {
        if (_suggestion != null) DialogResult = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _preview.Cancel();
        base.OnClosed(e);
    }
}
