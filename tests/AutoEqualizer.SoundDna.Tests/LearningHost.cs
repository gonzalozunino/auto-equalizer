using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization.Learning;
using AutoEqualizer.SoundDna.Learning;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>
/// A window laid out like the app's: something to work with, the Settings section in a scroller, and the card at the
/// bottom. The learning behind them is the real one, in a temporary folder. Use only on the UI thread.
/// </summary>
internal sealed class LearningHost
{
    public static readonly Guid Output = new("11111111-1111-1111-1111-111111111111");

    private readonly string _root;

    private LearningHost(string root)
    {
        _root = root;
        Model = new LearningModel(new LearnedPreferences(Folder, Path.Combine(root, "sound-profiles")));
        Model.Select(Output, TestDialog.Speakers);
        Model.SetEnabled(true);
        Card.Model = Settings.Model = Model;

        var body = new Grid();
        foreach (var height in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            body.RowDefinitions.Add(new RowDefinition { Height = height });
        var scroller = new ScrollViewer { Content = Settings, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroller, 1);
        Grid.SetRow(Card, 2);
        body.Children.Add(Outside);
        body.Children.Add(scroller);
        body.Children.Add(Card);
        Body = body;
        Window = new Window
        {
            Content = body, Width = 800, Height = 700, Background = Brushes.Black,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
    }

    public Window Window { get; }
    public Grid Body { get; }
    public LearningModel Model { get; }
    public LearningCard Card { get; } = new();
    public LearningSettings Settings { get; } = new();

    /// <summary>What the user was doing when the card showed up.</summary>
    public TextBox Outside { get; } = new() { Text = "Something else" };

    private string Folder => Path.Combine(_root, "learned-preferences");
    public string DataFile => Path.Combine(Folder, $"{Output:N}.json");

    public static async Task Show(Func<LearningHost, Task> steps)
    {
        var folder = Directory.CreateTempSubdirectory("ae-learning-ui-").FullName;
        var host = new LearningHost(folder);
        try
        {
            host.Window.Show();
            host.Window.Activate();
            host.Outside.Focus();
            await TestDialog.Idle();
            await steps(host);
        }
        finally
        {
            host.Window.Close();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Saves a preset the way the app would, with the same edit three times.</summary>
    public async Task Learn(Genre genre, double bass = 0, double mids = 0, double treble = 0, int times = 3)
    {
        double[] after = [bass, bass, bass, mids, mids, mids, mids, treble, treble, treble];
        for (var i = 0; i < times; i++) Assert.True(Model.PresetSaved(Output, genre, new double[10], after));
        await TestDialog.Idle();
    }

    /// <summary>A folder where the file should go, so nothing can be saved.</summary>
    public void BlockStorage()
    {
        File.Delete(DataFile);
        Directory.CreateDirectory(DataFile);
    }

    // ---- What it shows ----

    public T InCard<T>(string name) where T : FrameworkElement => Assert.IsAssignableFrom<T>(Card.FindName(name));
    public T InSettings<T>(string name) where T : FrameworkElement => Assert.IsAssignableFrom<T>(Settings.FindName(name));

    /// <summary>The rows from top to bottom, as their parts by name.</summary>
    public T[] InRows<T>(string name) where T : FrameworkElement =>
        [.. TestDialog.Descendants(InSettings<ItemsControl>("Rows")).OfType<T>().Where(part => part.Name == name)];

    public string[] RowTexts =>
        [.. TestDialog.Descendants(InSettings<ItemsControl>("Rows")).OfType<TextBlock>().Where(t => t.Text.Length > 0 && t.TextWrapping == TextWrapping.Wrap).Select(t => t.Text)];

    // ---- What the user does ----

    public async Task Click(ButtonBase button)
    {
        Assert.True(button is { IsVisible: true, IsEnabled: true }, $"{button.Name} can't be pressed now.");
        if (button is RadioButton)
            ((ISelectionItemProvider)UIElementAutomationPeer.CreatePeerForElement(button).GetPattern(PatternInterface.SelectionItem)).Select();
        else if (button is ToggleButton)
            ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(button).GetPattern(PatternInterface.Toggle)).Toggle();
        else TestDialog.Invoke(button);
        await TestDialog.Idle();
    }

    public async Task Press(Key key, int times = 1)
    {
        for (var i = 0; i < times; i++) TestDialog.Send(Window, key, Keyboard.PreviewKeyDownEvent); // More than one: held.
        TestDialog.Send(Window, key, Keyboard.PreviewKeyUpEvent);
        await TestDialog.Idle();
    }

    public static string Focused => (Keyboard.FocusedElement as FrameworkElement)?.Name is { Length: > 0 } name
        ? name : Keyboard.FocusedElement?.GetType().Name ?? "nothing";
}
