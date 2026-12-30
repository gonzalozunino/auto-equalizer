using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization.Learning;
using static AutoEqualizer.SoundDna.Learning.LearningControls;

namespace AutoEqualizer.SoundDna.Learning;

/// <summary>The Settings section about how strong the user takes Sound Assistant's suggestions. Set <see cref="Model"/>; it does the rest.</summary>
public partial class UsualSettings
{
    /// <summary>Narrower than this, "Only Rock / All genres" goes under the text.</summary>
    private const double WideWidth = 480;

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool),
        typeof(UsualSettings), new PropertyMetadata(false));

    private UsualStrengths? _model;
    private bool _refreshing;

    public UsualSettings()
    {
        InitializeComponent();
        PreviewKeyDown += IgnoreHeldEnter;
        SizeChanged += (_, _) => IsNarrow = ActualWidth < WideWidth;
        Refresh();
    }

    public UsualStrengths? Model
    {
        get => _model;
        set
        {
            if (_model is not null) _model.Changed -= OnChanged;
            _model = value;
            if (_model is not null) _model.Changed += OnChanged;
            Refresh();
        }
    }

    /// <summary>Set by the control itself from its width.</summary>
    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        private set => SetValue(IsNarrowProperty, value);
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        var hadFocus = IsKeyboardFocusWithin;
        var focused = Keyboard.FocusedElement as FrameworkElement;
        var (row, part) = (focused?.DataContext as UsualRow, focused?.Name);

        var (readable, on, output) = (_model is not { Readable: false }, _model is { Enabled: true }, _model?.Output is not null);
        var usual = _model?.Usual ?? [];
        _refreshing = true;
        Toggle.IsChecked = on;
        Toggle.IsEnabled = _model is not null && readable;
        StartOverButton.Visibility = Show(!readable);
        StateText.Text = !readable ? "What was learned can’t be read, so it isn’t used. Starting over erases it for good, on every output."
            : !on ? usual.Count == 0 ? "" : "Off. What it learned is kept but not used."
            : !output ? "Connect speakers or headphones to see what it learned on them."
            : usual.Count == 0 ? $"Nothing learned yet on {_model!.OutputName}." : $"On {_model!.OutputName}:";
        StateText.Visibility = Show(StateText.Text.Length > 0);

        // New rows even if nothing changed: a click that couldn't be saved left the wrong option on.
        Rows.ItemsSource = on ? usual.Select(u => new UsualRow(u)).ToArray() : [];
        Rows.Visibility = Show(on && usual.Count > 0);
        Footer.Visibility = Show(on || _model is { HasChoices: true });
        Footer.Margin = new Thickness(0, on && usual.Count > 0 ? 0 : 12, 0, 0);
        ForgetAllButton.Visibility = Show(_model is { HasChoices: true });

        var notice = _model?.Notice;
        Notice.Visibility = Show(notice is not null);
        UndoButton.Visibility = Show(notice is { CanUndo: true });
        NoticeText.SetResourceReference(TextBlock.ForegroundProperty, notice is { IsError: true } ? "Amber" : "Hint");
        NoticeText.Text = notice?.Text ?? "";
        Announce(NoticeText, NoticeText.Text);
        _refreshing = false;

        if (hadFocus) RestoreFocus(row, part);
    }

    /// <summary>Back to the same control of the same row, or to what took its place.</summary>
    private void RestoreFocus(UsualRow? row, string? part)
    {
        if (row is not null && part is not null)
        {
            UpdateLayout(); // Makes the new rows.
            if (Rows.Items.OfType<UsualRow>().FirstOrDefault(r => r.IsSameAs(row)) is { } same
                && Rows.ItemContainerGenerator.ContainerFromItem(same) is ContentPresenter container
                && Rows.ItemTemplate.FindName(part, container) is UIElement control && control.Focus()) return;
        }
        if (!FocusWasLost()) return;
        if (UndoButton.IsVisible) UndoButton.Focus();
        else if (Toggle.IsEnabled) Toggle.Focus();
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (_refreshing) return;
        _model?.SetEnabled(Toggle.IsChecked == true);
    }

    // Screen readers check an option without clicking it. It also runs when a new row shows its option, which is no change.
    private void OnScope(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { DataContext: UsualRow row } option) return;
        var scope = option.Name == "OnlyOption" ? LearningScope.ThisGenre : LearningScope.AllGenres;
        if (scope != row.Usual.Scope) _model?.SetScope(row.Usual, scope);
    }

    private void OnForget(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: UsualRow row }) _model?.Remove(row.Usual);
    }

    private void OnForgetAll(object sender, RoutedEventArgs e) => _model?.ForgetAll();
    private void OnStartOver(object sender, RoutedEventArgs e) => _model?.StartOver();
    private void OnUndo(object sender, RoutedEventArgs e) => _model?.Undo();
}

/// <summary>What one row shows.</summary>
internal sealed record UsualRow(UsualStrength Usual)
{
    private string Genre => Usual.Genre.DisplayName();

    public string Title => Usual.Change;
    public string Detail => $"starts at {Usual.Percent}% · from {Usual.Choices} choices in {Genre}";
    public string OnlyText => $"Only {Genre}";
    public bool IsOnly => Usual.Scope == LearningScope.ThisGenre;
    public bool IsAll => !IsOnly;

    // For screen readers, which reach the buttons without the text beside them.
    public string OnlyName => $"Only {Genre}, for {Usual.Change}";
    public string AllName => $"All genres, for {Usual.Change} learned from {Genre}";
    public string ForgetName => $"Forget {Usual.Change} in {Genre}";

    public bool IsSameAs(UsualRow other) => Usual.Change == other.Usual.Change && Usual.Genre == other.Usual.Genre;
}
