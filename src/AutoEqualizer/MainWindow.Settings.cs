using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AutoEqualizer;

public partial class MainWindow
{
    private int _lastCategory;

    private void OnSettingsCategory(object sender, SelectionChangedEventArgs e)
    {
        if (SettingsGroups is null || SettingsNav.SelectedIndex < 0) return;
        _lastCategory = SettingsNav.SelectedIndex;
        SettingsSearch.Clear();
        FilterSettings();
    }

    private void OnSettingsSearch(object sender, TextChangedEventArgs e)
    {
        if (SettingsGroups is null) return;
        if (!string.IsNullOrWhiteSpace(SettingsSearch.Text)) SettingsNav.SelectedIndex = -1;
        else if (SettingsNav.SelectedIndex < 0) SettingsNav.SelectedIndex = _lastCategory;
        FilterSettings();
    }

    private void OnSettingsKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (SettingsSearch.Text.Length > 0) SettingsSearch.Clear();
        else CloseSettings();
        e.Handled = true;
    }

    // Keep a single live copy of each control, including its binding, while filtering.
    private void FilterSettings()
    {
        var category = (SettingsNav.SelectedItem as ListBoxItem)?.Content as string ?? "Playback";
        var words = SettingsSearch.Text.Replace("’", "'").Replace('+', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var searching = words.Length > 0;
        SettingsHeading.Text = searching ? "Search results" : category;
        bool any = false;
        foreach (var group in SettingsGroups.Children.OfType<StackPanel>())
        {
            var page = (string)group.Tag;
            var title = (TextBlock)group.Children[0];
            var matched = FilterRows(group, page + " " + title.Text, words);
            bool visible = searching ? matched : category == page;
            group.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            any |= visible;
        }

        bool advanced = FilterRows((StackPanel)AdvancedPlayback.Content, "Playback Advanced", words);
        AdvancedPlayback.Visibility = (searching ? advanced : category == "Playback") ? Visibility.Visible : Visibility.Collapsed;
        if (searching) AdvancedPlayback.IsExpanded = advanced;
        NoSettingsResults.Visibility = searching && !any && !advanced ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.ScrollToTop();
    }

    private static bool FilterRows(StackPanel group, string heading, string[] words)
    {
        bool any = false;
        foreach (var row in group.Children.OfType<Border>())
        {
            var text = $"{heading} {row.Tag} {Labels(row.Child)}".Replace("’", "'");
            bool visible = words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
            row.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            any |= visible;
        }
        return any;
    }

    private static string Labels(UIElement element) => element switch
    {
        TextBlock label => label.Text,
        System.Windows.Controls.Button button => button.Content as string ?? "",
        Panel panel => string.Join(" ", panel.Children.Cast<UIElement>().Select(Labels)),
        Border border when border.Child != null => Labels(border.Child),
        _ => ""
    };
}
