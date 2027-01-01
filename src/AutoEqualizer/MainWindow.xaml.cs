using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;
using AutoEqualizer.Themes;
using AutoEqualizer.Why;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace AutoEqualizer;

public partial class MainWindow : FluentWindow
{
    private static Brush SelectedBg => ThemeManager.FrozenBrush(ThemeManager.Current.CardActive);
    private static Brush NormalBg => ThemeManager.FrozenBrush(ThemeManager.Current.Card);
    private static Brush SelectedBorder => ThemeManager.FrozenBrush(ThemeManager.Current.Accent);
    private static Brush NormalBorder => ThemeManager.FrozenBrush(ThemeManager.Current.Line);
    private static Brush SelectedCurve => ThemeManager.FrozenBrush(ThemeManager.Current.Accent);
    private static Brush NormalCurve => ThemeManager.FrozenBrush(ThemeManager.Current.Muted);
    private static Brush FallbackBg => ThemeManager.FrozenBrush(ThemeManager.Current.WarnSoft);
    private static Brush FallbackColor => ThemeManager.FrozenBrush(ThemeManager.Current.WarnInk);
    private const string NormalHint = "Move each band and watch the curve above. You hear it live. Using one of your presets turns Auto off.";
    private const string DefaultHint = "Default plays whenever a song has no genre, and Auto stays as it is. You can change how it sounds, but not rename or delete it.";

    private readonly AppState _state;
    private readonly AutoEqController _controller;
    private readonly PreviewThrottle _dnaChanges;
    private bool _syncingDna;
    private bool _syncingTheme;
    private Action<IReadOnlyList<double>>? _learnOnSave;
    private PresetDraft? _editorDraft;
    private readonly Dictionary<Genre, (Button Button, MiniCurve Curve, TextBlock Badge)> _genreTiles = new();
    private readonly double[] _draft = new double[EqBands.Count];
    private readonly List<(Slider Slider, TextBlock Value, TextBlock Label)> _sliders = [];
    private int _selectedBand;
    private CustomPreset? _editing;
    private Genre? _editingGenre;
    private readonly Dictionary<Genre, Button> _genreOptions = new();
    private ChoiceScope _scope = ChoiceScope.Song;
    private DateTime _genreMenuClosedAt;
    private bool _isEditorOpen;

    /// <summary>Set by the app when it is really exiting, so closing doesn't just hide to the tray.</summary>
    public bool AllowClose { get; set; }

    /// <summary>The Store build opens its step-by-step setup screen instead of a bare download link.</summary>
    public event EventHandler? SetupRequested;

    /// <summary>Active segment of the EQ | Original segmented control. Exposed for UI tests.</summary>
    internal string BypassActiveState => _state.HearingBypass ? "Original" : "EQ";

