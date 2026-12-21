using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Services;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace AutoEqualizer;

public partial class MainWindow : FluentWindow
{
    private static readonly Brush SelectedBg = Frozen(Color.FromRgb(0x2F, 0x2F, 0x4A));
    private static readonly Brush NormalBg = Frozen(Color.FromRgb(0x26, 0x26, 0x2F));
    private static readonly Brush SelectedBorder = Frozen(Color.FromRgb(0x8C, 0x8C, 0xFF));
    private static readonly Brush NormalBorder = Frozen(Color.FromRgb(0x34, 0x34, 0x3F));
    private static readonly Brush SelectedCurve = Frozen(Color.FromRgb(0xB4, 0xB4, 0xFF));
    private static readonly Brush NormalCurve = Frozen(Color.FromRgb(0x8A, 0x8A, 0x99));
    private static readonly Brush Accent = Frozen(Color.FromRgb(0xB4, 0xB4, 0xFF));
    private static readonly Brush Danger = Frozen(Color.FromRgb(0xFF, 0x9B, 0x8F));
    private static readonly Brush FallbackBg = Frozen(Color.FromRgb(0x3A, 0x33, 0x26));
    private static readonly Brush FallbackColor = Frozen(Color.FromRgb(0xFF, 0xCF, 0x7A));
    private const string NormalHint = "Move each band and watch the curve above. You hear it live. Using one of your presets turns Auto off.";
    private const string DefaultHint = "Default plays whenever a song has no genre, and Auto stays on. You can change how it sounds, but not rename or delete it.";

    private readonly AppState _state;
    private readonly AutoEqController _controller;
    private readonly Dictionary<Genre, (Button Button, MiniCurve Curve, TextBlock Badge)> _genreTiles = new();
    private readonly double[] _draft = new double[EqBands.Count];
    private readonly List<(Slider Slider, TextBlock Value)> _sliders = [];
    private CustomPreset? _editing;
    private bool _isEditorOpen;

    /// <summary>Set by the app when it is really exiting, so closing doesn't just hide to the tray.</summary>
    public bool AllowClose { get; set; }

    /// <summary>The Store build opens its step-by-step setup screen instead of a bare download link.</summary>
    public event EventHandler? SetupRequested;

    public MainWindow(AppState state, AutoEqController controller)
    {
        _state = state;
        _controller = controller;
        DataContext = state;
        InitializeComponent();

        foreach (var genre in GenreInfo.All.Where(g => g != Genre.Flat))
        {
            var (button, curve, badge) = MakeTile(genre.DisplayName(), DefaultPresets.For(genre).Gains);
            button.Click += (_, _) => _controller.PickGenre(genre);
            _genreTiles[genre] = (button, curve, badge);
            PresetGrid.Children.Add(button);
        }

        BuildSliders();
        state.PropertyChanged += OnStateChanged;
        state.Customs.CollectionChanged += (_, _) => RebuildCustomTiles();
        RebuildCustomTiles();
        RefreshSelection();
        RefreshApoBanner();

        // Text follows Windows' "Text size" setting; wide windows switch to two columns.
        try
        {
            _uiSettings = new Windows.UI.ViewManagement.UISettings();
            _uiSettings.TextScaleFactorChanged += (_, _) => Dispatcher.BeginInvoke(UpdateLayoutMode);
        }
        catch (Exception)
        {
            _uiSettings = null; // Older Windows: no text scaling setting.
        }
        SizeChanged += (_, _) => UpdateLayoutMode();
        UpdateLayoutMode();
    }

    // ---------- Responsive layout ----------

    /// <summary>Window width (in unscaled units) from which presets move to a column beside the EQ.</summary>
    private const double WideWidth = 1280;
    private const double WideTextBoost = 1.1;

    private Windows.UI.ViewManagement.UISettings? _uiSettings;
    private bool? _isWide;
    private double _scale = 1;

