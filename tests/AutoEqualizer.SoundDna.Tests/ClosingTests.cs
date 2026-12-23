using static AutoEqualizer.SoundDna.Tests.TestDialog;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>Every test here also checks, in <see cref="TestDialog.Show"/>, that the host gets no call after closing.</summary>
[Collection(WpfCollection.Name)]
public class ClosingTests(WpfThread wpf)
{
    public static TheoryData<Exit, string> ExitsAndSteps
    {
        get
        {
            var all = new TheoryData<Exit, string>();
            foreach (var how in Enum.GetValues<Exit>())
                foreach (var step in new[] { "intro", "round", "result" })
                    all.Add(how, step);
            return all;
        }
    }

    [Theory]
    [MemberData(nameof(ExitsAndSteps))]
    public Task Leaving_saves_nothing(Exit how, string step) => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            if (step == "round")
            {
                await d.Click("StartButton");
                await d.Rounds(4);
                await d.Hear("A");
            }
            else if (step == "result")
            {
                await d.GoToResult();
                Assert.Equal("Discard", d.Find<System.Windows.Controls.Button>("CancelButton").Content);
                d.Drag(90, 30); // 30% is still waiting to play.
            }
            d.Leave(how);
            await Until(() => !d.IsOpen, $"{how} to close the window");
        });
        Assert.NotEqual(true, dialog.Result);
        Assert.Empty(dialog.Saves);
        if (step != "result") Assert.Empty(dialog.Previews);
    });

    [Fact]
    public Task Clicks_queued_behind_Discard_do_nothing() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.Queue("CancelButton");
            d.Queue("SaveButton");
            d.Queue("BeforeButton");
            await Idle();
            Assert.False(d.IsOpen);
        });
        Assert.NotEqual(true, dialog.Result);
        Assert.Empty(dialog.Saves);
        Assert.Single(dialog.Previews);
    });

    [Fact]
    public Task Leaving_after_a_failed_save_is_not_a_save() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.OnSave = () => false;
            await d.Click("SaveButton");
            await d.Click("CancelButton");
            Assert.False(d.IsOpen);
        });
        Assert.NotEqual(true, dialog.Result);
        Assert.Single(dialog.Saves);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_host_can_close_during_an_audition(bool answer) => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.Click("StartButton");
            d.OnAudition = () => CloseAnd(d, answer);
            d.Queue("ListenA");
            d.Queue("ListenB");
            await Idle();
            Assert.False(d.IsOpen);
        });
        Assert.NotEqual(true, dialog.Result);
        Assert.Single(dialog.Calls);
    });

    [Theory]
    [InlineData("last vote", true)]
    [InlineData("last vote", false)]
    [InlineData("Before", true)]
    [InlineData("Before", false)]
    [InlineData("first slider value", true)]
    [InlineData("first slider value", false)]
    [InlineData("waiting slider value", true)]
    [InlineData("waiting slider value", false)]
    [InlineData("Save", true)]
    [InlineData("Save", false)]
    public Task The_host_can_close_during_a_preview(string startedBy, bool answer) => wpf.Run(async () =>
    {
        var expected = 0;
        var dialog = await Show(async d =>
        {
            if (startedBy == "last vote")
            {
                d.OnCompare = () => CloseAnd(d, answer);
                await d.Click("StartButton");
                await d.Rounds(12);
                expected = 1;
            }
            else
            {
                await d.GoToResult();
                if (startedBy is "waiting slider value" or "Save") d.Drag(90, 50);
                d.OnCompare = () => CloseAnd(d, answer);
                expected = d.Previews.Count + 1;
                if (startedBy == "Before") await d.Click("BeforeButton");
                else if (startedBy == "first slider value") d.Drag(70);
                else if (startedBy == "Save") await d.Click("SaveButton");
            }
            await Until(() => !d.IsOpen, "the host to close the window");
        });
        Assert.NotEqual(true, dialog.Result);
        Assert.Equal(expected, dialog.Previews.Count);
        Assert.Empty(dialog.Saves);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_host_can_close_during_a_save(bool answer) => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.OnSave = () => CloseAnd(d, answer);
            d.Queue("SaveButton");
            d.Queue("SaveButton");
            await Idle();
            Assert.False(d.IsOpen);
        });
        Assert.NotEqual(true, dialog.Result);
        Assert.Single(dialog.Saves);
    });

    [Theory]
    [InlineData(Exit.CancelButton)]
    [InlineData(Exit.Esc)]
    [InlineData(Exit.X)]
    [InlineData(Exit.SystemClose)]
    public Task The_user_can_leave_while_a_preview_is_busy(Exit how) => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.OnCompare = () =>
            {
                d.Drag(45); // Waits behind this preview, and must never play.
                d.Leave(how);
                for (var i = 0; i < 100 && d.IsOpen; i++) PumpInCallback();
                return true;
            };
            await d.Click("AfterButton");
            Assert.False(d.IsOpen);
        });
        Assert.NotEqual(true, dialog.Result);
        Assert.Equal(2, dialog.Previews.Count);
        Assert.Empty(dialog.Saves);
    });

    private static bool CloseAnd(TestDialog dialog, bool answer)
    {
        dialog.Window.Close();
        return answer;
    }
}
