using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization.Learning;
using AutoEqualizer.SoundDna.Learning;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class LearningCardTests(WpfThread wpf)
{
    [Fact]
    public Task It_takes_no_room_until_there_is_a_question() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await h.Learn(Genre.Rock, bass: 2, times: 2);
        Assert.False(h.Card.IsVisible);
        Assert.Equal(0, h.Body.RowDefinitions[2].ActualHeight);

        await h.Learn(Genre.Rock, bass: 2, times: 1);
        Assert.True(h.Card.IsVisible);
        Assert.Equal("You seem to enjoy more bass in Rock. Apply it to other genres too?", AutomationProperties.GetName(h.InCard<TextBlock>("Message")));
        Assert.Equal("Only Rock", h.InCard<Button>("OnlyButton").Content);
        Assert.False(h.InCard<TextBlock>("NoticeText").IsVisible);
        Assert.True(LearningChecks.Icon(h.Card, SymbolRegular.Sparkle20).IsVisible);
    }));

    [Fact]
    public Task It_never_takes_the_focus() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await h.Learn(Genre.Rock, bass: 2);
        Assert.True(h.Outside.IsKeyboardFocused);
        h.Model.Answer(LearningScope.AllGenres); // For example answered by an accessibility tool.
        await TestDialog.Idle();
        Assert.True(h.Outside.IsKeyboardFocused);
        h.Model.Hide();
        await TestDialog.Idle();
        Assert.True(h.Outside.IsKeyboardFocused);
        Assert.False(h.Card.IsVisible);
    }));

    [Theory]
    [InlineData("OnlyButton", "More bass stays in Rock only.")]
    [InlineData("AllButton", "More bass now applies to all genres.")]
    [InlineData("DismissButton", "OK, only in Rock for now. You can change it in Settings.")]
    public Task Every_answer_is_reported_and_can_be_undone(string button, string text) => wpf.Run(() => LearningHost.Show(async h =>
    {
        await h.Learn(Genre.Rock, bass: 2);
        await h.Click(h.InCard<Button>(button));
        Assert.False(h.InCard<Button>(button).IsVisible);
        Assert.Equal(text, h.InCard<TextBlock>("NoticeText").Text);
        var learned = Assert.Single(h.Model.Preferences);
        Assert.Equal((button != "DismissButton", button == "AllButton" ? LearningScope.AllGenres : LearningScope.ThisGenre), (learned.Confirmed, learned.Scope));

        await h.Click(h.InCard<Button>("UndoButton"));
        Assert.True(h.InCard<Button>(button).IsVisible);
        Assert.False(Assert.Single(h.Model.Preferences).Confirmed);
    }));

    [Fact]
    public Task It_works_from_the_keyboard() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await h.Learn(Genre.Rock, bass: 2);
        h.InSettings<Button>("ForgetAllButton").Focus(); // The last stop before the card.
        foreach (var name in new[] { "OnlyButton", "AllButton", "DismissButton" })
        {
            await h.Press(Key.Tab);
            Assert.Equal(name, LearningHost.Focused);
        }
        await h.Press(Key.Space);
        Assert.Equal("UndoButton", LearningHost.Focused);
        await h.Press(Key.Enter);
        Assert.Equal("OnlyButton", LearningHost.Focused);

        await h.Press(Key.Enter, times: 5); // Held: it must not go on to press Undo.
        Assert.Equal("UndoButton", LearningHost.Focused);
        Assert.True(Assert.Single(h.Model.Preferences).Confirmed);
    }));

    [Fact]
    public Task An_answer_that_cannot_be_saved_leaves_the_question_and_the_focus() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await h.Learn(Genre.Rock, bass: 2);
        h.BlockStorage();
        h.InCard<Button>("AllButton").Focus();
        await h.Press(Key.Enter);
        Assert.Equal("Couldn't save your answer. Try again.", h.InCard<TextBlock>("ErrorText").Text);
        Assert.True(h.InCard<TextBlock>("ErrorText").IsVisible);
        Assert.False(h.InCard<Button>("UndoButton").IsVisible);
        Assert.Equal("AllButton", LearningHost.Focused);
    }));

    public static TheoryData<double, double> Sizes => new()
    {
        { 800, 1 }, { 800, 1.25 }, { 800, 1.5 }, { 680, 1 }, { 680, 1.25 }, { 680, 1.5 }, { 400, 1 }, { 400, 1.25 }, { 400, 1.5 },
    };

    [Theory]
    [MemberData(nameof(Sizes))]
    public Task The_longest_question_fits(double width, double scaling) => wpf.Run(() => LearningHost.Show(async h =>
    {
        LearningChecks.Resize(h.Window, width, scaling);
        await h.Learn(Genre.RnB, bass: -2, mids: 2, treble: 2);
        LearningChecks.EverythingFits(h.Card);
        await h.Click(h.InCard<Button>("DismissButton"));
        LearningChecks.EverythingFits(h.Card);
    }));

    /// <summary>The card under the result of the listening test: its Before, After and intensity stay in view and keep working.</summary>
    [Theory]
    [InlineData(640, 700)]
    [InlineData(480, 400)]
    public Task It_leaves_the_intensity_and_the_comparison_usable(double width, double height) => wpf.Run(() => LearningHost.Show(h =>
        TestDialog.Show(async d =>
        {
            await d.GoToResult();
            (d.Window.Width, d.Window.Height) = (width, height);
            h.Body.Children.Remove(h.Card);
            var root = Assert.IsType<Grid>(d.Window.Content);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(h.Card, root.RowDefinitions.Count - 1);
            root.Children.Add(h.Card);

            d.Slider.Focus();
            await h.Learn(Genre.Rock, bass: 2);
            Assert.True(h.Card.IsVisible);
            Assert.True(d.Slider.IsKeyboardFocused);
            LearningChecks.EverythingFits(h.Card);

            await d.Click("BeforeButton");
            Assert.False(d.Previews[^1].After);
            await d.Click("AfterButton");
            d.Slider.Focus();
            await TestDialog.Idle();
            Assert.True(d.Slider.IsKeyboardFocused);
            await d.Press(Key.Left);
            Assert.Equal(99, d.Slider.Value);
            await TestDialog.Until(() => d.Previews[^1].Intensity == 0.99, "intensity preview after left arrow");
            Assert.Equal(0.99, d.Previews[^1].Intensity);
            Assert.NotNull(h.Model.Suggestion); // Comparing answers nothing.

            var calls = d.Calls.Count;
            await h.Click(h.InCard<Button>("AllButton"));
            Assert.Equal(calls, d.Calls.Count); // And answering plays nothing by itself.
            Assert.Equal(99, d.Slider.Value);

            foreach (var control in new FrameworkElement[] { d.Slider, d.Find<Button>("BeforeButton"), d.Find<Button>("SaveButton") })
            {
                control.BringIntoView();
                await TestDialog.Idle();
                Assert.False(LearningChecks.Area(control, root).IntersectsWith(LearningChecks.Area(h.Card, root)), $"The card covers {control.Name}.");
            }
        })));
}