    private double TextScale()
    {
        try
        {
            return Math.Clamp(_uiSettings?.TextScaleFactor ?? 1, 1, 2);
        }
        catch (Exception)
        {
            return 1;
        }
    }

    private void UpdateLayoutMode()
    {
        var text = TextScale();
        var wide = ActualWidth / text >= WideWidth;
        var scale = text * (wide ? WideTextBoost : 1);
        if (Math.Abs(scale - _scale) > 0.001)
        {
            _scale = scale;
            Body.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        }
        if (wide == _isWide) return;
        _isWide = wide;

        // Wide: song and EQ on the left, presets (or the editor / settings) in a column on the right.
        SideColumn.Width = wide ? new GridLength(760) : new GridLength(0);
        foreach (var panel in new FrameworkElement[] { BrowsePanel, EditorPanel, SettingsPanel })
        {
            Grid.SetColumn(panel, wide ? 1 : 0);
            Grid.SetRow(panel, wide ? 0 : 3);
            Grid.SetRowSpan(panel, wide ? 4 : 1);
            panel.Margin = wide ? new Thickness(20, 0, 0, 0) : new Thickness(0, 14, 0, 0);
        }
        PresetGrid.Columns = wide ? 2 : 5;
        CustomGrid.Columns = wide ? 2 : 5;
        Resources["TileHeight"] = wide ? 120.0 : 86.0;
        UpdateTrackHeight();
    }

    // ---------- Preset cards ----------