    public MainWindow(AppState state, AutoEqController controller)
    {
        _state = state;
        _controller = controller;
        _dnaChanges = new PreviewThrottle(ApplyDnaControls);
        ThemeManager.EnsureResources();
        ApplyThemeFromState();
        DataContext = state;
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width > 0 && workArea.Height > 0)
        {
            Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 24));
            Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 24));
        }
        SyncThemeControls();
        RefreshAmbientTint();
        ThemeManager.Changed += OnThemeResourcesChanged;
        PreferenceCard.Model = LearningSection.Model = _controller.Learning;
        UsualSection.Model = _controller.Usual;
        PreferenceCard.IsVisibleChanged += (_, _) =>
        {
            StatusLine.Visibility = SettingsStatus.Visibility = PreferenceCard.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            Dispatcher.BeginInvoke(UpdateLayoutMode, System.Windows.Threading.DispatcherPriority.Loaded);
        };
        PreferenceCard.SizeChanged += (_, _) => UpdateAdaptiveHeights();
        Body.SizeChanged += (_, _) => UpdateAdaptiveHeights();
        NowPlayingCard.SizeChanged += (_, _) => UpdateAdaptiveHeights();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) StopComparingDraft(); // The overlay took its place.
        };
        HeadphoneBanner.IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(UpdateLayoutMode, System.Windows.Threading.DispatcherPriority.Loaded);
        HeadphoneBanner.SizeChanged += (_, _) => UpdateAdaptiveHeights();
        ApoBanner.IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(UpdateLayoutMode, System.Windows.Threading.DispatcherPriority.Loaded); // After the new layout.
        ApoBanner.SizeChanged += (_, _) => UpdateAdaptiveHeights();

        foreach (var genre in GenreInfo.All.Where(g => g != Genre.Flat))
        {
            var (button, curve, badge) = MakeTile(genre.DisplayName(), state.GenrePresets.GainsFor(genre));
            button.Click += (_, _) =>
            {
                _hoveredTile = null;
                MainEq.HoverGains = null;
                _controller.PickGenre(genre);
            };
            AttachHoverPreview(button, () => _state.GenrePresets.GainsFor(genre), () => _state.ActiveCustom is null && _state.Genre == genre);
            _genreTiles[genre] = (button, curve, badge);
            PresetGrid.Children.Add(WithHoverPencil(button, genre));

            var option = new Button { Content = genre.DisplayName() };
            option.SetResourceReference(StyleProperty, "MenuOption");
            option.Click += (_, _) =>
            {
                GenreMenu.IsOpen = false;
                if (_isEditorOpen) CloseEditor();
                _controller.ChooseGenre(genre, _scope);
            };
            _genreOptions[genre] = option;
            GenreOptions.Children.Add(option);
        }

        // Right edges aligned, just under the label (the menu has a 14 px margin for its shadow, not counted in popup.Width).
        GenreMenu.CustomPopupPlacementCallback = (popup, target, _) =>
            [new CustomPopupPlacement(new Point(target.Width - popup.Width - 14 * _scale, target.Height - 8 * _scale), PopupPrimaryAxis.Horizontal)];

        MainEq.Live = controller;
        BuildSliders();
        WhyPanel.Done += (_, _) => CloseWhy();
        WhyPanel.Shown += ShowInGraph;
        WhyPanel.TabChosen += OpenWhy;
        WhyPanel.Song.NotNow += (_, _) => CloseWhy();
        WhyPanel.Song.TurnedOn += (_, _) => _state.ListenToSongs = true;
        WhyPanel.Song.Retried += (_, _) => _controller.ListenAgain();
        WhyPanel.Song.Answered += choice => _controller.AnswerOffer(choice);
        WhyPanel.Song.BlindRequested += (_, _) => OpenEasingTest();
        WhyPanel.Song.AutomaticChanged += on => _state.EaseAutomatically = on;
        WhyPanel.Song.ZoneChanged += (_, _) => ShowSongInGraph();
        controller.LayersChanged += (_, _) => RefreshWhy();
        RefreshSongButton();
        RefreshEasingTest();
        state.PropertyChanged += OnStateChanged;
        state.Customs.CollectionChanged += (_, _) => RebuildCustomTiles();
        RebuildCustomTiles();
        RefreshSelection();
        RefreshApoBanner();
        RefreshCalibration();
        RefreshDnaControls();
        RefreshBypass();
        RefreshOutputSummary();
        RefreshLegendIsolation();
        BrowsePanel.SizeChanged += (_, _) => UpdateCatalogColumns();
        BrowsePanel.IsVisibleChanged += (_, _) =>
        {
            if (Body.IsVisible) UpdateLayoutMode();
        };
        PresetSplitter.DragCompleted += (_, _) => RememberSplit();
        PresetSplitter.KeyUp += (_, _) => RememberSplit();
        PresetSplitter.MouseDoubleClick += (_, e) =>
        {
            e.Handled = true;
            _presetShare = DefaultShare;
            UpdateLayoutMode();
        };
        StateChanged += (_, _) => SyncStudioCatalog();
        LoungePanel.Bind(_state, _controller);
        LoungePanel.StudioRequested += (_, _) => ExitLounge(focusButton: true);
        LoungePanel.OverlayRequested += (_, _) => _state.OverlayVisible = true;
        LoungePanel.AssistantRequested += (s, _) => OnAssistant(s ?? this, new RoutedEventArgs());
        LoungePanel.OverrideCallRequested += (_, _) => _controller.OverrideCall();
        SyncViewMode();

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
    private bool? _isCompact;
    private double _scale = 1;
    private double _loungeScale = 1;
    private Button? _hoveredTile;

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
        var logicalWidth = (ActualWidth > 0 ? ActualWidth : Width) / text;
        var logicalHeight = (ActualHeight > 0 ? ActualHeight : Height) / text;
        ApplyLayoutMode(logicalWidth, logicalHeight, text);
    }

    internal void ApplyLayoutMode(double logicalWidth, double logicalHeight, double text)
    {
        if (Math.Abs(text - _loungeScale) > 0.001)
        {
            _loungeScale = text;
            LoungePanel.LayoutTransform = text == 1 ? Transform.Identity : new ScaleTransform(text, text);
        }
        var browsing = BrowsePanel.Visibility == Visibility.Visible;
        var wide = logicalWidth >= (browsing ? 1024 : WideWidth);
        double bannerHeight = 0;
        if (ApoBanner.Visibility == Visibility.Visible && Body.Children.Contains(ApoBanner))
            bannerHeight += ApoBanner.ActualHeight > 0 ? ApoBanner.ActualHeight : 82;
        if (HeadphoneBanner.Visibility == Visibility.Visible)
            bannerHeight += HeadphoneBanner.ActualHeight > 0 ? HeadphoneBanner.ActualHeight : 72;
        double prefHeight = PreferenceCard.IsVisible
            ? (PreferenceCard.ActualHeight > 0 ? PreferenceCard.ActualHeight : 86) : 0;
        var effectiveHeight = logicalHeight - (bannerHeight + prefHeight + CatalogGrowth) / text;
        var compact = !wide && (logicalWidth < 740 || effectiveHeight < 680);
        var scale = text * (wide ? WideTextBoost : 1);
        if (Math.Abs(scale - _scale) > 0.001)
        {
            _scale = scale;
            Body.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        }
        bool wideChanged = wide != _isWide;
        bool compactChanged = compact != _isCompact;
        _isCompact = compact;
        ConfigureSplit(wide, browsing, logicalWidth * text / scale - Body.Margin.Left - Body.Margin.Right);
        if (!wideChanged && !compactChanged)
        {
            UpdateAdaptiveHeights();
            return;
        }
        _isWide = wide;

        if (wideChanged)
        {
            // Wide: song and EQ on the left, presets (or the editor / explanation) in a column on the right.
            foreach (var panel in new FrameworkElement[] { BrowsePanel, EditorPanel, WhyPanel })
            {
                Grid.SetColumn(panel, wide ? 1 : 0);
                Grid.SetRow(panel, wide ? 0 : 3);
                Grid.SetRowSpan(panel, wide ? 4 : 1);
                panel.Margin = wide ? new Thickness(20, 0, 0, 0) : new Thickness(0, compact ? 8 : 10, 0, 0);
            }
            UpdateCatalogColumns();
        }
        else if (!wide)
        {
            var top = compact ? 8 : 10;
            foreach (var panel in new FrameworkElement[] { BrowsePanel, EditorPanel, WhyPanel })
                panel.Margin = new Thickness(0, top, 0, 0);
        }

        if (!wide) Resources["TileHeight"] = compact ? 58.0 : 72.0;
        UpdateCatalogColumns();
        Resources["CoverSize"] = compact ? 64.0 : 82.0;
        TrackTitleText.FontSize = compact ? 19 : 22;
        NowPlayingCard.Padding = new Thickness(SectionInset, compact ? 6 : wide ? 18 : 11, SectionInset, compact ? 6 : wide ? 18 : 10);
        StatusLine.Margin = new Thickness(SectionInset, wide ? 14 : 8, SectionInset, 0);
        StudioArtist.Margin = new Thickness(0, compact ? 3 : wide ? 9 : 6, 0, 0);
        OutputSummaryBar.Margin = new Thickness(0, compact ? 4 : wide ? 10 : 7, 12, 0);
        EarChip.Margin = SessionChip.Margin = AudioContextChip.Margin =
            new Thickness(0, compact ? 6 : wide ? 14 : 10, 12, 0);
        if (EqCard.Visibility == Visibility.Visible)
            Body.RowDefinitions[2].MinHeight = compact ? CompactCurveMinHeight : CurveMinHeight;

        RefreshSelection();
        UpdateAdaptiveHeights();
    }

    private void UpdateAdaptiveHeights()
    {
        UpdateTrackHeight();
        UpdateBrowseHeight();
        UpdateWhyHeight();
    }

    /// <summary>Keeps preset cards bounded above the status line, scrolling cleanly when contextual banners or extra personal presets need room.</summary>
    private void UpdateBrowseHeight()
    {
        if (_isWide == true)
        {
            BrowsePanel.Height = double.NaN;
            BrowsePanel.MaxHeight = double.PositiveInfinity;
            return;
        }
        var free = BodyRoom();
        if (free <= 0) return;
        free -= Body.RowDefinitions[0].ActualHeight + Body.RowDefinitions[1].ActualHeight + Body.RowDefinitions[2].MinHeight;
        // Same footprint for either list, plus what the window grew for the catalog, so opening it never moves the EQ.
        var target = Math.Min((_isCompact == true ? 126 : 140) + CatalogGrowth / _scale, Math.Max(0, free - BrowsePanel.Margin.Top));
        if (double.IsInfinity(BrowsePanel.MaxHeight) || Math.Abs(BrowsePanel.MaxHeight - target) >= 0.5)
            BrowsePanel.MaxHeight = target;
        BrowsePanel.Height = target;
    }

    /// <summary>Keeps the explanation of the sound inside the window: it gets what the song, the EQ and the status line leave free.</summary>
    private void UpdateWhyHeight()
    {
        UpdateTrackHeight();
        var free = BodyRoom();
        if (_isWide != true) free -= Body.RowDefinitions[0].ActualHeight + Body.RowDefinitions[1].ActualHeight + Body.RowDefinitions[2].MinHeight;
        WhyPanel.MaxHeight = Math.Max(150, free - WhyPanel.Margin.Top);
    }

    /// <summary>The height for everything above the status line, in the units the content is laid out in.</summary>
    private double BodyRoom() =>
        ((Grid)Body.Parent).RowDefinitions[1].ActualHeight / _scale - Body.Margin.Top - Body.Margin.Bottom - Body.RowDefinitions[4].ActualHeight;

    private void AttachHoverPreview(Button tile, Func<IReadOnlyList<double>> gains, Func<bool> isSelected)
    {
        void Show()
        {
            if (_isEditorOpen || WhyPanel.IsOpen) return;
            _hoveredTile = tile;
            MainEq.HoverGains = isSelected() ? null : gains();
        }
        void Clear()
        {
            if (!ReferenceEquals(_hoveredTile, tile)) return;
            _hoveredTile = null;
            MainEq.HoverGains = null;
        }
        tile.MouseEnter += (_, _) => Show();
        tile.MouseLeave += (_, _) => Clear();
        tile.GotKeyboardFocus += (_, _) => Show();
        tile.LostKeyboardFocus += (_, _) => Clear();
    }

    // ---------- Preset cards ----------

    private static (Button, MiniCurve, TextBlock) MakeTile(string name, IReadOnlyList<double> gains)
    {
        var curve = new MiniCurve { Gains = gains, Stroke = NormalCurve };
        var title = new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var badge = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(TextBlock.ForegroundProperty, "AeAccentBrush");
        var bottom = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 7) };
        DockPanel.SetDock(badge, Dock.Right);
        bottom.Children.Add(badge);
        bottom.Children.Add(title);

        var content = new Grid();
        content.Children.Add(curve);
        content.Children.Add(bottom);

        var button = new Button { Content = content };
        button.SetResourceReference(MarginProperty, "TileSpacing");
        button.SetResourceReference(StyleProperty, "TileButton");
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        return (button, curve, badge);
    }

    /// <summary>A genre card with a pencil that shows on hover or keyboard focus, so ten pencils don't clutter the window.</summary>
    private Grid WithHoverPencil(Button tile, Genre genre) => WithPencil(tile, genre.DisplayName(), () => OpenGenreEditor(genre));

    private Grid WithPencil(Button tile, string name, Action open)
    {
        var edit = IconButton(EditIcon(), $"Edit {name}", "AeAccentBrush");
        edit.HorizontalAlignment = HorizontalAlignment.Right;
        edit.VerticalAlignment = VerticalAlignment.Top;
        edit.SetResourceReference(MarginProperty, "TileTools");
        edit.Opacity = 0;
        edit.Click += (_, _) => open();

        var cell = new Grid();
        cell.Children.Add(tile);
        cell.Children.Add(edit);
        void Refresh() => edit.Opacity = cell.IsMouseOver || edit.IsKeyboardFocused ? 1 : 0;
        cell.MouseEnter += (_, _) => Refresh();
        cell.MouseLeave += (_, _) => Refresh();
        edit.IsKeyboardFocusedChanged += (_, _) => Refresh();
        return cell;
    }

    private void RebuildCustomTiles()
    {
        _hoveredTile = null;
        MainEq.HoverGains = null;
        CustomGrid.Children.Clear();
        foreach (var preset in _state.Customs)
        {
            var (button, curve, badge) = MakeTile(preset.Name, preset.Gains);
            button.Click += (_, _) =>
            {
                _hoveredTile = null;
                MainEq.HoverGains = null;
                _controller.PickCustom(preset);
            };
            AttachHoverPreview(button, () => preset.Gains, () => ReferenceEquals(_state.ActiveCustom, preset));
            button.Tag = (preset, curve, badge);

            var edit = IconButton(EditIcon(), $"Edit {preset.Name}", "AeAccentBrush");
            edit.Click += (_, _) => OpenEditor(preset);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
            };
            actions.SetResourceReference(MarginProperty, "TileTools");
            actions.Children.Add(edit);
            if (!preset.IsDefault) // Default can't be deleted: Auto falls back to it.
            {
                var delete = IconButton(DeleteIcon(), $"Delete {preset.Name}", "AeDangerBrush");
                delete.Click += async (_, _) => await ConfirmDeleteAsync(preset);
                actions.Children.Add(delete);
            }

            var cell = new Grid();
            cell.Children.Add(button);
            cell.Children.Add(actions);
            CustomGrid.Children.Add(cell);
        }

        var add = new Button { Background = Brushes.Transparent };
        add.SetResourceReference(MarginProperty, "TileSpacing");
        add.SetResourceReference(StyleProperty, "TileButton");
        add.SetResourceReference(BorderBrushProperty, "AeLineStrongBrush");
        System.Windows.Automation.AutomationProperties.SetName(add, "New preset");
        var plus = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var plusPath = new Path { Data = Geometry.Parse("M8,0 V16 M0,8 H16"), StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center };
        plusPath.SetResourceReference(Shape.StrokeProperty, "AeMutedBrush");
        var plusLabel = new TextBlock { Text = "New preset", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
        plusLabel.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
        plus.Children.Add(plusPath);
        plus.Children.Add(plusLabel);
        add.Content = plus;
        add.Click += (_, _) => OpenEditor(null);
        CustomGrid.Children.Add(add);

        RefreshSelection();
        if (IsLoaded) { UpdateBrowseHeight(); UpdateCatalogColumns(); FitWindowToCatalog(); }
    }

    private static Button IconButton(UIElement icon, string label, string foregroundResourceKey)
    {
        var b = new Button { Content = icon, ToolTip = label.Split(' ')[0], Margin = new Thickness(2, 0, 0, 0) };
        b.SetResourceReference(StyleProperty, "IconButton");
        b.SetResourceReference(Control.ForegroundProperty, foregroundResourceKey);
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

    private void OnNewFavorite(object sender, RoutedEventArgs e) => OpenEditor(null);

    private bool _studioMaximized;
    private bool _windowedCatalog;

    // Leave space for the longest header, its margins, the splitter and a scrollbar.
    private const double MinPresetPane = 340;
    private const double MinEqPane = 480;
    private const double DefaultShare = .38;
    // Keeps the song and the status text off the window edge and the divider.
    private const double SectionInset = 10;
    private double _presetShare = DefaultShare;

    private void ConfigureSplit(bool wide, bool browsing, double width)
    {
        bool split = wide && browsing;
        PresetSplitter.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        // Maximized, the EQ always keeps 75% or more. A window goes from there to half and half.
        bool maximized = WindowState == WindowState.Maximized;
        // A maximized window is measured with the 8 px of each side that stay off the screen.
        double quarter = Math.Max(MinPresetPane, (maximized ? width - 16 : width) / 4);
        SideColumn.MinWidth = !split ? 0 : maximized ? MinPresetPane : quarter;
        SideColumn.MaxWidth = !split ? double.PositiveInfinity
            : maximized ? quarter : Math.Max(quarter, Math.Min(width / 2, width - MinEqPane));
        PresetSplitter.IsEnabled = SideColumn.MaxWidth - SideColumn.MinWidth > 1; // In a small screen both ends are the same.
        double beside = split ? SectionInset : 0;
        EqCard.Margin = new Thickness(0, !wide && _isCompact == true ? 8 : 10, beside, 0);
        NowPlayingCard.Margin = new Thickness(0, 0, beside, 0);
        if (!PresetSplitter.IsDragging)
            SideColumn.Width = new GridLength(split ? Math.Clamp(width * _presetShare, SideColumn.MinWidth, SideColumn.MaxWidth)
                : wide ? 760 : 0);
    }

    private void RememberSplit()
    {
        if (PresetSplitter.IsVisible && Body.ActualWidth > 0)
            _presetShare = SideColumn.Width.Value / Body.ActualWidth;
    }

    private const double SideTile = 136;

    private void UpdateCatalogColumns()
    {
        bool wide = _isWide == true;
        // Reserve scrollbar space even before it appears. Don't let it toggle the column count.
        var available = Math.Max(0, BrowsePanel.ActualWidth - (wide ? 20 : 32));
        var columns = wide ? 2
            : Math.Clamp((int)(available / 120), 1, 5);
        PresetGrid.Columns = CustomGrid.Columns = columns;
        FavoriteStrip.Columns = Math.Min(columns, 4);

        // The grid includes a trailing gutter on every cell. Cancel the outer one so
        // the first and last tiles line up with the heading and the toolbar.
        double gap = wide ? Math.Clamp(Math.Floor((available - 2 * SideTile) / 2), 10, 28) : 10;
        // Two square cards fill the column, unless that would leave less than two full rows in view.
        double rowRoom = (BrowsePanel.ActualHeight - CatalogHeader.ActualHeight - CatalogHeader.Margin.Bottom) / 2 - 10;
        double tile = Math.Max(SideTile, Math.Floor(Math.Min((available - gap) / 2, rowRoom)));
        if (wide && !Equals(Resources["TileHeight"], tile)) Resources["TileHeight"] = tile;
        BrowseContent.MaxWidth = wide ? Math.Max(300, columns * tile + (columns - 1) * gap) : double.PositiveInfinity;
        FavoriteStrip.Width = PresetGrid.Width = CustomGrid.Width = wide ? columns * (tile + gap) : double.NaN;
        var trailing = new Thickness(0, 0, -gap, 0);
        FavoriteStrip.Margin = trailing;
        PresetGrid.Margin = CustomGrid.Margin = wide ? trailing : new Thickness(0);
        var spacing = new Thickness(0, 0, gap, 10);
        if (!Equals(Resources["TileSpacing"], spacing))
        {
            Resources["TileSpacing"] = spacing;
            Resources["TileTools"] = new Thickness(0, 6, gap + 6, 0);
        }
    }

    private void SyncStudioCatalog()
    {
        if (_studioBounds != null || WindowState == WindowState.Minimized) return;
        bool maximized = WindowState == WindowState.Maximized;
        if (_studioMaximized == maximized) return;
        if (maximized) _windowedCatalog = PresetCatalog.Visibility == Visibility.Visible;
        _studioMaximized = maximized;
        UpdateCatalogColumns();
        ShowCatalog(maximized || _windowedCatalog);
    }

    private void OnCatalog(object sender, RoutedEventArgs e) =>
        ShowCatalog(PresetCatalog.Visibility != Visibility.Visible);

    private void ShowCatalog(bool open)
    {
        _hoveredTile = null;
        MainEq.HoverGains = null;
        PresetCatalog.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        FavoriteStrip.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        BrowseHeading.Text = open ? "All presets" : "Favorites";
        CatalogToggle.Content = open ? "Favorites" : $"All presets ({_genreTiles.Count + _state.Customs.Count})";
        BrowsePanel.ScrollToTop();
        UpdateCatalogColumns();
        FitWindowToCatalog();
    }

    private void RefreshFavorites(double scale)
    {
        if (PresetCatalog.Visibility != Visibility.Visible)
            CatalogToggle.Content = $"All presets ({_genreTiles.Count + _state.Customs.Count})";
        var active = (object?)_state.ActiveCustom ?? (_state.Genre == Genre.Flat
            ? _state.Customs.FirstOrDefault(p => p.IsDefault) : (object)_state.Genre);
        var list = new List<object> { Genre.Rock, Genre.Electronic };
        var personal = _state.Customs.FirstOrDefault(p => p.Name == "Bass Boost")
            ?? _state.Customs.FirstOrDefault(p => !p.IsDefault);
        if (_state.Customs.FirstOrDefault(p => p.IsDefault) is { } fallback) list.Add(fallback);
        if (personal != null) list.Add(personal);
        foreach (var genre in new[] { Genre.Jazz, Genre.Pop })
            if (list.Count < 4) list.Add(genre);
        if (active != null && !list.Contains(active)) list[2] = active;

        for (int i = 0; i < list.Count; i++)
        {
            var key = list[i];
            var custom = key as CustomPreset;
            var genre = key is Genre g ? g : Genre.Flat;
            var name = custom?.Name ?? genre.DisplayName();
            IReadOnlyList<double> Gains() => custom?.Gains ?? _state.GenrePresets.GainsFor(genre);
            bool selected = Equals(key, active);
            if (FavoriteStrip.Children.Count <= i || FavoriteStrip.Children[i] is not Grid existing ||
                !(custom != null ? ReferenceEquals(existing.Tag, key) : Equals(existing.Tag, key)))
            {
                var (tile, mini, hint) = MakeTile(name, Gains());
                tile.Tag = (mini, hint);
                tile.Click += (_, _) =>
                {
                    MainEq.HoverGains = null;
                    if (custom != null) _controller.PickCustom(custom);
                    else _controller.PickGenre(genre);
                };
                AttachHoverPreview(tile, Gains, () => custom != null ? ReferenceEquals(_state.ActiveCustom, custom)
                    : _state.ActiveCustom == null && _state.Genre == genre);
                var cell = WithPencil(tile, name, () =>
                {
                    if (custom != null) OpenEditor(custom);
                    else OpenGenreEditor(genre);
                });
                cell.Tag = key;
                if (FavoriteStrip.Children.Count > i) FavoriteStrip.Children.RemoveAt(i);
                FavoriteStrip.Children.Insert(i, cell);
            }
            var button = (Button)((Grid)FavoriteStrip.Children[i]).Children[0];
            var (curve, badge) = ((MiniCurve, TextBlock))button.Tag;
            curve.HeightPerDb = scale;
            curve.Gains = Gains();
            StyleTile(button, curve, badge, selected);
        }
    }

    private void RefreshSelection()
    {
        var custom = _state.ActiveCustom;
        var scale = CardScale.HeightPerDb(_genreTiles.Keys.Select(_state.GenrePresets.GainsFor).Concat(_state.Customs.Select(p => p.Gains)));
        RefreshFavorites(scale);
        foreach (var (genre, (button, curve, badge)) in _genreTiles)
        {
            curve.HeightPerDb = scale;
            var selected = !_isEditorOpen && custom is null && genre == _state.Genre;
            StyleTile(button, curve, badge, selected);
            // Narrow cards don't have room for the longer text beside "Electronic".
            if (selected && !_state.AutoMode) badge.Text = _isWide == true ? "YOUR PICK" : "YOURS";
            else if (!selected && _state.GenrePresets.IsEdited(genre)) badge.Text = "Edited";
        }

        foreach (var cell in CustomGrid.Children.OfType<Grid>())
        {
            var button = cell.Children.OfType<Button>().First();
            var (preset, curve, badge) = ((CustomPreset, MiniCurve, TextBlock))button.Tag;
            curve.HeightPerDb = scale;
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

    private const double TrackHeight = 180, WideTrackMax = 420, TrackMin = 110, CurveMinHeight = 156, CompactCurveMinHeight = 132;
    private static Brush ZeroValueBrush => ThemeManager.FrozenBrush(ThemeManager.Current.Muted);
    private static Brush ActiveValueBrush => ThemeManager.FrozenBrush(ThemeManager.Current.Ink);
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
                TickFrequency = 0.5, IsSnapToTickEnabled = true, SmallChange = 0.5, LargeChange = 3,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            System.Windows.Automation.AutomationProperties.SetName(slider, $"{EqBands.Label(EqBands.Frequencies[i])} Hz band");
            slider.GotKeyboardFocus += (_, _) => SelectEditorBand(index);
            slider.PreviewMouseDown += (_, _) => SelectEditorBand(index);
            slider.PreviewKeyDown += (_, e) => OnBandSliderKeyDown(index, e);
            slider.ValueChanged += (_, e) =>
            {
                _draft[index] = e.NewValue;
                ShowValue(value, rail, _draft[index]);
                if (!_isEditorOpen) return;
                _selectedBand = index;
                RefreshSelectedBandBar();
                _state.PreviewGains = _draft.ToArray();
                RefreshReset();
                RefreshDraftComparison();
            };
            var label = new TextBlock
            {
                Text = EqBands.Label(EqBands.Frequencies[i]), FontSize = 14.5,
                Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
            var track = new Grid();
            track.Children.Add(rail);
            track.Children.Add(slider);
            var column = new StackPanel();
            column.Children.Add(value);
            column.Children.Add(track);
            column.Children.Add(label);
            SliderGrid.Children.Add(column);
            _sliders.Add((slider, value, label));
            _rails.Add(rail);
            ShowValue(value, rail, 0);
        }
    }

    private void SelectEditorBand(int index)
    {
        _selectedBand = Math.Clamp(index, 0, EqBands.Count - 1);
        RefreshSelectedBandBar();
    }

    private void OnBandSliderKeyDown(int index, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case System.Windows.Input.Key.Left:
                if (index > 0) _sliders[index - 1].Slider.Focus();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Right:
                if (index < _sliders.Count - 1) _sliders[index + 1].Slider.Focus();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.D0:
            case System.Windows.Input.Key.NumPad0:
            case System.Windows.Input.Key.Delete:
                _sliders[index].Slider.Value = 0;
                e.Handled = true;
                break;
        }
    }

    private void OnSelectedBandStep(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string raw } || !double.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out var delta)) return;
        var slider = _sliders[_selectedBand].Slider;
        slider.Value = Math.Clamp(Math.Round(slider.Value + delta, 1), EqPreset.MinGain, EqPreset.MaxGain);
    }

    private void OnSelectedBandZero(object sender, RoutedEventArgs e) => _sliders[_selectedBand].Slider.Value = 0;

    private void RefreshSelectedBandBar()
    {
        if (_sliders.Count == 0) return;
        int hz = EqBands.Frequencies[_selectedBand];
        SelectedBandFreq.Text = hz >= 1000 ? $"{hz / 1000} kHz" : $"{hz} Hz";
        double current = _draft[_selectedBand];
        SelectedBandValue.Text = $"{FormatDb(current)} dB";
        if (_editorDraft is { } draft && !IsNewPreset)
        {
            double saved = draft.Start[_selectedBand];
            SelectedBandSaved.Text = Math.Abs(current - saved) > 0.001 ? $"Saved {FormatDb(saved)} dB" : "Matches saved";
        }
        else
        {
            SelectedBandSaved.Text = "←/→ band · 0 reset";
        }
        BandDownButton.IsEnabled = current > EqPreset.MinGain;
        BandUpButton.IsEnabled = current < EqPreset.MaxGain;
        BandZeroButton.IsEnabled = Math.Abs(current) > 0.001;
        for (var i = 0; i < _sliders.Count; i++)
        {
            bool active = i == _selectedBand;
            _sliders[i].Label.SetResourceReference(TextBlock.ForegroundProperty, active ? "AeAccentBrush" : "AeMutedBrush");
            _sliders[i].Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void RefreshSliderColors()
    {
        for (var i = 0; i < _sliders.Count; i++)
        {
            var color = Frozen(EqVisualizer.ColorAt(i / (double)(EqBands.Count - 1)));
            _sliders[i].Slider.Foreground = color;
            _rails[i].Fill = color;
            ShowValue(_sliders[i].Value, _rails[i], _sliders[i].Slider.Value);
        }
    }

    private static void ShowValue(TextBlock text, BandRail rail, double v)
    {
        text.Text = FormatDb(v);
        text.Foreground = v == 0 ? ZeroValueBrush : ActiveValueBrush;
        rail.Value = v;
    }

    private void OnEditorSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTrackHeight();

    /// <summary>
    /// Maximized, the editor fills the right column: the tracks grow (up to 420 px) and stay centred. In the normal window they
    /// are 180 px and give up some of it before the editor has to scroll. If the curve doesn't fit too, it's hidden: the sliders
    /// already show the same bands.
    /// </summary>
    private void UpdateTrackHeight()
    {
        if (EditorPanel.Visibility != Visibility.Visible || EditorContent.DesiredSize.Height == 0) return;
        var rest = EditorContent.DesiredSize.Height - SliderScale.DesiredSize.Height + SliderScale.Margin.Top + SliderScale.Margin.Bottom; // Everything but the tracks.
        double room;
        if (_isWide == true)
        {
            ShowCurve(true);
            EditorScroll.MaxHeight = double.PositiveInfinity;
            room = EditorScroll.ActualHeight;
        }
        else
        {
            var padding = EditorPanel.Padding.Top + EditorPanel.Padding.Bottom + EditorPanel.Margin.Top;
            var free = BodyRoom() - Body.RowDefinitions[0].ActualHeight - Body.RowDefinitions[1].ActualHeight - padding;
            var curveMin = _isCompact == true ? CompactCurveMinHeight : CurveMinHeight;
            var curve = free - curveMin >= rest + (IsComparingDraft ? TrackHeight : TrackMin);
            ShowCurve(curve);
            room = Math.Max(150, curve ? free - curveMin : free);
            EditorScroll.MaxHeight = room;
        }
        var height = Math.Clamp(Math.Floor(room - rest), TrackMin, _isWide == true ? WideTrackMax : TrackHeight);
        if (Math.Abs(SliderScale.Height - height) < 1) return;
        SliderScale.Height = height;
        foreach (var (slider, _, _) in _sliders) slider.Height = height;
        foreach (var rail in _rails) rail.Height = height;
    }

    private void ShowCurve(bool show)
    {
        EqCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Body.RowDefinitions[2].MinHeight = show ? (_isCompact == true ? CompactCurveMinHeight : CurveMinHeight) : 0;
    }

    private static string FormatDb(double v) => v.ToString("+0.#;-0.#;0", System.Globalization.CultureInfo.InvariantCulture);

    private void LoadSliders(IReadOnlyList<double> start)
    {
        _isEditorOpen = false; // Don't preview while loading values.
        for (var i = 0; i < EqBands.Count; i++)
        {
            _draft[i] = start[i];
            _sliders[i].Slider.Value = start[i];
            ShowValue(_sliders[i].Value, _rails[i], _draft[i]);
        }
        _selectedBand = 0;
        _isEditorOpen = true;
        _state.PreviewGains = _draft.ToArray();
        RefreshSelectedBandBar();
        RefreshDraftComparison();
    }

    /// <summary>Genres have no name or delete button to show, and get a reset button instead.</summary>
    private void ShowEditorFor(bool genre)
    {
        if (_state.LoungeMode) _state.LoungeMode = false;
        _hoveredTile = null;
        MainEq.HoverGains = null;
        _controller.Learning.Hide();
        AssistantButton.IsEnabled = false;
        _controller.ClearUndo(); // Undo beside "Editing…" would read as undoing the edit.
        EditorName.Visibility = genre ? Visibility.Collapsed : Visibility.Visible;
        EditorResetButton.Visibility = genre ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetRow(EditorActions, genre ? 0 : 1);
        EditorActions.Margin = new Thickness(0, genre ? 0 : 6, 0, 0);
        if (SettingsPanel.Visibility == Visibility.Visible) CloseSettings();
        BrowsePanel.Visibility = Visibility.Collapsed;
        CloseWhy(browse: false);
        SelectedBandBar.Visibility = Visibility.Visible;
        EditorPanel.Visibility = Visibility.Visible;
        RefreshSelectedBandBar();
        RefreshDraftComparison();
        RefreshSongButton();
        RefreshApoBanner();
    }

    private void OpenGenreEditor(Genre genre)
    {
        _editing = null;
        _editingGenre = genre;
        _editorDraft = _controller.Draft(genre, _state.GenrePresets.GainsFor(genre));
        _learnOnSave = _controller.BeginLearningEdit(genre, _editorDraft.Start);
        LoadSliders(_editorDraft.Start);
        EditorTitle.Text = $"Edit {genre.DisplayName()}";
        EditorKindText.Text = "Genre preset · Auto unchanged";
        EditorSaveButton.Content = "Save changes";
        EditorDeleteButton.Visibility = Visibility.Collapsed;
        _editorHint = $"You hear it live. Every {genre.DisplayName()} song uses this sound, and Auto stays as it is.";
        ShowEditorFor(genre: true);
        RefreshReset();
        _state.Status = $"Editing {genre.DisplayName()}";
        RefreshSelection();
    }

    private void RefreshReset()
    {
        if (_editingGenre != null && _editorDraft != null) EditorResetButton.IsEnabled = !_draft.SequenceEqual(_editorDraft.Original);
    }

    private void OnEditorReset(object sender, RoutedEventArgs e)
    {
        if (_editingGenre == null || _editorDraft == null) return;
        LoadSliders(_editorDraft.Original);
        RefreshReset();
    }

    private void OnAssistant(object sender, RoutedEventArgs e)
    {
        if (_controller.QuickVoiceActive || _state.InCall) return;
        if (_dnaChanges.Cancel()) ApplyDnaControls();
        var song = new SongHost
        {
            Track = () => _state.HasTrack && !_state.SpokenMode ? _state.TrackTitle : null,
            Ask = _controller.Ask,
            IsCurrent = _controller.IsCurrent,
            Compare = _controller.CompareFix,
            Keep = _controller.KeepFix,
            TurnOn = () => _state.ListenToSongs = true,
            Retry = _controller.ListenAgain,
            CanTune = _controller.CanCalibrate,
        };
        AssistantHost? host = null;
        host = new AssistantHost
        {
            Song = song,
            Preset = _state.GenreName,
            Genre = _controller.GenreInUse,
            Usual = _controller.Usual,
            Track = _state.HasTrack ? _state.TrackTitle : null,
            Basis = _controller.SessionBasis(),
            Session = _state.Session,
            Player = needsMusic => _controller.Compare(needsMusic),
            Compare = (suggested, after) => _controller.CompareSuggestion(host!.Basis, suggested, after),
            EndCompare = _controller.EndSuggestion,
            SetListening = _controller.SetListening,
        };
        var dialog = new AssistantWindow(host) { Owner = this };
        void OnLayersChanged(object? source, EventArgs args) =>
            host.Update(_state.GenreName, _state.HasTrack ? _state.TrackTitle : null, _controller.SessionBasis(), _controller.GenreInUse);
        void OnOutputChanged(object? source, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(AppState.MusicSource) or nameof(AppState.MusicElsewhere)) host.OnMusicChanged();
            if (args.PropertyName == nameof(AppState.Output) ||
                (args.PropertyName == nameof(AppState.InCall) && _state.InCall)) dialog.Close();
            else if (args.PropertyName is nameof(AppState.Ear) or nameof(AppState.Fit) or nameof(AppState.TrackTitle) or nameof(AppState.HasTrack)
                     or nameof(AppState.GenreName) or nameof(AppState.IsPlaying) or nameof(AppState.MusicSource)) song.OnChanged();
        }
        _controller.AssistantOpen = true;
        _state.PropertyChanged += OnOutputChanged;
        _controller.GenreChecked += song.OnChanged;
        _controller.LayersChanged += OnLayersChanged;
        try
        {
            if (dialog.ShowDialog() != true || dialog.Result is not { } session) return;
            if (!dialog.AsPreset) _controller.StartSession(session);
            else
            {
                var draft = _controller.DraftCurrent();
                Genre? source = _state.ActiveCustom == null ? draft.Source : null;
                // Device calibration and volume compensation must stay out of shared presets.
                OpenEditor(null, session.Apply(draft.Start), draft, source);
                _endSessionOnSave = true;
            }
        }
        finally
        {
            _controller.AssistantOpen = false;
            _state.PropertyChanged -= OnOutputChanged;
            _controller.SetListening(false);
            _controller.EndSuggestion();
            _controller.GenreChecked -= song.OnChanged;
            _controller.LayersChanged -= OnLayersChanged;
            if (dialog.OpenMySound && _controller.CanCalibrate) OnCalibrate(sender, e);
        }
    }

    // A preset made from a suggestion already has it. A session on top would add it twice.
    private bool _endSessionOnSave;

    private void OnResetAdjustment(object sender, RoutedEventArgs e) => _controller.ResetAdjustment();
    private void OnSaveAdjustment(object sender, RoutedEventArgs e) => _controller.SaveAdjustment();

    private void OnEndSession(object sender, RoutedEventArgs e) => _controller.EndSession();

    private void OpenEditor(CustomPreset? preset, double[]? suggestion = null, PresetDraft? assistantDraft = null,
        Genre? assistantGenre = null)
    {
        _editing = preset;
        _editingGenre = null;
        _editorDraft = assistantDraft ?? (preset is null ? _controller.DraftCurrent() : _controller.Draft(preset.Source, preset.Gains));
        Genre? source = assistantDraft != null ? assistantGenre :
            preset == null && _state.ActiveCustom == null ? _editorDraft.Source : null;
        _learnOnSave = _controller.BeginLearningEdit(source, _editorDraft.Start);
        LoadSliders(suggestion ?? _editorDraft.Start);

        var isDefault = preset is { IsDefault: true };
        EditorTitle.Text = preset is null ? "New preset" : isDefault ? "Edit Default" : "Edit preset";
        EditorKindText.Text = isDefault ? "Default preset · Auto unchanged" : "Personal preset · Turns Auto off";
        EditorSaveButton.Content = preset is null ? "Save" : "Save changes";
        EditorDeleteButton.Visibility = preset is null || isDefault ? Visibility.Collapsed : Visibility.Visible;
        EditorName.Text = preset?.Name ?? _controller.SuggestName();
        EditorName.IsReadOnly = isDefault;
        EditorName.ToolTip = isDefault ? "Default can't be renamed" : null;
        _editorHint = isDefault ? DefaultHint : NormalHint;
        ShowEditorFor(genre: false);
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
        StopComparingDraft();
        _learnOnSave = null;
        _editorDraft = null;
        _endSessionOnSave = false;
        AssistantButton.IsEnabled = !_state.InCall;
        _isEditorOpen = false;
        _editing = null;
        _editingGenre = null;
        _state.PreviewGains = null;
        EditorPanel.Visibility = Visibility.Collapsed;
        ShowCurve(true);
        BrowsePanel.Visibility = Visibility.Visible;
        RefreshHeadphones();
        RefreshSongButton();
        RefreshSelection();
    }

    private void OnEditorCancel(object sender, RoutedEventArgs e)
    {
        CloseEditor();
        _state.Status = "Ready";
    }

    private void OnEditorSave(object sender, RoutedEventArgs e)
    {
        StopComparingDraft(); // What is saved must be applied.
        var gains = _editorDraft?.ToSave(_draft) ?? _draft.ToArray();
        if (_editingGenre is { } genre)
        {
            if (_controller.SaveGenrePreset(genre, gains))
            {
                if (_state.GenrePresets.IsEdited(genre)) _learnOnSave?.Invoke(_draft);
                CloseEditor();
            }
            return;
        }
        var error = _controller.SaveCustom(_editing, EditorName.Text, gains, _editorDraft?.SourceToSave(_draft));
        if (error is not null)
        {
            _state.Status = error;
            return;
        }
        _learnOnSave?.Invoke(_draft);
        if (_endSessionOnSave) _state.Session = null;
        CloseEditor();
    }

    private async void OnEditorDelete(object sender, RoutedEventArgs e)
    {
        StopComparingDraft();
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
        // Its reasons depend on the song, Auto and the output, and every change to those also updates one of these.
        if (e.PropertyName is nameof(AppState.Status) or nameof(AppState.GenreName) or nameof(AppState.Output)
            or nameof(AppState.ProfileIntensity) or nameof(AppState.ProfileEnabled) or nameof(AppState.HasTrack)
            or nameof(AppState.HearingBypass) or nameof(AppState.TrueBypass) or nameof(AppState.AudioContext)) RefreshWhy();
        OnComparisonStateChanged(e.PropertyName);
        switch (e.PropertyName)
        {
            case nameof(AppState.HearingBypass):
            case nameof(AppState.CanBypass):
            case nameof(AppState.TrueBypass):
                RefreshBypass();
                break;
            case nameof(AppState.CanUndo) when _state.CanUndo:
            case nameof(AppState.Status) when _state.Status.StartsWith("Couldn", StringComparison.Ordinal):
                _controller.Learning.Hide();
                break;
            case nameof(AppState.PlayerOnDefaultOutput):
                RefreshApoBanner();
                break;
            case nameof(AppState.Genre):
            case nameof(AppState.ActiveCustom):
            case nameof(AppState.AutoMode):
            case nameof(AppState.ShowNotFound):
                RefreshSelection();
                if (SettingsPanel.IsVisible) RefreshLearning();
                break;
            case nameof(AppState.GenrePresets):
                foreach (var (genre, tile) in _genreTiles) tile.Curve.Gains = _state.GenrePresets.GainsFor(genre);
                RefreshSelection();
                break;
            case nameof(AppState.Ear):
            case nameof(AppState.RememberSongs):
            case nameof(AppState.Fit):
                RefreshSong();
                RefreshWhy();
                UpdateComparison();
                break;
            case nameof(AppState.EasingTest):
            case nameof(AppState.CanEaseAutomatically):
            case nameof(AppState.EaseAutomatically):
            case nameof(AppState.ListenToSongs):
                RefreshSong();
                RefreshEasingTest();
                break;
            case nameof(AppState.Easing):
            case nameof(AppState.Fix):
            case nameof(AppState.PreviewGains):
                UpdateComparison();
                break;
            case nameof(AppState.TrackTitle):
            case nameof(AppState.HasTrack):
                RefreshSong();
                GenreMenu.IsOpen = false; // It was about the previous song.
                RefreshSongButton();
                ApplyThemeFromState();
                RefreshAmbientTint();
                break;
            case nameof(AppState.CoverSeed):
                ApplyThemeFromState();
                RefreshAmbientTint();
                break;
            case nameof(AppState.Theme):
            case nameof(AppState.Appearance):
            case nameof(AppState.AlbumTint):
            case nameof(AppState.Motion):
                SyncThemeControls();
                ApplyThemeFromState();
                RefreshAmbientTint();
                break;
            case nameof(AppState.AudioContext):
                RefreshEasingTest();
                AssistantButton.IsEnabled = !_state.InCall && !_isEditorOpen;
                RefreshSongButton();
                RefreshCalibration();
                RefreshHeadphones();
                RefreshOutputSummary();
                break;
            case nameof(AppState.ApoState):
            case nameof(AppState.Output):
                RefreshEasingTest();
                _dnaChanges.Cancel();
                RefreshApoBanner();
                RefreshCalibration();
                RefreshDnaControls();
                RefreshOutputSummary();
                break;
            case nameof(AppState.Headphones):
            case nameof(AppState.HeadphoneOffer):
                RefreshHeadphones();
                RefreshWhy();
                RefreshOutputSummary();
                break;
            case nameof(AppState.ProfileEnabled):
            case nameof(AppState.ProfileIntensity):
            case nameof(AppState.ProfileWaits):
            case nameof(AppState.ProfileCalibratedAt):
                RefreshCalibration();
                RefreshDnaControls();
                RefreshOutputSummary();
                break;
            case nameof(AppState.ShowDnaComparison):
            case nameof(AppState.Adaptive):
            case nameof(AppState.AppliedGains):
            case nameof(AppState.SessionGains):
                UpdateComparison();
                break;
            case nameof(AppState.LoungeMode):
                SyncViewMode();
                break;
        }
    }

    private void RefreshApoBanner()
    {
        RefreshHeadphones();
        var showSetup = SettingsPanel.Visibility == Visibility.Visible && _state.Output.NeedsSetup;
        var bannerVis = _state.ApoNeedsAttention || showSetup ? Visibility.Visible : Visibility.Collapsed;
        var bannerChanged = ApoBanner.Visibility != bannerVis;
        ApoBanner.Visibility = bannerVis;
        ApoActionButton.Visibility = Visibility.Visible;
        switch (_state.ApoState)
        {
            case ApoState.Ready:
                ApoTitle.Text = _state.Output.Status == OutputStatus.EffectsDisabled
                    ? $"Audio enhancements are off for {_state.Output.Name}"
                    : $"Equalizer APO not detected on the default output · {_state.Output.Name}";
                ApoMessage.Text = _state.Output.Details;
                ApoActionButton.Content = _state.Output.Status == OutputStatus.EffectsDisabled
                    ? "Sound settings" : "Device Selector";
                if (_state.Output.Status == OutputStatus.NotConfigured && ApoService.DeviceSelectorStartInfo() is null)
                    ApoActionButton.Visibility = Visibility.Collapsed;
                break;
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
        if (bannerChanged && IsLoaded) UpdateLayoutMode();
    }

    private async void OnApoAction(object sender, RoutedEventArgs e)
    {
        if (_state.ApoState == ApoState.Ready)
        {
            var output = _state.Output;
            if (!output.NeedsSetup) return;
            ApoActionButton.IsEnabled = false;
            try
            {
                if (output.Status == OutputStatus.EffectsDisabled)
                {
                    using var settings = System.Diagnostics.Process.Start(
                        new System.Diagnostics.ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
                    return;
                }
                var current = await OutputProbe.ReadAsync(CancellationToken.None);
                if (current != output || _state.Output != output || _state.ApoState != ApoState.Ready)
                {
                    _controller.RefreshOutput();
                    return;
                }
                var start = ApoService.DeviceSelectorStartInfo();
                if (start == null) { RefreshApoBanner(); return; }
                using var process = System.Diagnostics.Process.Start(start);
                if (process == null) return;
                await process.WaitForExitAsync();
                if (_state.Output != output) return;
                if (process.ExitCode == 0) _controller.RefreshOutput();
                else ApoMessage.Text = "Device Selector closed with an error. Open it from the Equalizer APO installation folder.";
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.IO.IOException)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                if (_state.Output == output)
                    ApoMessage.Text = ex is Win32Exception { NativeErrorCode: 1223 }
                        ? "Device setup was cancelled." : "Couldn't open device setup. Check the Equalizer APO installation.";
            }
            finally { ApoActionButton.IsEnabled = true; }
        }
        else if (StorePackage.IsPackaged)
            SetupRequested?.Invoke(this, EventArgs.Empty);
        else if (_state.ApoState == ApoState.NotInstalled)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ApoService.DownloadUrl) { UseShellExecute = true });
        else
            _controller.FixApoPermissions();
    }

    private void OnApoRecheck(object sender, RoutedEventArgs e)
    {
        if (_state.ApoState == ApoState.Ready) _controller.RefreshOutput();
        else _controller.CheckApo();
    }

    private void OnSelectEq(object sender, RoutedEventArgs e)
    {
        if (_state.Bypassed) _controller.SetBypass(false);
    }

    private void OnSelectOriginal(object sender, RoutedEventArgs e)
    {
        if (!_state.Bypassed) _controller.SetBypass(true);
    }

    private void OnBypassKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Right && EqSegmentButton.IsKeyboardFocused)
        {
            OriginalSegmentButton.Focus();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Left && OriginalSegmentButton.IsKeyboardFocused)
        {
            EqSegmentButton.Focus();
            e.Handled = true;
        }
    }

    private void RefreshBypass()
    {
        var bypassed = _state.HearingBypass;
        var inCall = _state.InCall;
        BypassButton.IsEnabled = _state.CanBypass;
        BypassButton.ToolTip = inCall ? "The equalizer is paused for your call"
            : _state.PreviewGains != null ? "Finish editing the preset to compare"
            : _state.ApoState != ApoState.Ready ? "Set up Equalizer APO to compare"
            : bypassed ? "Hearing Original (bypassed). Select EQ to restore"
            : "Compare original vs AutoEqualizer";
        System.Windows.Automation.AutomationProperties.SetName(BypassButton, inCall
            ? "Audio processing paused for call"
            : bypassed ? "Audio processing: Original active"
            : "Audio processing: EQ active");
        System.Windows.Automation.AutomationProperties.SetName(EqSegmentButton,
            !inCall && !bypassed ? "EQ audio processing, selected" : "EQ audio processing");
        System.Windows.Automation.AutomationProperties.SetName(OriginalSegmentButton,
            !inCall && bypassed ? "Original audio, selected" : "Original audio, bypass EQ");
        BypassCallOutline.Visibility = inCall ? Visibility.Visible : Visibility.Collapsed;

        if (inCall)
        {
            EqSegment.Background = Brushes.Transparent;
            EqSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
            OriginalSegment.Background = Brushes.Transparent;
            OriginalSegment.BorderBrush = Brushes.Transparent;
            OriginalSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
        }
        else if (bypassed)
        {
            EqSegment.Background = Brushes.Transparent;
            EqSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
            OriginalSegment.SetResourceReference(Border.BackgroundProperty, "AeWarnSoftBrush");
            OriginalSegment.SetResourceReference(Border.BorderBrushProperty, "AeWarnBorderBrush");
            OriginalSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeWarnInkBrush");
        }
        else
        {
            EqSegment.SetResourceReference(Border.BackgroundProperty, "AeAccentBrush");
            EqSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeOnAccentBrush");
            OriginalSegment.Background = Brushes.Transparent;
            OriginalSegment.BorderBrush = Brushes.Transparent;
            OriginalSegmentText.SetResourceReference(TextBlock.ForegroundProperty, "AeMutedBrush");
        }

        MainEq.Opacity = bypassed && !WhyPanel.IsOpen ? 0.45 : 1;
        RefreshOutputSummary();
    }

    private void RefreshOutputSummary()
    {
        if (_state.Output == OutputDevice.Unknown || string.IsNullOrWhiteSpace(_state.Output.Name))
        {
            OutputSummaryBar.Visibility = Visibility.Collapsed;
            return;
        }

        OutputSummaryBar.Visibility = Visibility.Visible;
        OutputDeviceText.Text = _state.Output.Name;

        string status;
        string statusBrush = "AeAccentBrush";
        string dotBrush = _state.ApoState == ApoState.Ready && !_state.Output.NeedsSetup ? "AeSecondaryBrush" : "AeMutedBrush";

        if (_state.InCall)
        {
            status = " · Paused for call";
            statusBrush = "AeWarnInkBrush";
            dotBrush = "AeWarnInkBrush";
        }
        else if (_state.HearingBypass)
        {
            status = _state.TrueBypass ? " · True 0 dB bypass" : " · Original";
            statusBrush = "AeWarnInkBrush";
            dotBrush = "AeWarnInkBrush";
        }
        else
        {
            bool hpActive = _state.Headphones is { Enabled: true };
            bool dnaActive = _state.ProfileEnabled && _state.ProfileIntensity.HasValue && !_state.ProfileWaits;
            if (hpActive && dnaActive)
                status = $" · Headphone correction · My Sound {_state.ProfileIntensity!.Value * 100:0}%";
            else if (hpActive)
                status = " · Headphone correction on";
            else if (dnaActive)
                status = $" · My Sound {_state.ProfileIntensity!.Value * 100:0}%";
            else
                status = "";
        }

        OutputStatusText.Text = status;
        OutputStatusText.Visibility = string.IsNullOrEmpty(status) ? Visibility.Collapsed : Visibility.Visible;
        OutputStatusText.SetResourceReference(TextBlock.ForegroundProperty, statusBrush);
        OutputDot.SetResourceReference(Shape.FillProperty, dotBrush);

        var summary = string.IsNullOrEmpty(status) ? _state.Output.Name : $"{_state.Output.Name}{status}";
        if (_state.Headphones is { Enabled: true } hp && !_state.InCall && !_state.HearingBypass)
            OutputSummaryBar.ToolTip = $"{_state.Output.Name} · {hp.Correction.Name} ({hp.Amount * 100:0}%)";
        else
            OutputSummaryBar.ToolTip = summary;
        System.Windows.Automation.AutomationProperties.SetName(OutputSummaryBar, $"Output: {summary}");
    }

    private void OnToggleLegendLayer(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        if (MainEq.OutputGains is null && (MainEq.Explained is null || MainEq.Explained.IsEmpty))
        {
            MainEq.IsolatedLayer = EqCurveLayer.None;
            RefreshLegendIsolation();
            return;
        }
        var target = tag == "Preset" ? EqCurveLayer.Preset : EqCurveLayer.Applied;
        MainEq.IsolatedLayer = MainEq.IsolatedLayer == target ? EqCurveLayer.None : target;
        RefreshLegendIsolation();
    }

    private void RefreshLegendIsolation()
    {
        var layer = MainEq.IsolatedLayer;
        StyleLegendPair(DnaPresetLegend, DnaAppliedLegend, layer);
        StyleLegendPair(SessionPresetLegend, SessionAppliedLegend, layer);
        StyleLegendPair(EasePresetLegend, EaseAppliedLegend, layer);
        StyleLegendPair(WhyBeforeLegend, WhyAfterLegend, layer);
    }

    private static void StyleLegendPair(Button preset, Button applied, EqCurveLayer layer)
    {
        StyleLegendButton(preset, active: layer == EqCurveLayer.Preset, dimmed: layer == EqCurveLayer.Applied);
        StyleLegendButton(applied, active: layer == EqCurveLayer.Applied, dimmed: layer == EqCurveLayer.Preset);
    }

    private static void StyleLegendButton(Button button, bool active, bool dimmed)
    {
        if (active)
        {
            button.SetResourceReference(Control.BackgroundProperty, "AeAccentSoftBrush");
            button.SetResourceReference(Control.BorderBrushProperty, "AeAccentBorderBrush");
        }
        else
        {
            button.Background = Brushes.Transparent;
            button.BorderBrush = Brushes.Transparent;
        }
        button.Opacity = dimmed ? 0.45 : 1.0;
    }

    private void OnOverlayMode(object sender, RoutedEventArgs e) => _state.OverlayVisible = true;

    private void OnLounge(object sender, RoutedEventArgs e) => _state.LoungeMode = true;

    private void ExitLounge(bool focusButton = false)
    {
        _state.LoungeMode = false;
        if (focusButton && IsVisible) LoungeButton.Focus();
    }

    private Rect? _studioBounds;
    private bool _returnMaximized, _restoreStudioPosition;

    private void SyncLoungeWindow()
    {
        if (_state.LoungeMode == _studioBounds.HasValue) return;
        if (_state.LoungeMode)
        {
            _returnMaximized = WindowState == WindowState.Maximized;
            _restoreStudioPosition = IsLoaded && !RestoreBounds.IsEmpty;
            _studioBounds = _restoreStudioPosition ? RestoreBounds : new Rect(0, 0, Width, Height);
            var area = SystemParameters.WorkArea;
            double width = Math.Min(800, Math.Max(MinWidth, area.Width - 24));
            double height = Math.Min(700, Math.Max(MinHeight, area.Height - 24));
            var center = IsLoaded && WindowState != WindowState.Minimized
                ? PresentationSource.FromVisual(this)!.CompositionTarget!.TransformFromDevice.Transform(
                    PointToScreen(new Point(ActualWidth / 2, ActualHeight / 2))) : (Point?)null;
            if (_returnMaximized) WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.CanMinimize;
            AppTitleBar.ShowMaximize = false;
            AppTitleBar.CanMaximize = false;
            Width = width;
            Height = height;
            if (center is Point p)
            {
                Left = p.X - width / 2;
                Top = p.Y - height / 2;
                if (area.Contains(p))
                {
                    Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - width));
                    Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - height));
                }
            }
            return;
        }

        var bounds = _studioBounds!.Value;
        ResizeMode = ResizeMode.CanResize;
        AppTitleBar.CanMaximize = true;
        AppTitleBar.ShowMaximize = true;
        Width = bounds.Width;
        Height = bounds.Height;
        if (_restoreStudioPosition)
        {
            Left = bounds.Left;
            Top = bounds.Top;
        }
        if (_returnMaximized) WindowState = WindowState.Maximized;
        _studioBounds = null;
        SyncStudioCatalog();
    }

    private void SyncViewMode()
    {
        SyncLoungeWindow();
        if (_state.LoungeMode)
        {
            if (_isEditorOpen) CloseEditor();
            CloseWhy(browse: false);
            if (SettingsPanel.Visibility == Visibility.Visible)
            {
                SettingsPanel.Visibility = Visibility.Collapsed;
                if (SetupSlot.Content == ApoBanner)
                {
                    SetupSlot.Content = null;
                    Body.Children.Add(ApoBanner);
                }
            }
            GenreMenu.IsOpen = false;
            Body.Visibility = Visibility.Collapsed;
            StudioToolbar.Visibility = Visibility.Collapsed;
            LoungePanel.Visibility = Visibility.Visible;
            LoungePanel.RefreshAll();
            return;
        }

        LoungePanel.Visibility = Visibility.Collapsed;
        StudioToolbar.Visibility = Visibility.Visible;
        if (SettingsPanel.Visibility != Visibility.Visible)
        {
            Body.Visibility = Visibility.Visible;
            BrowsePanel.Visibility = _isEditorOpen || WhyPanel.IsOpen ? Visibility.Collapsed : Visibility.Visible;
            RefreshApoBanner();
            UpdateLayoutMode();
        }
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == System.Windows.Input.Key.Escape
            && _state.LoungeMode
            && SettingsPanel.Visibility != Visibility.Visible
            && !GenreMenu.IsOpen
            && !Tour.IsVisible)
        {
            ExitLounge(focusButton: true);
            e.Handled = true;
        }
    }

    // ---------- Genre menu ----------

    private void OnGenrePill(object sender, RoutedEventArgs e)
    {
        // Clicking the label while the menu is open already closed it on mouse down; don't open it again.
        if (DateTime.UtcNow - _genreMenuClosedAt < TimeSpan.FromMilliseconds(250)) return;
        PrepareGenreMenu();
        GenreMenu.IsOpen = true;
        (_scope == ChoiceScope.Song ? ScopeSong : ScopeArtist).Focus();
    }

    private void PrepareGenreMenu()
    {
        var choice = _controller.CurrentChoice;
        _scope = choice?.Scope ?? ChoiceScope.Song;
        var inUse = _state.ActiveCustom is null ? _state.Genre : (Genre?)null;
        foreach (var (genre, option) in _genreOptions) option.Background = genre == inUse ? OptionBg : Brushes.Transparent;
        RefreshScope();
    }

    private static Brush OptionBg => ThemeManager.FrozenBrush(ThemeManager.Current.AccentSoft);

    private void RefreshScope()
    {
        ScopeSong.Background = _scope == ChoiceScope.Song ? OptionBg : Brushes.Transparent;
        ScopeArtist.Background = _scope == ChoiceScope.Artist ? OptionBg : Brushes.Transparent;
        ForgetButton.Visibility = _controller.ChoiceFor(_scope) is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnScopeSong(object sender, RoutedEventArgs e) => SetScope(ChoiceScope.Song);

    private void OnScopeArtist(object sender, RoutedEventArgs e) => SetScope(ChoiceScope.Artist);

    private void SetScope(ChoiceScope scope)
    {
        _scope = scope;
        RefreshScope();
    }

    private void OnForgetChoice(object sender, RoutedEventArgs e)
    {
        GenreMenu.IsOpen = false;
        _controller.ForgetChoice(_scope);
    }

    private void OnGenreMenuClosed(object? sender, EventArgs e) => _genreMenuClosedAt = DateTime.UtcNow;

    private void OnGenreMenuKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        GenreMenu.IsOpen = false;
        GenrePill.Focus();
        e.Handled = true;
    }

    private void OnUndo(object sender, RoutedEventArgs e) => _controller.Undo();

    // ---------- Why it sounds this way ----------

    private void RefreshSongButton()
    {
        // While a preset is being edited, the graph belongs to the editor.
        SongButton.IsEnabled = CoverButton.IsEnabled = WhyPanel.IsOpen || ((_state.HasTrack || _state.InCall) && !_isEditorOpen);
        EarChip.IsEnabled = !_isEditorOpen;
        SongButton.ToolTip = CoverButton.ToolTip = WhyPanel.IsOpen ? "Back to presets" : "See why it sounds this way";
        SongArrow.RenderTransform = WhyPanel.IsOpen ? new ScaleTransform(1, -1) : Transform.Identity;
    }

    private void OnWhy(object sender, RoutedEventArgs e)
    {
        if (WhyPanel.IsOpen)
        {
            CloseWhy();
            return;
        }
        OpenWhy(song: false);
    }

    private void OnEarChip(object sender, RoutedEventArgs e)
    {
        if (WhyPanel is { IsOpen: true, ShowsSong: true }) CloseWhy();
        else OpenWhy(song: true);
    }

    private void OpenWhy(bool song)
    {
        _hoveredTile = null;
        MainEq.HoverGains = null;
        MainEq.IsolatedLayer = EqCurveLayer.None;
        RefreshLegendIsolation();
        if (SettingsPanel.Visibility == Visibility.Visible) CloseSettings();
        BrowsePanel.Visibility = Visibility.Collapsed;
        UpdateWhyHeight();
        if (song)
        {
            WhyPanel.OpenSong();
            RefreshSong();
        }
        else WhyPanel.Open(WhyRows());
        UpdateComparison();
        RefreshSongButton();
    }

    private void RefreshSong()
    {
        if (WhyPanel is not { IsOpen: true, ShowsSong: true }) return;
        WhyPanel.Song.Show(_state.Ear, _state.HasTrack, _state.Fit, _state.RememberSongs, _state.EasingTest,
            _state.CanEaseAutomatically ? _state.EaseAutomatically : null);
        ShowSongInGraph();
    }

    private void ShowSongInGraph()
    {
        if (WhyPanel is not { IsOpen: true, ShowsSong: true }) return;
        var reading = _state.Ear.Reading;
        WhyBefore.Text = "Typical music";
        WhyAfter.Text = "This song";
        WhyAfterLegend.Visibility = WhyAfterLine.Visibility = WhyAfter.Visibility = reading is null ? Visibility.Collapsed : Visibility.Visible;
        if (reading is null && MainEq.IsolatedLayer != EqCurveLayer.None)
        {
            MainEq.IsolatedLayer = EqCurveLayer.None;
            RefreshLegendIsolation();
        }
        WhyEffect.Text = reading?.Headline ?? "";
        MainEq.Explain(EqVisualizer.Change.OfSong(reading?.Bands, WhyPanel.Song.Zone), TimeSpan.FromSeconds(0.22));
    }

    private void CloseWhy(bool browse = true)
    {
        if (!WhyPanel.IsOpen) return;
        WhyPanel.Close();
        if (browse) BrowsePanel.Visibility = Visibility.Visible;
        MainEq.IsolatedLayer = EqCurveLayer.None;
        RefreshLegendIsolation();
        MainEq.Explain(null);
        UpdateComparison();
        RefreshSongButton();
    }

    private void RefreshWhy()
    {
        WhyPanel.Headphones = _state.Headphones;
        if (WhyPanel is { IsOpen: true, ShowsSong: false }) WhyPanel.Update(WhyRows());
    }

    private IReadOnlyList<WhyRow> WhyRows() =>
        WhyRow.From(_controller.Layers(), _state, _controller.PresetReason, _controller.Volume);

    private void ShowInGraph(WhyRow row, double range, TimeSpan time, bool grow)
    {
        WhyBefore.Text = row.Kind is null or SoundLayerKind.Preset ? "Original" : "Before";
        WhyAfter.Text = row.GraphName;
        WhyAfterLegend.Visibility = WhyAfterLine.Visibility = WhyAfter.Visibility = Visibility.Visible;
        WhyEffect.Text = row.Effect;
        MainEq.Explain(new EqVisualizer.Change(row.Before, row.After, row.Kind is not (null or SoundLayerKind.Preset), range), time, grow);
    }

    // ---------- Settings ----------

    private void UpdateComparison()
    {
        var why = WhyPanel.IsOpen;
        WhyLegend.Visibility = why ? Visibility.Visible : Visibility.Collapsed;
        var show = _state.ShowDnaComparison && _state.ProfileIntensity.HasValue && _state.ApoState == ApoState.Ready;
        DnaToolbar.Visibility = show && !why ? Visibility.Visible : Visibility.Collapsed;
        var session = _state.SessionInUse != null;
        SessionLegend.Visibility = session && !show && !why ? Visibility.Visible : Visibility.Collapsed;
        var easing = _state.Easing is { Blind: false } shown ? shown : null; // A blind pick isn't told until the test ends.
        var changed = (easing ?? (object?)_state.Fix) != null && !session && !show && _state.PreviewGains is null;
        EaseLegend.Visibility = changed && !why ? Visibility.Visible : Visibility.Collapsed;
        if (changed)
        {
            EaseChanges.Text = string.Join(" · ", new[] { easing?.Changes(" · "), _state.Fix?.Label }.Where(t => t is not null));
            var song = (easing is not null && _state.EasingIsPrevious) || _state.FixIsPrevious ? "the last song" : "this song";
            EaseName.Text = _state.Fix is null ? $"Eased for {song}" : $"Changed for {song}";
        }
        // Without the comparison, only the session: the changes for this output would need explaining.
        MainEq.OutputGains = show || (_state.Adaptive && _state.ShowDnaComparison) ? _state.AppliedGains
            : session || changed ? _state.SessionGains : null;
        if (MainEq.OutputGains is null && (MainEq.Explained is null || MainEq.Explained.IsEmpty) && MainEq.IsolatedLayer != EqCurveLayer.None)
        {
            MainEq.IsolatedLayer = EqCurveLayer.None;
            RefreshLegendIsolation();
        }
        MainEq.Opacity = _state.HearingBypass && !why ? 0.45 : 1;
    }

    private void RefreshDnaControls()
    {
        _syncingDna = true;
        DnaToggle.IsChecked = _state.ProfileEnabled;
        DnaSlider.IsEnabled = _state.ProfileEnabled;
        DnaSlider.Value = (_state.ProfileIntensity ?? 1) * 100;
        DnaPercent.Text = $"{DnaSlider.Value:0}%";
        _syncingDna = false;
        UpdateComparison();
    }

    private void ApplyDnaControls()
    {
        _controller.SetProfilePlayback(DnaToggle.IsChecked == true, DnaSlider.Value / 100);
        RefreshDnaControls(); // Also undo a change that couldn't be saved.
    }

    private void OnDnaIntensity(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingDna || _state.ProfileIntensity == null) return;
        DnaPercent.Text = $"{e.NewValue:0}%";
        _dnaChanges.Request();
    }

    private void OnDnaToggle(object sender, RoutedEventArgs e)
    {
        if (!_syncingDna && _state.ProfileIntensity.HasValue) _dnaChanges.RunNow();
    }

    private void OnHideComparison(object sender, RoutedEventArgs e) => _state.ShowDnaComparison = false;

    private void OnDnaToolbarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // In two-column mode the chart can be narrower than it is in a small window.
        var narrow = e.NewSize.Width < 510;
        Grid.SetRow(DnaPlayback, narrow ? 1 : 0);
        Grid.SetColumn(DnaPlayback, narrow ? 0 : 1);
        Grid.SetColumnSpan(DnaPlayback, narrow ? 3 : 1);
        DnaPlayback.Margin = narrow ? new Thickness(0, 6, 0, 0) : new Thickness(12, 0, 4, 0);
    }

    private void OnOverrideCall(object sender, RoutedEventArgs e) => _controller.OverrideCall();

    private void RefreshCalibration()
    {
        RefreshLearning();
        RemoveProfileLink.Visibility = _state.ProfileIntensity.HasValue || _controller.ProfileLoadFailed ? Visibility.Visible : Visibility.Collapsed;
        RemoveProfileText.Text = _controller.ProfileLoadFailed ? "Start over" : "Remove profile";
        CalibrateButton.IsEnabled = _controller.CanCalibrate;
        CalibrateButton.Content = _state.ProfileIntensity.HasValue ? "Recalibrate" : "Calibrate";
        CalibrationInfo.Text = _controller.ProfileLoadFailed ? "Couldn’t read this profile. Reopen Settings to retry, or start over to calibrate again. Your file is unchanged."
            : !_controller.CanCalibrate
            ? _state.InCall
                ? "Equalizer is paused for your call. End or override the call to calibrate."
                : _state.ApoState != ApoState.Ready || _state.Output.Status != OutputStatus.Registered
                    ? "Set up Equalizer APO on the default output to calibrate."
                    : "Restart AutoEqualizer to reconnect to Windows audio notifications."
            : _state.ProfileWaits
                ? "Off for now. You calibrated it without this headphone correction, or with another one. Recalibrate so nothing is corrected twice."
            : _state.ProfileCalibratedAt is double amount
                ? $"On, but calibrated with the headphone correction at {amount * 100:0}%. Recalibrate to suit it to the amount you use now."
            : _state.ProfileIntensity is double intensity
                ? $"{(_state.ProfileEnabled ? "On" : "Off")} · {intensity:P0} intensity. Recalibrating keeps learned preferences."
                : "Compare up to 12 pairs to personalize the sound of this output.";
    }

    private void RefreshLearning()
    {
        LearningSection.Visibility = _state.ProfileIntensity.HasValue ? Visibility.Visible : Visibility.Collapsed;
        LearningHint.Visibility = _state.ProfileIntensity.HasValue ? Visibility.Collapsed : Visibility.Visible;
        LearningSection.IsEnabled = _controller.CanEditProfile;
    }

    private async void OnRemoveProfile(object sender, RoutedEventArgs e)
    {
        if (_state.Output.EndpointId is not Guid id) return;
        if (_controller.ProfileLoadFailed)
        {
            await StartOverAsync(id);
            return;
        }
        if (!_state.ProfileIntensity.HasValue) return;
        if (_dnaChanges.Cancel()) ApplyDnaControls();
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Owner = this,
            Title = "Remove My Sound?",
            Content = $"This deletes the profile for {_state.Output.Name}. To get a new one, you'll need to calibrate again. Learned preferences stay saved for your next calibration. Your presets and other outputs stay unchanged.",
            PrimaryButtonText = "Remove",
            CloseButtonText = "Cancel",
        };
        if (await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary)
            _controller.RemoveProfile(id);
    }

    private async Task StartOverAsync(Guid id)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Owner = this,
            Title = "Start over with My Sound?",
            Content = $"The profile for {_state.Output.Name} can't be read. Its file is kept as a copy, and you can calibrate this output again. Learned preferences, your presets and other outputs stay unchanged.",
            PrimaryButtonText = "Start over",
            CloseButtonText = "Cancel",
        };
        if (await box.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
        _controller.StartOver(id);
        RefreshCalibration();
    }

    private void OnCalibrate(object sender, RoutedEventArgs e)
    {
        if (_dnaChanges.Cancel()) ApplyDnaControls();
        _controller.RunCalibration(session =>
        {
            using var watching = _controller.WatchPlayback(); // The first screen offers the song.
            var dialog = new SoundDnaWindow(_state.Output.Name, session.Audition, session.Compare, session.Save,
                sample => _controller.Compare(needsMusic: true, sample),
                () => _state is { HasTrack: true, IsPlaying: true, MusicElsewhere: false } ? (_state.TrackTitle, _state.Artist) : null,
                () => _state.MusicElsewhere) { Owner = this };
            void OnMusic(object? source, PropertyChangedEventArgs args)
            {
                if (args.PropertyName is nameof(AppState.MusicSource) or nameof(AppState.MusicElsewhere)) dialog.OnMusicChanged();
            }
            session.OutputChanged += dialog.Close;
            _state.PropertyChanged += OnMusic;
            try { dialog.ShowDialog(); }
            finally
            {
                session.OutputChanged -= dialog.Close;
                _state.PropertyChanged -= OnMusic;
            }
        });
        RefreshCalibration();
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        if (SettingsPanel.Visibility == Visibility.Visible)
        {
            CloseSettings();
            return;
        }
        ShowSettings(refreshOutput: true);
    }

    internal void ShowSettings(bool refreshOutput)
    {
        if (_isEditorOpen) CloseEditor();
        CloseWhy();
        BrowsePanel.Visibility = Visibility.Collapsed;
        LoungePanel.Visibility = Visibility.Collapsed;
        RefreshCalibration();
        if (refreshOutput) _controller.RefreshOutput();
        Body.Visibility = Visibility.Collapsed;
        // Move the existing setup actions with the active view so they keep their state.
        if (Body.Children.Contains(ApoBanner))
        {
            Body.Children.Remove(ApoBanner);
            SetupSlot.Content = ApoBanner;
        }
        SettingsPanel.Visibility = Visibility.Visible;
        FilterSettings();
        RefreshApoBanner();
    }

    private void OnSettingsDone(object sender, RoutedEventArgs e) => CloseSettings();

    private void CloseSettings()
    {
        SettingsPanel.Visibility = Visibility.Collapsed;
        if (SetupSlot.Content == ApoBanner)
        {
            SetupSlot.Content = null;
            Body.Children.Add(ApoBanner);
        }
        SyncViewMode();
    }

    private void OnClearCache(object sender, RoutedEventArgs e)
    {
        _controller.ClearGenreCache();
        CacheHint.Text = "Genre cache cleared.";
    }

    private async void OnForgetSongs(object sender, RoutedEventArgs e)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Owner = this,
            Title = "Forget all songs?",
            Content = "This deletes what was measured in every song and the changes you accepted for them. This can't be undone.",
            PrimaryButtonText = "Forget all",
            CloseButtonText = "Cancel",
        };
        if (await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary) ForgetSongs();
    }

    internal void ForgetSongs() =>
        ForgetSongsHint.Text = _controller.ForgetSongs() ? "Songs and accepted changes forgotten." : "Couldn't delete them. Try again.";

    private void OnOpenLink(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    // ---------- Appearance & themes ----------

    private void ApplyThemeFromState() =>
        ThemeManager.Apply(_state.Theme, _state.Appearance, _state.AlbumTint, _state.Motion, _state.HasTrack ? _state.CoverSeed : null);

    private void RefreshAmbientTint() =>
        AmbientTintLayer.Background = ThemeManager.CreateAmbientBrush(ThemeManager.Current, _state.HasTrack);

    private void OnThemeResourcesChanged(object? sender, EventArgs e)
    {
        SetResourceReference(BackgroundProperty, "AeBgBrush");
        SetResourceReference(ForegroundProperty, "AeInkBrush");
        RefreshAmbientTint();
        RefreshSelection();
        RefreshBypass();
        RefreshLegendIsolation();
        RefreshSliderColors();
        if (GenreMenu.IsOpen) PrepareGenreMenu();
    }

    private void SyncThemeControls()
    {
        _syncingTheme = true;
        SelectByTag(AppearanceCombo, _state.Appearance.ToString());
        SelectByTag(ThemeCombo, _state.Theme.ToString());
        SelectByTag(MotionCombo, _state.Motion.ToString());
        _syncingTheme = false;
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void OnAppearanceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTheme || AppearanceCombo?.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse<AppearanceMode>(tag, out var mode)) _state.Appearance = mode;
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTheme || ThemeCombo?.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse<VisualTheme>(tag, out var theme)) _state.Theme = theme;
    }

    private void OnMotionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTheme || MotionCombo?.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse<MotionMode>(tag, out var motion)) _state.Motion = motion;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_dnaChanges.Cancel()) ApplyDnaControls();
        // Closing the window keeps the app running in the tray.
        if (!AllowClose)
        {
            e.Cancel = true;
            if (_isEditorOpen) CloseEditor();
            Hide();
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeManager.Changed -= OnThemeResourcesChanged;
        _state.PropertyChanged -= OnStateChanged;
        base.OnClosed(e);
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
