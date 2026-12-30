using System.ComponentModel;
using System.Windows;
using AutoEqualizer.Blind;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Services;

namespace AutoEqualizer;

public partial class MainWindow
{
    private void RefreshEasingTest()
    {
        var (test, can) = (_state.EasingTest, _state.CanEaseAutomatically);
        EaseAutomaticallyToggle.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        var done = $"{test.Done} {(test.Done == 1 ? "song" : "songs")} done.";
        EasingTestInfo.Text = test.Verdict switch
        {
            Verdict.Change => "You preferred the eased sound in your blind test.",
            Verdict.Original => "You preferred the presets as they are in your blind test, so it keeps asking.",
            Verdict.NoDifference => "You heard no clear difference in your blind test, so it keeps asking.",
            Verdict.NoPreference => "You had no clear preference in your blind test, so it keeps asking.",
            _ when can => $"You preferred the eased sound in your last blind test.{(test.Done > 0 ? $" New one: {done}" : "")}",
            _ => $"Unlocks if you prefer the eased sound in a blind test, one round per song.{(test.Done > 0 ? $" {done}" : "")}",
        };
        EasingTestButton.Content = test.IsOver ? "See result" : test.Done > 0 ? "Continue test" : can ? "Test again" : "Start test";
        EasingTestButton.IsEnabled = _state.ListenToSongs && _controller.CanCalibrate;
    }

    private void OnEasingTest(object sender, RoutedEventArgs e) => OpenEasingTest();

    private void OpenEasingTest()
    {
        if (!_controller.CanCalibrate || _controller.QuickVoiceActive) return;
        if (_dnaChanges.Cancel()) ApplyDnaControls();
        var dialog = new BlindTestWindow(_state, _controller) { Owner = this };
        void OnChanged(object? source, PropertyChangedEventArgs args)
        {
            // A round is about one output, and a call plays without the equalizer.
            if (args.PropertyName is nameof(AppState.Output) or nameof(AppState.ApoState) || (args.PropertyName == nameof(AppState.InCall) && _state.InCall)) dialog.Close();
        }
        _controller.AssistantOpen = true;
        _state.PropertyChanged += OnChanged;
        try { dialog.ShowDialog(); }
        finally
        {
            _controller.AssistantOpen = false;
            _state.PropertyChanged -= OnChanged;
        }
    }
}
