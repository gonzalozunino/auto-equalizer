using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Learning;
using AutoEqualizer.Listening;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;
using ControlAppearance = Wpf.Ui.Controls.ControlAppearance;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class AssistantTests(WpfThread wpf)
{
    private static readonly double[] Rock = [3, 4, 3, 1, -1, 0, 2, 3, 3, 2];

    private sealed class Passage : IPassage
    {
        public TimeSpan Delay => TimeSpan.Zero;
        public bool Restart() => true;
        public void Next() { }
        public void Dispose() { }
    }

    /// <summary>A microphone and a model that do what the test says.</summary>
    private sealed class FakeVoice : VoiceInput
    {
        public Action<float[]>? Hear;
        public Action? Fail;
        public Exception? OnOpen;
        public string Text = "";
        public volatile bool IsOpen;
        public ManualResetEventSlim Ready { get; } = new(true);

        public override void Prepare() { }

        public override IDisposable Open(Action<float[]> heard, Action failed)
        {
            if (OnOpen != null) throw OnOpen;
            (Hear, Fail, IsOpen) = (heard, failed, true);
            return new Closing(() => IsOpen = false);
        }

        public override string Transcribe(float[] samples, CancellationToken ct)
        {
            Ready.Wait(ct);
            return Text;
        }

        private sealed class Closing(Action close) : IDisposable
        {
            public void Dispose() => close();
        }

        /// <summary>A second of a loud tone, which counts as talking, and then a pause if asked.</summary>
        public void Say(string text, bool pause = true)
        {
            Text = text;
            Hear!(new float[8000]);
            Hear([.. Enumerable.Range(0, 16000).Select(i => (float)Math.Sin(i * 0.4) * 0.3f)]);
            if (pause) Hear(new float[24000]);
        }
    }

    private sealed class Stage(FakeVoice voice, List<string> calls)
    {
        public required AssistantHost Host { get; init; }
        public required AssistantWindow Window { get; init; }
        public FakeVoice Voice => voice;
        public List<string> Calls => calls;
        public bool Listening;
        public bool? Closed;
        public string? Music = "Paper Lanterns";
        public TimeSpan Now;
        public ComparisonView Sides => Window.Sides;

        /// <summary>Time goes by for the comparison.</summary>
        public async Task Wait(double seconds)
        {
            Now += TimeSpan.FromSeconds(seconds);
            Window.Comparing!.Player.Tick();
            await TestDialog.Idle();
        }

        public async Task Press(Button button)
        {
            Assert.True(button is { IsVisible: true, IsEnabled: true }, button.Name);
            TestDialog.Invoke(button);
            await TestDialog.Idle();
        }

        public async Task Suggest(string words)
        {
            Find<TextBox>("Request").Text = words;
            await Click("SendButton");
            await Until(() => Shows("Found"), "the suggestion");
        }

        /// <summary>When another suggestion is already on screen.</summary>
        public async Task SuggestNext(string words, string summary)
        {
            await Suggest(words);
            await Until(() => Said("Summary") == summary, summary);
        }

        public T Find<T>(string name) where T : FrameworkElement => Assert.IsAssignableFrom<T>(Window.FindName(name));
        public bool Shows(string name) => Find<FrameworkElement>(name).IsVisible;
        public string Words => Find<TextBox>("Request").Text;
        public string Said(string name) => Find<TextBlock>(name).Text;

        public async Task Click(string name)
        {
            Assert.True(Find<Button>(name) is { IsVisible: true, IsEnabled: true }, name);
            TestDialog.Invoke(Find<Button>(name));
            await TestDialog.Idle();
        }

        /// <summary>Also lets the window lay out: what just came on screen has no visible buttons before that.</summary>
        public async Task Until(Func<bool> condition, string what)
        {
            await TestDialog.Until(condition, what);
            await TestDialog.Idle();
        }
    }

    private Task Show(Func<Stage, Task> steps, SoundSession? session = null, bool audible = true, string? music = "Paper Lanterns",
        UsualStrengths? usual = null, Genre? genre = Genre.Rock) => wpf.Run(async () =>
    {
        Stage? stage = null;
        var voice = new FakeVoice();
        var calls = new List<string>();
        var host = new AssistantHost
        {
            Preset = "Rock",
            Track = "Paper Lanterns",
            Basis = Rock,
            Session = session,
            Usual = usual,
            Genre = genre,
            Player = needsMusic => new ComparisonPlayer(needsMusic, () => stage?.Music, _ => new Passage(), _ => { }) { ClockForTesting = () => stage?.Now ?? TimeSpan.Zero },
            Compare = (_, after) => { calls.Add(after ? "after" : "before"); return audible; },
            EndCompare = () => calls.Add("end"),
            SetListening = on => { if (stage!.Listening != on) calls.Add(on ? "down" : "up"); stage.Listening = on; },
        };
        var window = new AssistantWindow(host, voice);
        stage = new Stage(voice, calls) { Window = window, Host = host, Music = music };
        Task? running = null;
        window.Loaded += (_, _) => running ??= Drive();
        stage.Closed = window.ShowDialog();
        await running!;
        Assert.False(stage.Listening);
        await TestDialog.Until(() => !voice.IsOpen, "the microphone to close");

        async Task Drive()
        {
            try
            {
                await TestDialog.Idle();
                await steps(stage);
            }
            finally
            {
                if (window.IsVisible) window.Close();
            }
        }
    });

    [Fact]
    public async Task Typing_a_moment_starts_a_session()
    {
        SoundSession? result = null;
        var preset = true;
        await Show(async s =>
        {
            Assert.False(s.Shows("Found"));
            s.Find<TextBox>("Request").Text = "Dinner with friends,\r\nkeep it soft";
            await TestDialog.Idle();
            Assert.False(s.Shows("Hint"));
            // The words start where the example was.
            var words = s.Find<TextBox>("Request");
            var start = words.TranslatePoint(words.GetRectFromCharacterIndex(0).TopLeft, s.Find<TextBlock>("Hint"));
            Assert.InRange(start.X, -2, 2);
            Assert.InRange(start.Y, -2, 2);
            TestDialog.Send(s.Window, Key.Enter, Keyboard.PreviewKeyDownEvent);
            await s.Until(() => s.Shows("Found"), "the suggestion");
            Assert.Equal("Softer vocals  ·  Softer highs", s.Said("Summary"));
            Assert.Equal(["after"], s.Calls);
            Assert.Equal([3, 4, 3, 1, -1.5, -1, 0.5, 1.5, 1, 0], s.Find<EqVisualizer>("Curve").OutputGains!);
            await s.Press(s.Sides.SideA);
            Assert.Equal("before", s.Calls[^1]);
            s.Find<Slider>("Strength").Value = 50;
            await s.Click("UseButton");
            (result, preset) = (s.Window.Result, s.Window.AsPreset);
        });
        Assert.Equal("Dinner with friends, keep it soft", result?.Phrase);
        Assert.Equal(0.5, result?.Intensity);
        Assert.False(preset);
    }

    [Fact]
    public Task Before_and_after_take_turns_by_themselves() => Show(async s =>
    {
        await s.Suggest("More bass");
        Assert.Equal(("Before", "After"), (s.Sides.NameA.Text, s.Sides.NameB.Text));
        Assert.Equal(("Listen", "Playing"), (s.Sides.WordA.Text, s.Sides.WordB.Text)); // The change first.
        Assert.False(s.Sides.Votes.IsVisible); // Nothing is hidden, so there's nothing to vote.
        Assert.False(s.Sides.Tip.IsVisible);
        Assert.False(s.Sides.BlindToggle.IsChecked);
        await s.Wait(3);
        Assert.Equal("0:03 / 0:04", s.Sides.Time.Text);
        await s.Wait(1);
        Assert.Equal(("Playing", "Listen again"), (s.Sides.WordA.Text, s.Sides.WordB.Text));
        Assert.Equal(["after", "before"], s.Calls);
        await s.Press(s.Sides.SideB);
        Assert.False(s.Sides.AutoToggle.IsChecked);
        await s.Wait(4);
        Assert.Equal("Playing", s.Sides.WordB.Text);

        var played = s.Calls.Count;
        s.Find<Slider>("Strength").Value = 60; // The same side goes on, now less strong.
        await s.Until(() => s.Calls.Count > played, "the new intensity");
        Assert.Equal("after", s.Calls[^1]);
        Assert.Equal(ControlAppearance.Primary, s.Window.UseButton.Appearance);
    });

    [Theory]
    [InlineData(BlindAnswer.Change, "You picked the new sound.")]
    [InlineData(BlindAnswer.Original, "You picked the sound you had. Lower the intensity, or leave it as it was.")]
    [InlineData(BlindAnswer.CantTell, "You couldn’t tell them apart. Either one is fine for you.")]
    public Task Blind_mode_hides_the_names_until_one_vote(BlindAnswer answer, string says) => Show(async s =>
    {
        await s.Suggest("More bass");
        s.Window.Comparing!.ChangeIsAForTesting = () => true;
        s.Sides.BlindToggle.IsChecked = true;
        await TestDialog.Idle();
        Assert.Equal(("A", "B"), (s.Sides.NameA.Text, s.Sides.NameB.Text));
        Assert.Equal("Playing", s.Sides.WordA.Text);
        Assert.False(s.Sides.Same.IsEnabled);
        Assert.StartsWith("Listen to each one", s.Sides.Tip.Text);
        Assert.Equal(ControlAppearance.Secondary, s.Window.UseButton.Appearance);
        await s.Wait(4);
        await s.Wait(2);
        Assert.StartsWith("One answer is enough", s.Sides.Tip.Text);

        await s.Press(answer switch { BlindAnswer.Change => s.Sides.BetterA, BlindAnswer.Original => s.Sides.BetterB, _ => s.Sides.Same });
        Assert.Equal(("A · After", "B · Before"), (s.Sides.NameA.Text, s.Sides.NameB.Text));
        Assert.Equal(says, s.Sides.ResultText.Text);
        Assert.Equal("Listen again", s.Sides.WordA.Text);
        Assert.False(s.Sides.Votes.IsVisible);
        Assert.Equal("end", s.Calls[^1]); // What was playing before is back.
        Assert.Equal(answer == BlindAnswer.Change ? ControlAppearance.Primary : ControlAppearance.Secondary, s.Window.UseButton.Appearance);
        await s.Press(s.Sides.SideB);
        Assert.Equal("before", s.Calls[^1]);
        Assert.True(s.Sides.Result.IsVisible);

        s.Window.Comparing.ChangeIsAForTesting = () => false;
        s.Find<Slider>("Strength").Value = 50; // Another sound, so new letters.
        await s.Until(() => s.Sides.Votes.IsVisible, "another round");
        Assert.Equal("A", s.Sides.NameA.Text);
        Assert.Equal("before", s.Calls[^1]);
        Assert.False(s.Sides.Result.IsVisible);
        s.Sides.BlindToggle.IsChecked = false;
        await TestDialog.Idle();
        Assert.Equal("Before", s.Sides.NameA.Text);
        Assert.Equal(ControlAppearance.Primary, s.Window.UseButton.Appearance);
    });

    [Fact]
    public Task Changing_the_intensity_asks_to_listen_again() => Show(async s =>
    {
        await s.Suggest("More bass");
        s.Sides.BlindToggle.IsChecked = true;
        await TestDialog.Idle();
        await s.Wait(4);
        await s.Wait(2);
        Assert.True(s.Sides.Same.IsEnabled);
        s.Find<Slider>("Strength").Value = 50;
        await s.Until(() => !s.Sides.Same.IsEnabled, "the answers to wait");
        Assert.Equal("0:02 / 0:04", s.Sides.Time.Text); // Without starting over.
    });

    [Fact]
    public Task Nothing_plays_by_itself_in_silence() => Show(async s =>
    {
        await s.Suggest("Late at night");
        Assert.Empty(s.Calls);
        Assert.Equal("Listen", s.Sides.WordB.Text);
        Assert.StartsWith("No music is playing.", s.Sides.Tip.Text);
        await s.Press(s.Sides.SideB);
        Assert.Equal(["after"], s.Calls);
        Assert.Equal("Playing", s.Sides.WordB.Text);
        Assert.False(s.Sides.Tip.IsVisible);
    }, music: null);

    [Fact]
    public Task The_microphone_stops_the_comparison() => Show(async s =>
    {
        await s.Suggest("More bass");
        await s.Click("MicButton");
        await s.Until(() => s.Voice.IsOpen, "the microphone");
        Assert.Equal(["after", "end", "down"], s.Calls);
        Assert.False(s.Sides.IsEnabled);
        TestDialog.Send(s.Window, Key.Escape, Keyboard.PreviewKeyDownEvent);
        await s.Until(() => s.Sides.IsEnabled, "the comparison");
        Assert.Equal("Listen", s.Sides.WordB.Text); // It waits for the user.
        await s.Press(s.Sides.SideB);
        Assert.Equal("after", s.Calls[^1]);
    });

    [Fact]
    public Task An_output_that_cant_play_says_so() => Show(async s =>
    {
        await s.Suggest("More bass");
        Assert.StartsWith("Couldn’t play it.", s.Sides.Tip.Text);
        Assert.Equal("Listen", s.Sides.WordB.Text);
    }, audible: false);

    [Fact]
    public Task The_border_draws_itself_while_the_box_can_be_used() => Show(async s =>
    {
        var opening = s.Find<OpeningBorder>("Opening");
        // It plays on its own, unless Windows has animations turned off.
        Assert.Equal(SystemParameters.ClientAreaAnimation, opening.IsVisible);
        await s.Until(() => !opening.IsVisible, "the first time to end");
        var settled = s.Find<Border>("Composer").BorderBrush;
        s.Window.PlayOpening();
        Assert.True(opening.IsVisible);
        s.Find<TextBox>("Request").Text = "Working";
        await s.Click("SendButton");
        await s.Until(() => s.Shows("Found"), "the suggestion");
        await s.Until(() => !opening.IsVisible, "the border to settle");
        Assert.Same(settled, s.Find<Border>("Composer").BorderBrush);
        Assert.Equal(Assert.IsType<LinearGradientBrush>(settled).GradientStops.Select(x => x.Color), opening.ThemeStops().Select(x => x.Color));
        Assert.Equal(AutoEqualizer.Themes.ThemeManager.ToMediaColor(AutoEqualizer.Themes.ThemeManager.Current.Accent), opening.ThemeStops()[0].Color);
        s.Window.PlayOpening(); // And closing before it ends is fine.
    });

    [Fact]
    public void The_lines_start_in_opposite_corners_and_meet()
    {
        var outline = new OpeningBorder.Outline(new Rect(10, 20, 300, 100), 20);
        var bevel = 20 * (1 - Math.Sqrt(0.5));
        Near(new Point(10 + bevel, 20 + bevel), outline.At(outline.Corner));
        Near(new Point(310 - bevel, 120 - bevel), outline.At(outline.Corner + 0.5));
        Near(new Point(30, 20), outline.At(0));
        Near(new Point(30, 20), outline.At(1));
        Near(new Point(290, 120), outline.At(0.5));
        Near(outline.Part(0, 1).Bounds.TopLeft, outline.Whole.Bounds.TopLeft);
        Near(outline.Part(0, 1).Bounds.BottomRight, outline.Whole.Bounds.BottomRight);

        static void Near(Point expected, Point actual) => Assert.True((expected - actual).Length < 0.1, $"{expected} and {actual}");
    }

    [Fact]
    public Task The_window_has_round_corners() => Show(async s =>
    {
        await s.Until(() => !s.Shows("Opening"), "the border to settle");
        var root = Assert.IsType<Grid>(s.Window.Content);
        var picture = new RenderTargetBitmap((int)s.Window.ActualWidth, (int)s.Window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(root);
        byte Solid(int x, int y)
        {
            var pixel = new byte[4];
            picture.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return pixel[3];
        }
        int left = (int)root.Margin.Left, right = picture.PixelWidth - left - 1, bottom = picture.PixelHeight - left - 1;
        foreach (var (x, y) in new[] { (left, left), (right, left), (left, bottom), (right, bottom) }) Assert.InRange(Solid(x, y), 0, 200);
        foreach (var (x, y) in new[] { (left + 5, left + 5), (right - 5, left + 5), (left + 5, bottom - 5), (right - 5, bottom - 5) }) Assert.Equal(255, Solid(x, y));
    });

    [Fact]
    public Task An_unknown_moment_offers_the_closest_ones() => Show(async s =>
    {
        s.Find<TextBox>("Request").Text = "Like a rainy Tuesday";
        await s.Click("SendButton");
        await s.Until(() => s.Shows("Message"), "the question");
        Assert.Contains("Which is closest?", s.Said("Message"));
        Assert.False(s.Shows("MicSettings"));
        var pill = TestDialog.Descendants(s.Find<StackPanel>("Moments")).OfType<Button>().First();
        TestDialog.Invoke(pill);
        await s.Until(() => s.Shows("Found"), "the suggestion");
        Assert.Equal("Dinner with friends", s.Words);
        Assert.False(s.Shows("Message"));
    });

    [Fact]
    public Task An_open_session_can_be_adjusted() => Show(async s =>
    {
        Assert.Equal("House party", s.Words);
        Assert.Equal(40, s.Find<Slider>("Strength").Value);
        Assert.Equal("Update session", s.Find<ContentControl>("UseButton").Content);
        await s.Click("PresetButton");
        Assert.True(s.Window.AsPreset);
        Assert.Equal("House party", s.Window.Result!.Phrase);
    }, new SoundSession("House party", SoundAssistant.Suggest("House party")!, 0.4));

    [Fact]
    public Task Talking_fills_the_box_and_suggests_by_itself() => Show(async s =>
    {
        await s.Click("MicButton");
        await s.Until(() => s.Voice.IsOpen, "the microphone");
        Assert.True(s.Listening);
        Assert.True(s.Shows("StopIcon"));
        s.Voice.Say("Late at night", pause: false);
        await s.Until(() => s.Words == "Late at night", "the words so far");
        Assert.True(s.Listening);
        s.Voice.Say("Late at night, clearer vocals");
        await s.Until(() => s.Shows("Found"), "the suggestion");
        Assert.Equal("Late at night, clearer vocals", s.Words);
        Assert.Equal(["down", "up", "after"], s.Calls); // The music is back before the preview.
        Assert.False(s.Shows("StopIcon"));
    });

    [Fact]
    public Task Stop_uses_what_was_heard() => Show(async s =>
    {
        await s.Click("MicButton");
        await s.Until(() => s.Voice.IsOpen, "the microphone");
        s.Voice.Say("Working", pause: false);
        await s.Click("MicButton");
        await s.Until(() => s.Shows("Found"), "the suggestion");
        Assert.Equal("Working", s.Words);
    });

    [Fact]
    public Task Esc_stops_listening_and_keeps_the_window() => Show(async s =>
    {
        await s.Click("MicButton");
        await s.Until(() => s.Voice.IsOpen, "the microphone");
        TestDialog.Send(s.Window, Key.Escape, Keyboard.PreviewKeyDownEvent);
        await s.Until(() => !s.Voice.IsOpen, "the microphone to close");
        await TestDialog.Settle();
        Assert.False(s.Listening);
        Assert.True(s.Window.IsVisible);
        Assert.False(s.Shows("Message"));
    });

    [Fact]
    public Task A_moment_picked_while_listening_wins() => Show(async s =>
    {
        await s.Click("MicButton");
        await s.Until(() => s.Voice.IsOpen, "the microphone");
        s.Voice.Ready.Reset();
        s.Voice.Say("House party", pause: false);
        await Task.Delay(150);
        TestDialog.Invoke(TestDialog.Descendants(s.Find<StackPanel>("Moments")).OfType<Button>().ElementAt(1));
        await s.Until(() => s.Shows("Found"), "the suggestion");
        s.Voice.Ready.Set();
        await TestDialog.Settle();
        Assert.Equal("Working", s.Words);
        Assert.False(s.Listening);
    });

    [Fact]
    public Task Closing_while_listening_closes_the_microphone() => Show(async s =>
    {
        await s.Click("MicButton");
        await s.Until(() => s.Voice.IsOpen, "the microphone");
        s.Window.Close();
    });

    [Fact]
    public Task A_blocked_microphone_says_so() => Show(async s =>
    {
        s.Voice.OnOpen = new UnauthorizedAccessException();
        s.Find<TextBox>("Request").Text = "Dinner";
        await s.Click("MicButton");
        await s.Until(() => s.Shows("Message"), "the problem");
        Assert.Equal("Windows is blocking the microphone.", s.Said("Message"));
        Assert.True(s.Shows("MicSettings"));
        Assert.Equal("Dinner", s.Words); // What was typed isn't lost.
        Assert.False(s.Find<TextBox>("Request").IsReadOnly);
    });

    [Fact]
    public Task An_unplugged_microphone_says_so() => Show(async s =>
    {
        await s.Click("MicButton");
        await s.Until(() => s.Voice.IsOpen, "the microphone");
        s.Voice.Fail!();
        await s.Until(() => s.Shows("Message"), "the problem");
        Assert.StartsWith("The microphone stopped", s.Said("Message"));
    });

    // ---------- The usual intensity ----------

    private static readonly Guid Output = Guid.NewGuid();

    private static async Task WithUsual(Func<UsualStrengths, Task> steps, bool on = true)
    {
        var folder = Directory.CreateTempSubdirectory("ae-usual-ui-");
        try
        {
            var usual = new UsualStrengths(Path.Combine(folder.FullName, "usual-strengths.json"));
            usual.Select(Output, "Test Headphones");
            if (on) usual.SetEnabled(true);
            await steps(usual);
        }
        finally { folder.Delete(true); }
    }

    private static void Learn(UsualStrengths usual, string words, int percent, Genre genre = Genre.Rock)
    {
        for (var i = 0; i < 3; i++) Assert.True(usual.Used(Output, SoundAssistant.Suggest(words)!, genre, percent));
    }

    /// <summary>Compares in Blind mode and prefers what was there.</summary>
    private static async Task TurnDown(Stage s)
    {
        s.Window.Comparing!.ChangeIsAForTesting = () => true;
        s.Sides.BlindToggle.IsChecked = true;
        await TestDialog.Idle();
        await s.Wait(4);
        await s.Wait(2);
        await s.Press(s.Sides.BetterB);
    }

    [Fact]
    public Task Three_choices_make_the_next_one_start_there() => WithUsual(async usual =>
    {
        for (var i = 0; i < 3; i++)
            await Show(async s =>
            {
                await s.Suggest("More bass");
                Assert.False(s.Shows("UsualLine") || s.Shows("Offer"));
                Assert.Equal(100, s.Find<Slider>("Strength").Value);
                s.Find<Slider>("Strength").Value = 60;
                await s.Click("UseButton");
            }, usual: usual);
        await Show(async s =>
        {
            await s.Suggest("More bass");
            Assert.Equal((60d, "60%"), (s.Find<Slider>("Strength").Value, s.Said("Percent")));
            Assert.Equal("Starts at 60%, what you usually choose for this in Rock", s.Said("UsualText"));
            Assert.Equal(["after"], s.Calls); // Heard once, already at that intensity.
            Assert.Equal(4.2, s.Find<EqVisualizer>("Curve").OutputGains![0]);
            await s.Click("UsualButton");
            Assert.Equal((100d, "Back to 60%"), (s.Find<Slider>("Strength").Value, s.Find<Button>("UsualButton").Content));
            await s.Click("UsualButton");
            Assert.Equal(60, s.Find<Slider>("Strength").Value);

            // The next request doesn't take the intensity of this one.
            await s.SuggestNext("Softer highs", "Softer highs");
            Assert.Equal(100, s.Find<Slider>("Strength").Value);
            Assert.False(s.Shows("UsualLine"));
            await s.SuggestNext("More bass, softer highs", "More bass  ·  Softer highs");
            Assert.Equal("Starts at 80%, based on what you usually choose", s.Said("UsualText"));
        }, usual: usual);
        await Show(async s =>
        {
            await s.Suggest("More bass");
            Assert.Equal(100, s.Find<Slider>("Strength").Value);
        }, usual: usual, genre: Genre.Pop);
    });

    [Fact]
    public Task A_genre_change_keeps_the_active_session_intensity() => WithUsual(async usual =>
    {
        Learn(usual, "More bass", 80, Genre.Pop);
        await Show(async s =>
        {
            await Task.Yield();
            s.Host.Update("Pop", "New track", Rock, Genre.Pop);
            Assert.Equal(90, s.Find<Slider>("Strength").Value);
            Assert.Contains("80%", s.Said("UsualText"));
        }, new SoundSession("More bass", SoundAssistant.Suggest("More bass")!, 0.9), usual: usual);
    });

    [Theory]
    [InlineData(false, 80)]
    [InlineData(true, 45)]
    public Task A_genre_change_refreshes_the_usual_but_keeps_a_manual_choice(bool manual, int expected) => WithUsual(async usual =>
    {
        Learn(usual, "More bass", 60);
        Learn(usual, "More bass", 80, Genre.Pop);
        await Show(async s =>
        {
            await s.Suggest("More bass");
            var slider = s.Find<Slider>("Strength");
            Assert.Equal(60, slider.Value);
            if (manual) slider.Value = 45;
            s.Host.Update("Pop", "New track", Rock, Genre.Pop);
            Assert.Equal(expected, slider.Value);
            Assert.Contains("80%", s.Said("UsualText"));
            Assert.Contains("in Pop", s.Said("UsualText"));
            s.Host.Update("Jazz", "Another track", Rock, Genre.Jazz);
            Assert.Equal(manual ? 45 : 100, slider.Value);
            Assert.False(s.Shows("UsualLine"));
        }, usual: usual);
    });

    [Theory]
    [InlineData("OfferYes", true)]
    [InlineData("OfferNo", false)]
    public Task It_offers_to_remember_once_the_intensity_moves(string answer, bool on) => WithUsual(async usual =>
    {
        await Show(async s =>
        {
            await s.Suggest("Dinner with friends");
            s.Find<Slider>("Strength").Value = 60;
            Assert.False(s.Shows("Offer")); // A moment isn't a taste.
            await s.SuggestNext("More bass", "More bass");
            Assert.False(s.Shows("Offer"));
            s.Find<Slider>("Strength").Value = 50;
            await TestDialog.Idle();
            Assert.True(s.Shows("Offer"));
            await s.Click(answer);
            Assert.False(s.Shows("Offer"));
            Assert.StartsWith(on ? "On." : "OK, it won’t ask again.", s.Said("OfferAnswer"));
            await s.Click("UseButton");
        }, usual: usual);
        Assert.Equal((on, on, false), (usual.Enabled, usual.HasChoices, usual.CanOffer));
    }, on: false);

    [Fact]
    public Task Preferring_the_old_sound_blind_and_leaving_lowers_the_start() => WithUsual(async usual =>
    {
        for (var i = 0; i < 3; i++)
            await Show(async s =>
            {
                await s.Suggest("More bass");
                await TurnDown(s);
                Assert.Equal(i > 0, usual.HasChoices); // Not until it's clear that it isn't used.
            }, usual: usual);
        Assert.Equal((50, 3), (usual.Usual.Single().Percent, usual.Usual.Single().Choices));
    });

    [Fact]
    public Task Using_it_after_all_is_one_choice() => WithUsual(async usual =>
    {
        Learn(usual, "More bass", 80);
        await Show(async s =>
        {
            await s.Suggest("More bass");
            await TurnDown(s);
            s.Find<Slider>("Strength").Value = 40;
            await s.Click("UseButton");
        }, usual: usual);
        Assert.Equal((80, 4), (usual.Usual.Single().Percent, usual.Usual.Single().Choices)); // 40, 80, 80, 80.
    });

    [Fact]
    public Task Leaving_editing_as_a_preset_and_another_output_teach_nothing() => WithUsual(async usual =>
    {
        await Show(async s =>
        {
            await s.Suggest("More bass");
            s.Find<Slider>("Strength").Value = 30;
        }, usual: usual);
        await Show(async s =>
        {
            await s.Suggest("More bass");
            await TurnDown(s);
            await s.Click("PresetButton");
        }, usual: usual);
        await Show(async s =>
        {
            await s.Suggest("More bass");
            usual.Select(Guid.NewGuid(), "Other");
            await s.Click("UseButton");
        }, usual: usual);
        Assert.False(usual.HasChoices);
        usual.Select(Output, "Test Headphones");
        Assert.False(usual.HasChoices);
    });

    [Fact]
    public Task Opening_the_session_keeps_its_intensity_and_adjusting_it_is_the_same_choice() => WithUsual(async usual =>
    {
        Learn(usual, "More bass", 60);
        await Show(async s =>
        {
            Assert.Equal(90, s.Find<Slider>("Strength").Value);
            Assert.Equal("At 60% it’s what you usually choose for this in Rock", s.Said("UsualText"));
            await s.Click("UseButton");
        }, new SoundSession("More bass", SoundAssistant.Suggest("More bass")!, 0.9), usual: usual);
        Assert.Equal(4, usual.Usual.Single().Choices);
        await Show(async s =>
        {
            s.Find<Slider>("Strength").Value = 50;
            await s.Click("UseButton");
        }, new SoundSession("More bass", SoundAssistant.Suggest("More bass")!, 0.9), usual: usual);
        Assert.Equal(4, usual.Usual.Single().Choices);
    });
}
