using System.Windows;
using System.Windows.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization.Learning;
using static AutoEqualizer.SoundDna.Learning.LearningControls;

namespace AutoEqualizer.SoundDna.Learning;

/// <summary>
/// Asks whether something learned in one genre applies to all of them, then says what happened, with Undo. It takes no room
/// while there is nothing to say, never takes the focus and blocks nothing. Set <see cref="Model"/>; it does the rest.
/// </summary>
public partial class LearningCard
{
    /// <summary>Narrower than this, the answers go under the question.</summary>
    private const double WideWidth = 560;

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(nameof(Model), typeof(LearningModel),
        typeof(LearningCard), new PropertyMetadata(null, (d, e) => ((LearningCard)d).OnModelChanged(e)));

    public LearningCard()
    {
        InitializeComponent();
        PreviewKeyDown += IgnoreHeldEnter;
        SizeChanged += (_, _) => Arrange();
    }

    public LearningModel? Model
    {
        get => (LearningModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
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
        var asked = Model?.Suggestion;
        var notice = Model?.CardNotice;

        Visibility = Show(asked is not null || notice is not null);
        Card.Visibility = Show(asked is not null);
        Notice.Visibility = Show(asked is null && notice is not null);
        ErrorText.Visibility = Show(asked is not null && notice is not null);
        UndoButton.Visibility = Show(notice is { CanUndo: true });

        if (asked is not null)
        {
            MessageText.Text = asked.Text;
            MessageQuestion.Text = asked.Question;
            OnlyButton.Content = $"Only {asked.Genre.DisplayName()}";
        }
        ErrorText.Text = NoticeText.Text = notice?.Text ?? "";
        Announce(Message, asked is null ? "" : $"{asked.Text} {asked.Question}");
        Announce(ErrorText, asked is null ? "" : ErrorText.Text);
        Announce(NoticeText, asked is null ? NoticeText.Text : "");

        // What had the focus may be gone: go on from what took its place. If the focus was elsewhere, leave it there.
        if (!hadFocus || !FocusWasLost()) return;
        if (asked is not null) OnlyButton.Focus();
        else if (UndoButton.IsVisible) UndoButton.Focus();
    }

    private void Arrange()
    {
        var wide = ActualWidth >= WideWidth;
        Grid.SetRow(Answers, wide ? 0 : 1);
        Grid.SetColumn(Answers, wide ? 2 : 1);
        Grid.SetColumnSpan(Answers, wide ? 1 : 3);
        Answers.Margin = wide ? default : new Thickness(12, 10, 0, 0);
    }

    private void OnOnly(object sender, RoutedEventArgs e) => Model?.Answer(LearningScope.ThisGenre);

    private void OnAll(object sender, RoutedEventArgs e) => Model?.Answer(LearningScope.AllGenres);

    private void OnDismiss(object sender, RoutedEventArgs e) => Model?.Dismiss();

    private void OnUndo(object sender, RoutedEventArgs e) => Model?.Undo();
}