internal static class LearningChecks
{
    /// <summary>
    /// A window of that size on a screen with that scaling. It changes the DPI WPF lays out and measures text for, not the
    /// real screen's.
    /// </summary>
    public static void Resize(Window window, double width, double scaling)
    {
        window.Width = width;
        System.Windows.Media.VisualTreeHelper.SetRootDpi(window, new DpiScale(scaling, scaling));
        window.UpdateLayout();
    }

    public static Rect Area(FrameworkElement element, FrameworkElement within) =>
        element.TransformToAncestor(within).TransformBounds(new Rect(element.RenderSize));

    /// <summary>Nothing visible is cut, wider than the control or on top of a button, and every button has a name.</summary>
    public static void EverythingFits(FrameworkElement control)
    {
        control.UpdateLayout();
        var parts = TestDialog.Descendants(control).OfType<FrameworkElement>().Where(e => e.IsVisible && e.ActualWidth > 0).ToArray();
        var bounds = new Rect(control.RenderSize);
        bounds.Inflate(0.5, 0.5);
        var texts = parts.OfType<TextBlock>().ToArray();
        var buttons = parts.OfType<System.Windows.Controls.Primitives.ButtonBase>().ToArray();
        Assert.NotEmpty(texts);
        Assert.NotEmpty(buttons);
        foreach (var part in texts.Concat<FrameworkElement>(buttons))
        {
            Assert.True(bounds.Contains(Area(part, control)), $"{Describe(part)} at {Area(part, control)} is outside {bounds}.");
            Assert.True(IsWhole(part), $"{Describe(part)} is cut.");
        }
        foreach (var button in buttons)
        {
            Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(button).GetName()), $"{button.Name} has no name.");
            foreach (var other in texts.Where(t => !button.IsAncestorOf(t)).Concat<FrameworkElement>(buttons.Where(b => b != button)))
            {
                var shared = Rect.Intersect(Area(button, control), Area(other, control));
                Assert.True(shared.IsEmpty || shared.Width < 1 || shared.Height < 1, $"{Describe(other)} is on top of {Describe(button)}.");
            }
        }
    }

    public static SymbolIcon Icon(FrameworkElement control, SymbolRegular symbol) =>
        TestDialog.Descendants(control).OfType<SymbolIcon>().Single(icon => icon.Symbol == symbol);

    private static bool IsWhole(FrameworkElement element) =>
        System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(element) is null;

    private static string Describe(FrameworkElement element) => element is TextBlock text ? $"\"{text.Text}\" {text.Name}" : element.Name;
}
