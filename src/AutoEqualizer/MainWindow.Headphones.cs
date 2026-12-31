using System.ComponentModel;
using System.Windows;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Headphones;
using AutoEqualizer.Services;

namespace AutoEqualizer;

public partial class MainWindow
{
    private bool _syncingHeadphones;

    private void RefreshHeadphones()
    {
        // The setup banner takes the same place, and it comes first. The offer waits while a preset is edited: it opens a comparison too.
        var can = _controller.CanCorrectHeadphones;
        var bannerVis = _state.HeadphoneOffer is not null && can && !_state.ApoNeedsAttention && !_isEditorOpen ? Visibility.Visible : Visibility.Collapsed;
        var bannerChanged = HeadphoneBanner.Visibility != bannerVis;
        HeadphoneBanner.Visibility = bannerVis;
        HeadphoneBannerTitle.Text = $"{_state.HeadphoneOffer?.Name} connected";
        if (bannerChanged && IsLoaded) UpdateLayoutMode();

        var setting = _state.Headphones;
        HeadphonesInfo.Text = setting is null
            ? _state.HeadphoneOffer is { } offer ? $"There’s one measured for {offer.Name}." : "Fixes what your headphones add or miss. Find your model, or import filters."
            : $"{setting.Correction.Name}, {(setting.Enabled ? $"at {setting.Amount * 100:0}%" : "off")}";
        HeadphonesButton.Content = setting is null ? "Choose" : "Adjust";
        HeadphonesButton.IsEnabled = HeadphonesToggle.IsEnabled = can;
        HeadphonesToggle.Visibility = setting is null ? Visibility.Collapsed : Visibility.Visible;
        _syncingHeadphones = true;
        HeadphonesToggle.IsChecked = setting?.Enabled == true;
        _syncingHeadphones = false;
    }

    private void OnHeadphonesLater(object sender, RoutedEventArgs e) => _controller.DeclineHeadphones();

    private void OnHeadphonesToggle(object sender, RoutedEventArgs e)
    {
        if (_syncingHeadphones || _state.Headphones is not { } setting) return;
        _controller.SetHeadphones(setting with { Enabled = HeadphonesToggle.IsChecked == true });
        RefreshHeadphones(); // Also undo a change that couldn't be saved.
    }

    private void OnHeadphones(object sender, RoutedEventArgs e)
    {
        if (!_controller.CanCorrectHeadphones || _controller.QuickVoiceActive) return;
        if (_dnaChanges.Cancel()) ApplyDnaControls();
        var match = HeadphoneCatalog.Default.Match(_state.Output.Name);
        var dialog = new HeadphonesWindow(_state, _controller, match) { Owner = this };
        void OnChanged(object? source, PropertyChangedEventArgs args)
        {
            // It's about one output, and a call plays without corrections.
            if (args.PropertyName is nameof(AppState.Output) or nameof(AppState.ApoState) || (args.PropertyName == nameof(AppState.InCall) && _state.InCall)) dialog.Close();
        }
        _controller.AssistantOpen = true;
        _state.PropertyChanged += OnChanged;
        try { dialog.ShowDialog(); }
        finally
        {
            _controller.AssistantOpen = false;
            _state.PropertyChanged -= OnChanged;
            _controller.EndSuggestion();
        }
        if (dialog.OpenMySound && _controller.CanCalibrate) OnCalibrate(sender, e);
    }
}