    private static (Button, MiniCurve, TextBlock) MakeTile(string name, IReadOnlyList<double> gains)
    {
        var curve = new MiniCurve { Gains = gains, Height = 30, Stroke = NormalCurve };
        var title = new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var badge = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Accent, VerticalAlignment = VerticalAlignment.Center };
        var bottom = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom };
        DockPanel.SetDock(badge, Dock.Right);
        bottom.Children.Add(badge);
        bottom.Children.Add(title);

        var content = new Grid();
        content.Children.Add(curve);
        curve.VerticalAlignment = VerticalAlignment.Top;
        content.Children.Add(bottom);

        var button = new Button { Content = content, Margin = new Thickness(0, 0, 10, 10) };
        button.SetResourceReference(StyleProperty, "TileButton");
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        return (button, curve, badge);
    }

    private void RebuildCustomTiles()
    {
        CustomGrid.Children.Clear();
        foreach (var preset in _state.Customs)
        {
            var (button, curve, badge) = MakeTile(preset.Name, preset.Gains);
            // Keep the curve clear of the edit and delete buttons in the corner.
            curve.Margin = new Thickness(0, 0, 58, 0);
            button.Click += (_, _) => _controller.PickCustom(preset);
            button.Tag = (preset, curve, badge);

            var edit = IconButton(EditIcon(), $"Edit {preset.Name}", Accent);
            edit.Click += (_, _) => OpenEditor(preset);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 16, 0),
            };
            actions.Children.Add(edit);
            if (!preset.IsDefault) // Default can't be deleted: Auto falls back to it.
            {
                var delete = IconButton(DeleteIcon(), $"Delete {preset.Name}", Danger);
                delete.Click += async (_, _) => await ConfirmDeleteAsync(preset);
                actions.Children.Add(delete);
            }

            var cell = new Grid();
            cell.Children.Add(button);
            cell.Children.Add(actions);
            CustomGrid.Children.Add(cell);
        }

        var add = new Button { Margin = new Thickness(0, 0, 10, 10), BorderBrush = Frozen(Color.FromRgb(0x55, 0x55, 0x66)), Background = Brushes.Transparent };
        add.SetResourceReference(StyleProperty, "TileButton");
        System.Windows.Automation.AutomationProperties.SetName(add, "New preset");
        var plus = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        plus.Children.Add(new Path { Data = Geometry.Parse("M8,0 V16 M0,8 H16"), Stroke = Brushes.Gainsboro, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center });
        plus.Children.Add(new TextBlock { Text = "New preset", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), Foreground = Brushes.Gainsboro });
        add.Content = plus;
        add.Click += (_, _) => OpenEditor(null);
        CustomGrid.Children.Add(add);

        RefreshSelection();
    }

    private static Button IconButton(UIElement icon, string label, Brush color)
    {
        var b = new Button { Content = icon, ToolTip = label.Split(' ')[0], Foreground = color, Margin = new Thickness(2, 0, 0, 0) };
        b.SetResourceReference(StyleProperty, "IconButton");
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        return b;
    }

    private static Path EditIcon() => new Path
    {
        Data = Geometry.Parse("M11,2 L14,5 L6,13 L3,13 L3,10 Z"), StrokeThickness = 1.5, Width = 13, Height = 13, Stretch = Stretch.Uniform,
    }.WithStroke();

    private static Path DeleteIcon() => new Path
    {
        Data = Geometry.Parse("M2.5,4 H13.5 M6,4 V2.5 H10 V4 M4,4 L4.7,13.5 H11.3 L12,4"), StrokeThickness = 1.5, Width = 13, Height = 13, Stretch = Stretch.Uniform,
    }.WithStroke();

    private void RefreshSelection()
    {
        var custom = _state.ActiveCustom;
        foreach (var (genre, (button, curve, badge)) in _genreTiles)
            StyleTile(button, curve, badge, !_isEditorOpen && custom is null && genre == _state.Genre);

        foreach (var cell in CustomGrid.Children.OfType<Grid>())
        {
            var button = cell.Children.OfType<Button>().First();
            var (preset, curve, badge) = ((CustomPreset, MiniCurve, TextBlock))button.Tag;
            var selected = !_isEditorOpen && ReferenceEquals(preset, custom);
            StyleTile(button, curve, badge, selected);
            // Your presets are manual, except Default when Auto falls back to it because no genre was found.
            if (!preset.IsDefault) badge.Text = "";
            if (selected && preset.IsDefault && _state.ShowNotFound)
            {
                button.Background = FallbackBg;
                button.BorderBrush = FallbackColor;
                curve.Stroke = FallbackColor;
            }
        }
    }

    private void StyleTile(Button button, MiniCurve curve, TextBlock badge, bool selected)
    {
        button.Background = selected ? SelectedBg : NormalBg;
        button.BorderBrush = selected ? SelectedBorder : NormalBorder;
        button.BorderThickness = new Thickness(selected ? 1.5 : 1);
        curve.Stroke = selected ? SelectedCurve : NormalCurve;
        badge.Text = selected && _state.AutoMode ? "AUTO" : "";
    }

    // ---------- Editor ----------

    private const double TrackHeight = 180, WideTrackMax = 420;
    private static readonly Brush ZeroValueBrush = Frozen(Color.FromRgb(0xA9, 0xA9, 0xB6));
    private static readonly Brush BandLabelBrush = Frozen(Color.FromRgb(0xCF, 0xCF, 0xD8));
    private readonly List<BandRail> _rails = [];

    private void BuildSliders()
    {
        for (var i = 0; i < EqBands.Count; i++)
        {
            var index = i;
            var color = Frozen(EqVisualizer.ColorAt(i / (double)(EqBands.Count - 1)));
            var value = new TextBlock
            {
                FontSize = 15, FontWeight = FontWeights.Bold, Height = 20, Margin = new Thickness(0, 0, 0, 10),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var rail = new BandRail { Fill = color, Height = TrackHeight };
            var slider = new Slider
            {
                Style = (Style)FindResource("BandSlider"), Foreground = color,
                Minimum = EqPreset.MinGain, Maximum = EqPreset.MaxGain, Height = TrackHeight, Width = 28,
                TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 3,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            System.Windows.Automation.AutomationProperties.SetName(slider, $"{EqBands.Label(EqBands.Frequencies[i])} Hz band");
            slider.ValueChanged += (_, e) =>
            {
                _draft[index] = e.NewValue;
                ShowValue(value, rail, e.NewValue);
                if (_isEditorOpen) _state.PreviewGains = _draft.ToArray();
            };
            var label = new TextBlock
            {
                Text = EqBands.Label(EqBands.Frequencies[i]), FontSize = 15, Foreground = BandLabelBrush,
                Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            };
            var track = new Grid();
            track.Children.Add(rail);
            track.Children.Add(slider);
            var column = new StackPanel();
            column.Children.Add(value);
            column.Children.Add(track);
            column.Children.Add(label);
            SliderGrid.Children.Add(column);
            _sliders.Add((slider, value));
            _rails.Add(rail);
            ShowValue(value, rail, 0);
        }
    }

    private static void ShowValue(TextBlock text, BandRail rail, double v)
    {
        text.Text = FormatDb(v);
        text.Foreground = v == 0 ? ZeroValueBrush : Brushes.White;
        rail.Value = v;
    }

    // Maximized, the editor fills the right column: the tracks grow (up to 420 px) and stay centred.
    // In the normal window the editor sizes to its content, so the tracks stay at 180 px.
    private void OnSliderHostSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTrackHeight();

    private void UpdateTrackHeight()
    {
        // Value (20 + 10) and frequency (10 + 20) rows around each track.
        var height = _isWide == true ? Math.Clamp(Math.Floor(SliderHost.ActualHeight - 70), TrackHeight, WideTrackMax) : TrackHeight;
        if (Math.Abs(SliderScale.Height - height) < 1) return;
        SliderScale.Height = height;
        foreach (var (slider, _) in _sliders) slider.Height = height;
        foreach (var rail in _rails) rail.Height = height;
    }

    private static string FormatDb(double v) => v > 0 ? $"+{v:0}" : $"{v:0}";

    private void OpenEditor(CustomPreset? preset)
    {
        _editing = preset;
        var start = preset?.Gains ?? _state.Gains;
        _isEditorOpen = false; // Don't preview while loading values.
        for (var i = 0; i < EqBands.Count; i++) _sliders[i].Slider.Value = start[i];
        for (var i = 0; i < EqBands.Count; i++) ShowValue(_sliders[i].Value, _rails[i], _sliders[i].Slider.Value);
        _isEditorOpen = true;
        _state.PreviewGains = _draft.ToArray();

        var isDefault = preset is { IsDefault: true };
        EditorTitle.Text = preset is null ? "New preset" : isDefault ? "Edit Default" : "Edit preset";
        EditorSaveButton.Content = preset is null ? "Save" : "Save changes";
        EditorDeleteButton.Visibility = preset is null || isDefault ? Visibility.Collapsed : Visibility.Visible;
        EditorName.Text = preset?.Name ?? _controller.SuggestName();
        EditorName.IsReadOnly = isDefault;
        EditorName.ToolTip = isDefault ? "Default can't be renamed" : null;
        EditorHint.Text = isDefault ? DefaultHint : NormalHint;
        BrowsePanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        EditorPanel.Visibility = Visibility.Visible;
        _state.Status = preset is null ? "Creating a new preset"
            : isDefault ? "Editing Default, the preset used whenever no genre is found"
            : $"Editing \"{preset.Name}\"";
        RefreshSelection();
        if (isDefault) return;
        EditorName.Focus();
        EditorName.SelectAll();
    }

    private void CloseEditor()
    {
        _isEditorOpen = false;
        _editing = null;
        _state.PreviewGains = null;
        EditorPanel.Visibility = Visibility.Collapsed;
        BrowsePanel.Visibility = Visibility.Visible;
        RefreshSelection();
    }

    private void OnEditorCancel(object sender, RoutedEventArgs e)
    {
        CloseEditor();
        _state.Status = "Ready";
    }

    private void OnEditorSave(object sender, RoutedEventArgs e)
    {
        var error = _controller.SaveCustom(_editing, EditorName.Text, _draft.ToArray());
        if (error is not null)
        {
            _state.Status = error;
            return;
        }
        CloseEditor();
    }

    private async void OnEditorDelete(object sender, RoutedEventArgs e)
    {
        if (_editing is { } preset && await ConfirmDeleteAsync(preset)) CloseEditor();
    }

    private async Task<bool> ConfirmDeleteAsync(CustomPreset preset)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = $"Delete \"{preset.Name}\"?",
            Content = ReferenceEquals(_state.ActiveCustom, preset)
                ? "You're using it right now, so the equalizer goes back to Auto. This can't be undone."
                : "This can't be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            Owner = this,
        };
        if (await box.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return false;
        _controller.DeleteCustom(preset);
        return true;
    }

    // ---------- State, banner, overlay ----------

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.Genre):
            case nameof(AppState.ActiveCustom):
            case nameof(AppState.AutoMode):
            case nameof(AppState.ShowNotFound):
                RefreshSelection();
                break;
            case nameof(AppState.ApoState):
                RefreshApoBanner();
                break;
        }
    }

    private void RefreshApoBanner()
    {
        ApoBanner.Visibility = _state.ApoNeedsAttention ? Visibility.Visible : Visibility.Collapsed;
        switch (_state.ApoState)
        {
            case ApoState.NotInstalled:
                ApoTitle.Text = "Install Equalizer APO to hear the changes";
                ApoMessage.Text = "It's the free system-wide equalizer AutoEqualizer controls. During setup, tick the "
                                  + "speakers or headphones you use, then restart Windows and press Check again.";
                ApoActionButton.Content = StorePackage.IsPackaged ? "Set up" : "Download";
                break;
            case ApoState.NeedsPermission:
                ApoTitle.Text = "Allow AutoEqualizer to change Equalizer APO's settings";
                ApoMessage.Text = "Windows will ask for administrator permission once.";
                ApoActionButton.Content = StorePackage.IsPackaged ? "Set up" : "Allow access";
                break;
        }
    }

    private void OnApoAction(object sender, RoutedEventArgs e)
    {
        if (StorePackage.IsPackaged)
            SetupRequested?.Invoke(this, EventArgs.Empty);
        else if (_state.ApoState == ApoState.NotInstalled)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ApoService.DownloadUrl) { UseShellExecute = true });
        else
            _controller.FixApoPermissions();
    }

    private void OnApoRecheck(object sender, RoutedEventArgs e) => _controller.CheckApo();

    private void OnOverlayMode(object sender, RoutedEventArgs e) => _state.OverlayVisible = true;

    // ---------- Settings ----------

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        if (SettingsPanel.Visibility == Visibility.Visible)
        {
            CloseSettings();
            return;
        }
        if (_isEditorOpen) CloseEditor();
        BrowsePanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Visible;
    }

    private void OnSettingsDone(object sender, RoutedEventArgs e) => CloseSettings();

    private void CloseSettings()
    {
        SettingsPanel.Visibility = Visibility.Collapsed;
        BrowsePanel.Visibility = Visibility.Visible;
    }

    private void OnClearCache(object sender, RoutedEventArgs e) => _controller.ClearGenreCache();

    private void OnOpenLink(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing the window keeps the app running in the tray.
        if (!AllowClose)
        {
            e.Cancel = true;
            if (_isEditorOpen) CloseEditor();
            Hide();
        }
        base.OnClosing(e);
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

internal static class PathExtensions
{
    /// <summary>Icon paths take their colour from the button they sit in.</summary>
    public static Path WithStroke(this Path p)
    {
        p.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Control.Foreground))
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1),
        });
        p.StrokeLineJoin = PenLineJoin.Round;
        p.StrokeStartLineCap = PenLineCap.Round;
        p.StrokeEndLineCap = PenLineCap.Round;
        return p;
    }
}
