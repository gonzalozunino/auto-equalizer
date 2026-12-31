using System.Windows;
using AutoEqualizer.Listening;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;
using Wpf.Ui.Controls;

namespace AutoEqualizer;

/// <summary>The preset editor's comparison: the changes against what was there, on the shared engine.</summary>
public partial class MainWindow
{
    private static readonly QuickWords EditWords = new("Saved", "Your changes",
        "You picked the saved preset. Adjust the bands, or cancel.", "You picked your changes.");
    private static readonly QuickWords NewWords = new("Before", "Your changes",
        "You picked the sound you had. Adjust the bands, or cancel.", "You picked your changes.");

    private QuickCompare? _draftCompare;
    private PreviewThrottle? _draftChanges;
    private bool _nothingToCompare;
    private string _editorHint = "";

    internal QuickCompare? ComparingDraft => _draftCompare;
    internal ComparisonView? DraftSides => CompareSides.Content as ComparisonView;

    private bool IsComparingDraft => _draftCompare is not null;
    private bool IsNewPreset => _editing is null && _editingGenre is null;
    private bool HasDraftChanges => _editorDraft is not null && !_draft.SequenceEqual(_editorDraft.Start);

    private void OnCompareDraft(object sender, RoutedEventArgs e)
    {
        if (IsComparingDraft || !HasDraftChanges || !_controller.CanCalibrate) return;
        var sides = new ComparisonView();
        CompareSides.Content = sides;
        _draftCompare = new QuickCompare(sides, _controller.Compare(needsMusic: false),
            change => _editorDraft is { } draft && _controller.CompareDraft(draft.Start, _draft, change), _controller.EndSuggestion,
            IsNewPreset ? NewWords : EditWords);
        _draftCompare.Changed += RefreshSaveButton;
        // Dragging a band asks for many changes, and each one is written for Equalizer APO.
        _draftChanges = new PreviewThrottle(() => _draftCompare?.Adjust(hear: true));
        for (var i = 0; i < _rails.Count; i++) _rails[i].Mark = _editorDraft!.Start[i];
        SelectedBandBar.Visibility = Visibility.Collapsed;
        EditorFooter.Visibility = Visibility.Collapsed;
        ComparePanel.Visibility = Visibility.Visible;
        _nothingToCompare = false;
        ShowNothingToCompare();
        _draftCompare.Begin();
        RefreshSaveButton();
        sides.SizeChanged += (_, e) =>
        {
            // The votes appear at the bottom. Not while a band is being moved.
            if (e.HeightChanged && !SliderGrid.IsMouseCaptureWithin && !SliderGrid.IsKeyboardFocusWithin) EditorScroll.ScrollToEnd();
        };
        UpdateLayout(); // So it can take the focus.
        UpdateTrackHeight();
        sides.SideB.Focus();
    }

    private void OnStopComparing(object sender, RoutedEventArgs e)
    {
        StopComparingDraft();
        UpdateLayout();
        (CompareButton.IsEnabled ? (UIElement)CompareButton : _sliders[0].Slider).Focus();
    }

    /// <summary>Goes back to hearing the changes live.</summary>
    private void StopComparingDraft()
    {
        if (_draftCompare is not { } compare) return;
        _draftCompare = null;
        _draftChanges?.Cancel();
        _draftChanges = null;
        compare.Changed -= RefreshSaveButton;
        compare.End();
        compare.Dispose();
        CompareSides.Content = null;
        foreach (var rail in _rails) rail.Mark = null;
        ComparePanel.Visibility = Visibility.Collapsed;
        EditorFooter.Visibility = Visibility.Visible;
        SelectedBandBar.Visibility = Visibility.Visible;
        RefreshSaveButton();
        RefreshDraftComparison();
        UpdateTrackHeight();
    }

    /// <summary>The draft changed, or whether it can be compared.</summary>
    private void RefreshDraftComparison()
    {
        var changed = HasDraftChanges;
        EditorUnsavedBadge.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        CompareButton.IsEnabled = changed && _controller.CanCalibrate;
        CompareButton.ToolTip = !changed ? "Move a band first"
            : _state.InCall ? "The equalizer is paused for your call"
            : !_controller.CanCalibrate ? "Set up Equalizer APO to compare" : null;
        EditorHint.Text = !changed ? _editorHint
            : IsNewPreset ? "You hear your changes live. Compare them with the sound you had, at the same loudness."
            : "You hear your changes live. Compare them with the saved preset, at the same loudness.";
        if (_draftCompare is not { } compare) return;
        if (_nothingToCompare == changed)
        {
            _nothingToCompare = !changed;
            ShowNothingToCompare();
            if (!changed)
            {
                _draftChanges!.Cancel();
                compare.Hold();
                return;
            }
        }
        if (changed) _draftChanges!.Request();
    }

    private void ShowNothingToCompare()
    {
        CompareNothing.Visibility = _nothingToCompare ? Visibility.Visible : Visibility.Collapsed;
        CompareSides.Visibility = _nothingToCompare ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RefreshSaveButton() =>
        EditorSaveButton.Appearance = _draftCompare?.Favors ?? true ? ControlAppearance.Primary : ControlAppearance.Secondary;

    private void OnComparisonStateChanged(string? property)
    {
        if (!_isEditorOpen) return;
        switch (property)
        {
            case nameof(AppState.MusicSource) or nameof(AppState.MusicElsewhere):
                _draftCompare?.MusicChanged();
                break;
            // It's about one output, and a call plays without the equalizer.
            case nameof(AppState.Output) or nameof(AppState.ApoState):
            case nameof(AppState.InCall):
                if (property != nameof(AppState.InCall) || _state.InCall) StopComparingDraft();
                RefreshDraftComparison();
                break;
        }
    }
}
