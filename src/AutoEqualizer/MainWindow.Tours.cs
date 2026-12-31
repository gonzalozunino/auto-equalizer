using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Input;
using AutoEqualizer.Services;

namespace AutoEqualizer;

public partial class MainWindow
{
    internal enum Stop { Song, Genre, Menu, Presets, Assistant, Session, Profile, Learning, Why }
    internal record Step(Stop Target, string Icon, string Title, string Detail)
    {
        public string? Release { get; init; }
    }

    private static readonly Step[] Intro =
    [
        new(Stop.Song, "\uE8D6", "Start with a song", "Play music in your favorite app. With Auto by genre on, AutoEqualizer picks a preset as each track starts."),
        new(Stop.Genre, "\uE71C", "Wrong genre?", "While a song is playing, select its genre to change it. You can correct just one song or the whole artist."),
        new(Stop.Menu, "\uE8D6", "Choose what to remember", "Choose This song or This artist, then pick a genre. AutoEqualizer remembers your choice next time. This preview won’t change anything."),
        new(Stop.Presets, "\uE9D2", "Try a different sound", "Select a preset to take control. Turn Auto by genre back on when you want presets to follow the music again."),
        new(Stop.Assistant, "\uE945", "Describe the sound you want", "Open Sound Assistant and try “more bass and clearer vocals.” Compare Before and After, then decide whether to keep it."),
        new(Stop.Profile, "\uE9E9", "Make it yours", "In Settings, use My Sound to compare short samples and tune each output. Set up Equalizer APO first if Calibrate is unavailable.")
    ];

    internal record TourGroup(Version Version, Step[] Steps)
    {
        public IEnumerable<Step> TaggedSteps => Steps.Select(step => step with { Release = Version.ToString() });
    }
    private static readonly TourGroup[] Catalog = LoadNews();
    private TourGroup[] _news = Catalog;

