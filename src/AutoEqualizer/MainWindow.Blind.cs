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
        EasingTestInfo.Text = (can, test) switch
        {
            (true, { IsOver: true }) => $"The eased sound won {test.Won} of {BlindTest.Rounds} in your blind test.",
            (true, { Done: 0 }) => "The eased sound won your last blind test.",
            (true, _) => $"The eased sound won your last blind test. New one: {test.Done} of {BlindTest.Rounds} songs done.",
            (_, { IsOver: true }) => $"The eased sound won {test.Won} of {BlindTest.Rounds} in your blind test. It needs {BlindTest.Needed}, so it keeps asking.",
            _ => $"Unlocks when the eased sound wins {BlindTest.Needed} of {BlindTest.Rounds} songs in your blind test.{(test.Done > 0 ? $" {test.Done} done." : "")}",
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
