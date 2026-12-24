using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static AutoEqualizer.SoundDna.Tests.TestDialog;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class KeyboardAndLayoutTests(WpfThread wpf)
{
    private const string LongName =
        "Headphones (Sony WH-1000XM5 Hands-Free AG Audio Stereo, connected through USB Bluetooth Adapter in Living Room Dock 2)";

    [Fact]
    public Task The_whole_test_works_from_the_keyboard() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.Press(Key.Enter); // Start has the focus.
            for (var round = 1; round <= 12; round++)
            {
                Assert.Equal($"Round {round} · Up to 12", d.Text("RoundHeading"));
                await PressOn(d, "ListenA", Key.Space);
                await d.Press(Key.Tab);
                await PressOn(d, "ListenB", Key.Space);
                await d.Press(Key.Tab);
                await PressOn(d, "VoteA", Key.Enter);
            }
            Assert.True(d.Shows("ResultStep"));
            Assert.Equal(24, d.Auditions.Count);

            await d.Press(Key.Tab);
            await PressOn(d, "BeforeButton", Key.Space);
            Assert.False(d.Previews[^1].After);
            await d.Press(Key.Tab);
            await PressOn(d, "AfterButton", Key.Space);
            Assert.True(d.Previews[^1].After);
            await d.Press(Key.Tab);
            await PressOn(d, "Intensity", Key.Left);
            await d.Press(Key.PageDown);
            Assert.Equal(89, d.Slider.Value);
            await d.Press(Key.Tab);
            Assert.True(d.Find<Button>("CancelButton").IsKeyboardFocused);
            await d.Press(Key.Tab);
            await PressOn(d, "SaveButton", Key.Enter);
        });
        Assert.True(dialog.Result);
        Assert.Equal(0.89, Assert.Single(dialog.Saves).Intensity);
        Assert.True(dialog.Previews[^1] is { After: true, Intensity: 0.89 });
    });

    [Fact]
    public Task Holding_Enter_on_Start_does_not_press_what_comes_next() => wpf.Run(() => Show(async d =>
    {
        for (var i = 0; i < 5; i++)
        {
            d.KeyDown(Key.Enter);
            await Idle();
        }
        d.KeyUp(Key.Enter);
        await Idle();
        Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));
        Assert.Empty(d.Calls);

        await d.Press(Key.Enter); // A new press works.
        Assert.Single(d.Auditions);
    }));

    [Fact]
    public Task A_long_output_name_fits_the_smallest_window() => wpf.Run(() => Show(async d =>
    {
        d.Window.Width = d.Window.MinWidth;
        d.Window.Height = d.Window.MinHeight;
        await Idle();

        var intro = d.Find<TextBlock>("IntroOutput");
        Assert.Equal(LongName, intro.Text);
        Assert.True(intro.ActualHeight > 1.5 * intro.FontSize * intro.FontFamily.LineSpacing, "The name should wrap.");
        AssertInside(d, intro, "StartButton", "CancelButton");

        await d.Click("StartButton");
        AssertOneLine(d, "RoundOutput");
        d.OnAudition = () => false;
        await d.Hear("A");
        AssertInside(d, d.Find<TextBlock>("RoundOutput"), "CancelButton");
        AssertInside(d, d.Find<TextBlock>("ErrorText"));

        d.OnAudition = () => true;
        await d.Rounds(12);
        AssertOneLine(d, "ResultOutput");
        AssertInside(d, d.Find<TextBlock>("ResultOutput"), "SaveButton", "CancelButton");
    }, LongName));

    private static async Task PressOn(TestDialog dialog, string name, Key key)
    {
        Assert.True(dialog.Find<Control>(name).IsKeyboardFocused,
            $"{name} should have the focus, but it is on {(Keyboard.FocusedElement as FrameworkElement)?.Name ?? "nothing"}.");
        await dialog.Press(key);
    }

    private static void AssertOneLine(TestDialog dialog, string name)
    {
        var line = dialog.Find<TextBlock>(name);
        Assert.Equal(LongName, line.Text);
        Assert.Equal(LongName, line.ToolTip); // The rest of the name when it is cut.
        Assert.True(line.ActualHeight < 1.5 * line.FontSize * line.FontFamily.LineSpacing, "The name should stay on one line.");
    }

    /// <summary>The text isn't wider than the window, and the buttons are wholly in view.</summary>
    private static void AssertInside(TestDialog dialog, TextBlock text, params string[] buttons)
    {
        var bounds = new Rect(dialog.Window.RenderSize);
        var area = AreaOf(text);
        Assert.True(area.Left >= 0 && area.Right <= bounds.Right, $"{text.Name} at {area} is wider than {bounds}.");
        foreach (var name in buttons)
        {
            Assert.True(dialog.CanPress(name));
            Assert.True(bounds.Contains(AreaOf(dialog.Find<Button>(name))), $"{name} is out of view.");
        }

        Rect AreaOf(FrameworkElement element) => element.TransformToAncestor(dialog.Window).TransformBounds(new Rect(element.RenderSize));
    }
}
