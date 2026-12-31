using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization.Learning;
using static AutoEqualizer.SoundDna.Learning.LearningControls;

namespace AutoEqualizer.SoundDna.Learning;

/// <summary>
/// The Settings section for one output: a switch, what was learned with where it applies, and how to forget it. It grows
/// with its content, so put it where Settings already scrolls. Set <see cref="Model"/>; it does the rest.
/// </summary>
public partial class LearningSettings
{
    /// <summary>Narrower than this, "Only Rock / All genres" goes under the text.</summary>
    private const double WideWidth = 480;

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(nameof(Model), typeof(LearningModel),
        typeof(LearningSettings), new PropertyMetadata(null, (d, e) => ((LearningSettings)d).OnModelChanged(e)));

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool),
        typeof(LearningSettings), new PropertyMetadata(false));

    private static Brush Normal => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Muted);
    private static Brush Amber => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.WarnInk);
    private bool _subscribedTheme;

    public LearningSettings()
    {
        InitializeComponent();
        PreviewKeyDown += IgnoreHeldEnter;
        SizeChanged += (_, _) => IsNarrow = ActualWidth < WideWidth;
        Loaded += (_, _) =>
        {
            if (_subscribedTheme) return;
            _subscribedTheme = true;
            Themes.ThemeManager.Changed += OnThemeChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (!_subscribedTheme) return;
            _subscribedTheme = false;
            Themes.ThemeManager.Changed -= OnThemeChanged;
        };
        Refresh();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Refresh();

    public LearningModel? Model
    {
        get => (LearningModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    /// <summary>Set by the control itself from its width.</summary>
    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        private set => SetValue(IsNarrowProperty, value);
    }

    private void OnModelChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is LearningModel old) old.Changed -= OnChanged;
        if (e.NewValue is LearningModel model) model.Changed += OnChanged;
        Refresh();
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        var hadFocus = IsKeyboardFocusWithin;
        var focused = Keyboard.FocusedElement as FrameworkElement;
        var row = focused?.DataContext as LearningRow;
        var option = focused?.Name;

        var model = Model;
        var learned = model?.Preferences ?? [];
        var (hasOutput, readable, on) = (model is { HasOutput: true }, model is not { Readable: false }, model is { Enabled: true });

        OutputText.Text = model?.OutputName ?? "";
        Explanation.Visibility = Show(hasOutput);
        Toggle.IsChecked = on;
        Toggle.IsEnabled = hasOutput && readable;
        Repair.Visibility = Show(hasOutput && !readable);

        StateText.Text = !hasOutput ? "Connect speakers or headphones to use this."
            : !readable ? "What was learned here can't be read, so it isn't used. Starting over erases it for good."
            : on ? learned.Count == 0 ? "Nothing learned yet." : ""
            : learned.Count == 0 ? ""
            : $"Off. {learned.Count} learned {(learned.Count == 1 ? "preference is" : "preferences are")} kept but not used, and you won't be asked anything.";
        StateText.Foreground = hasOutput && !readable ? Amber : Normal;
        StateText.Visibility = Show(StateText.Text.Length > 0);

        var rows = on ? learned.Select(p => new LearningRow(p)).ToArray() : [];
        if (!rows.SequenceEqual(Rows.Items.OfType<LearningRow>())) Rows.ItemsSource = rows;
        else foreach (var shown in rows) ResetScope(shown); // A click that couldn't be saved.
        Rows.Visibility = Show(rows.Length > 0);
        Footer.Visibility = Show(learned.Count > 0);
        Footer.Margin = new Thickness(0, rows.Length > 0 ? 0 : 12, 0, 0);

        var notice = model?.SettingsNotice;
        Notice.Visibility = Show(notice is not null);
        UndoButton.Visibility = Show(notice is { CanUndo: true });
        NoticeText.Foreground = notice is { IsError: true } ? Amber : Normal;
        NoticeText.Text = notice?.Text ?? "";
        Announce(NoticeText, NoticeText.Text);

        if (hadFocus) RestoreFocus(row, option);
    }

    /// <summary>Back to the same control of the same row, or to what took its place.</summary>
    private void RestoreFocus(LearningRow? row, string? option)
    {
        if (row is not null && option is not null)
        {
            var same = Rows.Items.OfType<LearningRow>().FirstOrDefault(r => r.IsSameAs(row));
            UpdateLayout(); // Makes the new rows.
            if (same is not null && Part<UIElement>(same, option) is { } control && control.Focus()) return;
        }
        if (!FocusWasLost()) return;
        if (UndoButton.IsVisible) UndoButton.Focus();
        else if (Toggle.IsEnabled) Toggle.Focus();
        else if (RetryButton.IsVisible) RetryButton.Focus();
    }

    private void ResetScope(LearningRow row)
    {
        if (Part<RadioButton>(row, "OnlyOption") is { } only) only.SetCurrentValue(RadioButton.IsCheckedProperty, row.IsOnly);
        if (Part<RadioButton>(row, "AllOption") is { } all) all.SetCurrentValue(RadioButton.IsCheckedProperty, row.IsAll);
    }

    private T? Part<T>(LearningRow row, string name) where T : class
    {
        if (Rows.ItemContainerGenerator.ContainerFromItem(row) is not ContentPresenter container) return null;
        container.ApplyTemplate(); // A row that hasn't been laid out yet has no parts.
        return Rows.ItemTemplate.FindName(name, container) as T;
    }

    // Screen readers check a switch or an option without clicking it, so Checked is what counts. It also runs when the
    // control itself shows a new state, which is no change then.

    private void OnToggle(object sender, RoutedEventArgs e) => Model?.SetEnabled(Toggle.IsChecked == true);

    private void OnScopeChecked(object sender, RoutedEventArgs e) => SetScope(sender, confirm: false);

    /// <summary>Clicking the option that is already checked confirms it.</summary>
    private void OnScopeClick(object sender, RoutedEventArgs e) => SetScope(sender, confirm: true);

    private void SetScope(object sender, bool confirm)
    {
        if (sender is not RadioButton { DataContext: LearningRow row } option) return; // Its row is gone.
        var scope = option.Name == "OnlyOption" ? LearningScope.ThisGenre : LearningScope.AllGenres;
        if (scope == row.Preference.Scope == confirm) Model?.SetScope(row.Preference, scope);
    }

    private void OnForget(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LearningRow row }) Model?.Remove(row.Preference);
    }

    private void OnForgetAll(object sender, RoutedEventArgs e) => Model?.ForgetAll();

    private void OnRetry(object sender, RoutedEventArgs e) => Model?.Retry();

    private void OnUndo(object sender, RoutedEventArgs e) => Model?.Undo();
}

/// <summary>What one row shows. Two rows can be about the same genre and region, one for each direction.</summary>
internal sealed record LearningRow(LearnedPreference Preference)
{
    private string Tone => ToneText.Describe(Preference.Tone);
    private string Genre => Preference.Genre.DisplayName();

    public string Title => ToneText.Capital(Tone);
    public string Detail => ToneText.Detail(Preference);
    public string OnlyText => $"Only {Genre}";
    public bool IsOnly => Preference.Scope == LearningScope.ThisGenre;
    public bool IsAll => !IsOnly;

    // For screen readers, which reach the buttons without the text beside them.
    public string OnlyName => $"Only {Genre}, for {Tone}";
    public string AllName => $"All genres, for {Tone} learned from {Genre}";
    public string ForgetName => $"Forget {Tone} in {Genre}";

    public bool IsSameAs(LearningRow other) => Preference.Genre == other.Preference.Genre && Preference.Tone == other.Preference.Tone;
}