    private static TourGroup[] LoadNews()
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("AutoEqualizer.WhatsNew.json")!;
        return JsonSerializer.Deserialize<TourGroup[]>(stream, new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter<Stop>() }
        })!;
    }

    private Step[] _tourSteps = [];
    private int _tourIndex;
    private Action? _markSeen;
    private bool _returnToSettings;
    private int _originalCategory;
    private string _originalSearch = "";
    private double _originalScroll;
    private IInputElement? _previousFocus;

    internal void ScheduleTour(Settings settings, Action save, Version? build = null, TourGroup[]? catalog = null)
    {
        var firstRun = settings.LastTourVersion == "";
        Version.TryParse(settings.LastTourVersion, out var seen);
        // 0.4.0 predates automatic tours. Keep that preview available for replay, but a
        // maintenance release must not introduce it to users migrating without a marker.
        var assembly = typeof(MainWindow).Assembly.GetName().Version!;
        build ??= new Version(assembly.Major, assembly.Minor, assembly.Build);
        var preview = new Version(0, 4, 0);
        // Development builds use 0.1.0 and preview the full catalog.
        if (build >= preview) _news = (catalog ?? Catalog).Where(group => group.Version <= build).ToArray();
        if (seen == null && build > preview) seen = preview;
        var updates = _news.Where(group => group.Version > seen).SelectMany(group => group.TaggedSteps).ToArray();
        if (!firstRun && updates.Length == 0) return;
        ContentRendered += StartOnce;

        void StartOnce(object? sender, EventArgs e)
        {
            ContentRendered -= StartOnce;
            if (!IsVisible || _isEditorOpen || Tour.IsVisible) return;
            _markSeen = () =>
            {
                settings.LastTourVersion = _news[^1].Version.ToString();
                save();
            };
            StartTour(firstRun ? Intro : updates);
        }
    }

    private void OnReplayTour(object sender, RoutedEventArgs e) => StartTour(Intro);
    private void OnReplayNews(object sender, RoutedEventArgs e) => StartTour(_news[^1].TaggedSteps.ToArray());

    private bool _returnToLounge;

    private void StartTour(Step[] steps)
    {
        if (_tourSteps.Length != 0 || _isEditorOpen) return;
        _previousFocus = Keyboard.FocusedElement;
        _returnToSettings = SettingsPanel.IsVisible;
        _returnToLounge = _state.LoungeMode;
        if (_returnToLounge) _state.LoungeMode = false;
        _originalScroll = SettingsScroll.VerticalOffset;
        _originalCategory = _lastCategory;
        _originalSearch = SettingsSearch.Text;
        GenreMenu.IsOpen = false;
        _tourSteps = steps;
        Tour.Navigate += MoveTour;
        Tour.Closed += FinishTour;
        PreviewKeyDown += OnTourKey;
        IsVisibleChanged += OnTourVisibility;
        _state.PropertyChanged += OnTourContextChanged;
        _tourIndex = 0;
        ShowTourStep();
    }

    private void OnTourContextChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        var target = _tourSteps[_tourIndex].Target;
        if (target == Stop.Session && e.PropertyName == nameof(AppState.HasSession) ||
            target is Stop.Profile or Stop.Learning &&
            e.PropertyName is nameof(AppState.ProfileIntensity) or nameof(AppState.ApoState) or nameof(AppState.ShowDnaComparison))
        {
            // Let the window finish switching outputs and updating bindings before resolving the anchor.
            Dispatcher.BeginInvoke(() =>
            {
                if (_tourSteps.Length == 0 || _tourSteps[_tourIndex].Target != target) return;
                if (Tour.Target != ContextAnchor(_tourSteps[_tourIndex])) ShowTourStep();
            });
        }
    }

    private void OnTourVisibility(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible) FinishTour();
    }

    private void OnTourKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: FinishTour(); break;
            case Key.Right: MoveTour(1); break;
            case Key.Left: if (_tourIndex > 0) MoveTour(-1); break;
            default: return;
        }
        e.Handled = true;
    }

    private void MoveTour(int direction)
    {
        _tourIndex += direction;
        if (_tourIndex < 0 || _tourIndex >= _tourSteps.Length) FinishTour();
        else ShowTourStep();
    }

    private void RestoreMenu()
    {
        if (Tour.MenuSample.Content is not UIElement menu) return;
        Tour.MenuAnchor = null;
        Tour.MenuSample.Content = null;
        GenreMenu.Child = menu;
    }

    private FrameworkElement ContextAnchor(Step step) => step.Target switch
    {
        Stop.Session => SessionChip.IsVisible ? SessionChip : NowPlayingCard,
        Stop.Profile when step.Release != null && DnaToolbar.IsVisible => DnaPlayback,
        Stop.Learning when LearningSection.Visibility == Visibility.Visible => LearningSection,
        _ => CalibrationRow
    };

    private void ShowTourStep()
    {
        var step = _tourSteps[_tourIndex];
        RestoreMenu();
        CloseWhy();
        CloseSettings();
        FrameworkElement anchor;
        switch (step.Target)
        {
            case Stop.Genre: anchor = GenrePill; break;
            case Stop.Menu:
                // A WPF Popup owns a separate window. Host its real contents inline for this read-only step.
                PrepareGenreMenu();
                var menu = (FrameworkElement)GenreMenu.Child;
                GenreMenu.Child = null;
                Tour.MenuSample.Content = menu;
                Tour.MenuAnchor = GenrePill;
                anchor = menu;
                break;
            case Stop.Presets: anchor = PresetCatalog.IsVisible ? PresetGrid : FavoriteStrip; break;
            case Stop.Assistant: anchor = AssistantButton; break;
            case Stop.Session:
            case Stop.Profile:
            case Stop.Learning:
                anchor = ContextAnchor(step);
                if (anchor != LearningSection && anchor != CalibrationRow) break;
                SettingsSearch.Clear();
                SettingsNav.SelectedItem = MySoundCategory;
                ShowSettings(refreshOutput: false);
                UpdateLayout();
                anchor = ContextAnchor(step);
                anchor.BringIntoView(new Rect(0, 0, anchor.ActualWidth, Math.Min(80, anchor.ActualHeight)));
                UpdateLayout();
                break;
            case Stop.Why:
                OnWhy(SongButton, new RoutedEventArgs());
                anchor = WhyPanel;
                break;
            default: anchor = NowPlayingCard; break;
        }
        Tour.ShowStep(anchor, step.Release, _tourIndex, _tourSteps.Length, step.Icon, step.Title, step.Detail);
    }

    private void FinishTour()
    {
        if (_tourSteps.Length == 0) return;
        _tourSteps = [];
        Tour.Navigate -= MoveTour;
        Tour.Closed -= FinishTour;
        PreviewKeyDown -= OnTourKey;
        IsVisibleChanged -= OnTourVisibility;
        _state.PropertyChanged -= OnTourContextChanged;
        Tour.HideTour();
        RestoreMenu();
        CloseWhy();
        CloseSettings();
        if (_returnToLounge && IsVisible) _state.LoungeMode = true;
        if (_returnToSettings && IsVisible)
        {
            SettingsNav.SelectedIndex = _originalCategory;
            SettingsSearch.Text = _originalSearch;
            ShowSettings(refreshOutput: false);
            SettingsScroll.ScrollToVerticalOffset(_originalScroll);
        }
        if (IsVisible && _previousFocus is UIElement { IsVisible: true } focus) focus.Focus();
        _previousFocus = null;
        var completed = _markSeen;
        _markSeen = null;
        completed?.Invoke();
    }
}
