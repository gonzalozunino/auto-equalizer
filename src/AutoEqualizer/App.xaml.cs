using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;
using AutoEqualizer.Themes;
using Hardcodet.Wpf.TaskbarNotification;

namespace AutoEqualizer;

public partial class App : Application
{
    public App()
    {
        var english = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = english;
        System.Globalization.CultureInfo.CurrentUICulture = english;
    }

    private Mutex? _singleInstance;
    private Settings _settings = new();
    private AppState _state = new();
    private MainWindow? _main;
    private OverlayWindow? _overlay;
    private DispatcherTimer? _saveLater;
    private SetupWindow? _setup;
    private TaskbarIcon? _tray;
    private AutoEqController? _controller;
    private GlobalHotkeys? _hotkeys;
    private QuickVoiceController? _quickVoice;
    private MenuItem? _trayBypassItem;
    private MenuItem? _trayLoungeItem;
    private MenuItem? _trayOverlayItem;
    private MenuItem? _trayClickThroughItem;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\AutoEqualizer.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            System.Windows.MessageBox.Show("AutoEqualizer is already running. Look for its icon in the system tray.",
                "AutoEqualizer", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _settings = Settings.Load();
        _state = new AppState
        {
            AutoMode = _settings.AutoMode,
            OnlineLookup = _settings.EffectiveOnlineLookup,
            LoungeMode = _settings.LoungeMode,
            OverlayOpacity = _settings.OverlayOpacity,
            LowVolumeBoost = _settings.LowVolumeBoost,
            ShowDnaComparison = _settings.ShowDnaComparison,
            OverlayClickThrough = _settings.OverlayClickThrough,
            SmoothTransitions = _settings.SmoothTransitions,
            Adjustment = Core.Personalization.EqAdjustment.Of(_settings.Adjustment),
            BypassHotkey = _settings.BypassHotkey,
            VoiceHotkey = _settings.VoiceHotkey,
            TrueBypass = _settings.TrueBypass,
            PauseForCalls = _settings.PauseForCalls,
            VoiceModeForPodcasts = _settings.VoiceModeForPodcasts,
            ListenToSongs = _settings.ListenToSongs,
            SuggestEasing = _settings.SuggestEasing,
            EaseAutomatically = _settings.EaseAutomatically,
            RememberSongs = _settings.RememberSongs ?? true,
            Theme = _settings.Theme,
            Appearance = _settings.Appearance,
            AlbumTint = _settings.AlbumTint,
            Motion = _settings.Motion,
        };

        ThemeManager.Apply(_state.Theme, _state.Appearance, _state.AlbumTint, _state.Motion, _state.CoverSeed);
        ThemeManager.WatchSystemPreferences(Dispatcher);

        _controller = new AutoEqController(_state, Dispatcher, _settings);
        _quickVoice = new QuickVoiceController(_state, _controller);
        _quickVoice.SetEnabled(_state.VoiceHotkey);
        _hotkeys = new GlobalHotkeys();
        _hotkeys.BypassPressed += (_, _) =>
        {
            if (_state.InCall) _quickVoice.ShowCallToast();
            else if (_controller.ToggleBypass() && _main is not { IsActive: true })
                _quickVoice.ShowBypassToast(_state.Bypassed);
        };
        _hotkeys.VoicePressed += (_, _) => _quickVoice.Toggle();
        _state.HotkeyWarning = _hotkeys.SetEnabled(_state.BypassHotkey, _state.VoiceHotkey);

        _main = new MainWindow(_state, _controller);
        _main.ScheduleTour(_settings, _settings.Save);
        _overlay = new OverlayWindow(_state, _controller.SetBypass, _controller);
        _overlay.PlaceAt(_settings.OverlayLeft, _settings.OverlayTop);
        _overlay.HideRequested += (_, _) => _overlay.Hide(); // App keeps running in the tray.
        _overlay.ExitRequested += (_, _) => ExitApp();
        _overlay.LocationChanged += (_, _) =>
        {
            _settings.OverlayLeft = _overlay.Left;
            _settings.OverlayTop = _overlay.RestTop;
        };

        CreateTray();
        _state.PropertyChanged += OnStateChanged;

        _main.SetupRequested += (_, _) => ShowSetup();
        _ = _controller.StartAsync(); // Checks Equalizer APO before its first await.

        // Start in whichever mode the user left the app in.
        _state.OverlayVisible = _settings.OverlayVisible;
        var atSignIn = StorePackage.LaunchedAtStartup();

        // Store build without a working Equalizer APO: the setup screen comes first.
        // At sign-in it only reappears if the user restarted Windows from it.
        if (StorePackage.IsPackaged && _controller.Apo.SetupStep != Core.ApoSetupStep.Done && (!atSignIn || _settings.SetupPending))
        {
            ShowSetup();
            return;
        }

        // At sign-in (Store startup task) it starts quietly in the tray.
        if (!_state.OverlayVisible && !_settings.StartMinimized && !atSignIn) _main.Show();
    }

    private void ShowSetup()
    {
        if (_controller is null) return;
        if (_setup is not null)
        {
            _setup.Activate();
            return;
        }
        _main?.Hide();
        _setup = new SetupWindow(_controller, _settings);
        _setup.Finished += (_, _) =>
        {
            _setup = null;
            if (!_exiting && !_state.OverlayVisible) ShowMain();
        };
        _setup.Show();
    }

    private void CreateTray()
    {
        _trayBypassItem = new MenuItem { Header = "Bypass EQ (A/B)", IsCheckable = true, IsChecked = _state.Bypassed, IsEnabled = _state.CanBypass };
        _trayBypassItem.Click += (_, _) =>
        {
            if (_controller is null || !_controller.SetBypass(_trayBypassItem.IsChecked))
                _trayBypassItem.IsChecked = _state.Bypassed;
        };

        _trayLoungeItem = new MenuItem { Header = "Lounge mode", IsCheckable = true, IsChecked = _state.LoungeMode };
        _trayLoungeItem.Click += (_, _) =>
        {
            _state.LoungeMode = _trayLoungeItem.IsChecked;
            if (_state.LoungeMode)
            {
                if (_state.OverlayVisible) _state.OverlayVisible = false;
                else ShowMain();
            }
        };

        _trayOverlayItem = new MenuItem { Header = "Overlay mode", IsCheckable = true };
        _trayOverlayItem.Click += (_, _) => _state.OverlayVisible = _trayOverlayItem.IsChecked;

        _trayClickThroughItem = new MenuItem { Header = "Overlay click-through", IsCheckable = true,
            IsChecked = _state.OverlayClickThrough };
        _trayClickThroughItem.Click += (_, _) => _state.OverlayClickThrough = _trayClickThroughItem.IsChecked;

        var open = new MenuItem { Header = "Open AutoEqualizer", FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => OpenFullWindow();
        var exit = new MenuItem { Header = "Exit" };
        exit.Click += (_, _) => ExitApp();

        var menu = new ContextMenu();
        menu.Items.Add(open);
        menu.Items.Add(new Separator());
        menu.Items.Add(_trayBypassItem);
        menu.Items.Add(_trayLoungeItem);
        menu.Items.Add(_trayOverlayItem);
        menu.Items.Add(_trayClickThroughItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(exit);

        _tray = new TaskbarIcon
        {
            IconSource = new BitmapImage(new Uri("pack://application:,,,/Assets/app.ico")),
            ToolTipText = "AutoEqualizer",
            ContextMenu = menu,
        };
        _tray.TrayMouseDoubleClick += (_, _) => OpenFullWindow();
    }

    private void UpdateTrayToolTip()
    {
        if (_tray is null) return;
        _tray.ToolTipText = _state.HearingBypass
            ? $"AutoEqualizer: {_state.GenreName} (Bypassed)"
            : $"AutoEqualizer: {_state.GenreName}";
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.Bypassed):
                if (_trayBypassItem is not null) _trayBypassItem.IsChecked = _state.Bypassed;
                return;
            case nameof(AppState.HearingBypass):
                UpdateTrayToolTip();
                return;
            case nameof(AppState.CanBypass):
                if (_trayBypassItem is not null) _trayBypassItem.IsEnabled = _state.CanBypass;
                return;
            case nameof(AppState.LoungeMode):
                if (_trayLoungeItem is not null) _trayLoungeItem.IsChecked = _state.LoungeMode;
                _settings.LoungeMode = _state.LoungeMode;
                break;
            case nameof(AppState.OverlayVisible):
                // Overlay mode swaps the full window for the small panel, and back.
                if (_state.OverlayVisible)
                {
                    _main?.Hide();
                    _overlay?.Show();
                }
                else
                {
                    _overlay?.Hide();
                    ShowMain();
                }
                if (_trayOverlayItem is not null) _trayOverlayItem.IsChecked = _state.OverlayVisible;
                _settings.OverlayVisible = _state.OverlayVisible;
                break;
            case nameof(AppState.OverlayClickThrough):
                if (_trayClickThroughItem is not null) _trayClickThroughItem.IsChecked = _state.OverlayClickThrough;
                _settings.OverlayClickThrough = _state.OverlayClickThrough;
                break;
            case nameof(AppState.OverlayOpacity):
                _settings.OverlayOpacity = _state.OverlayOpacity;
                break;
            case nameof(AppState.AutoMode):
                _settings.AutoMode = _state.AutoMode;
                RememberManualPick();
                break;
            case nameof(AppState.LowVolumeBoost):
                _settings.LowVolumeBoost = _state.LowVolumeBoost;
                break;
            case nameof(AppState.PauseForCalls):
                _settings.PauseForCalls = _state.PauseForCalls;
                break;
            case nameof(AppState.VoiceModeForPodcasts):
                _settings.VoiceModeForPodcasts = _state.VoiceModeForPodcasts;
                break;
            case nameof(AppState.ListenToSongs):
                _settings.ListenToSongs = _state.ListenToSongs;
                break;
            case nameof(AppState.SuggestEasing):
                _settings.SuggestEasing = _state.SuggestEasing;
                break;
            case nameof(AppState.EaseAutomatically):
                _settings.EaseAutomatically = _state.EaseAutomatically;
                break;
            case nameof(AppState.RememberSongs):
                _settings.RememberSongs = _state.RememberSongs;
                break;
            case nameof(AppState.ShowDnaComparison):
                _settings.ShowDnaComparison = _state.ShowDnaComparison;
                break;
            case nameof(AppState.OnlineLookup):
                _settings.OnlineLookup = _state.OnlineLookup;
                break;
            case nameof(AppState.SmoothTransitions):
                _settings.SmoothTransitions = _state.SmoothTransitions;
                break;
            case nameof(AppState.Adjustment):
                // Dragging changes it many times a second. Save it once it stays still.
                _settings.Adjustment = _state.Adjustment?.Changes.ToArray();
                _saveLater ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
                {
                    _saveLater!.Stop();
                    _settings.Save();
                }, Dispatcher) { IsEnabled = false };
                _saveLater.Stop();
                _saveLater.Start();
                return;
            case nameof(AppState.BypassHotkey):
                _settings.BypassHotkey = _state.BypassHotkey;
                _state.HotkeyWarning = _hotkeys?.SetEnabled(_state.BypassHotkey, _state.VoiceHotkey);
                break;
            case nameof(AppState.VoiceHotkey):
                _settings.VoiceHotkey = _state.VoiceHotkey;
                _quickVoice?.SetEnabled(_state.VoiceHotkey);
                _state.HotkeyWarning = _hotkeys?.SetEnabled(_state.BypassHotkey, _state.VoiceHotkey);
                break;
            case nameof(AppState.TrueBypass):
                _settings.TrueBypass = _state.TrueBypass;
                break;
            case nameof(AppState.Theme):
                _settings.Theme = _state.Theme;
                ThemeManager.Apply(_state.Theme, _state.Appearance, _state.AlbumTint, _state.Motion, _state.HasTrack ? _state.CoverSeed : null);
                break;
            case nameof(AppState.Appearance):
                _settings.Appearance = _state.Appearance;
                ThemeManager.Apply(_state.Theme, _state.Appearance, _state.AlbumTint, _state.Motion, _state.HasTrack ? _state.CoverSeed : null);
                break;
            case nameof(AppState.AlbumTint):
                _settings.AlbumTint = _state.AlbumTint;
                ThemeManager.Apply(_state.Theme, _state.Appearance, _state.AlbumTint, _state.Motion, _state.HasTrack ? _state.CoverSeed : null);
                break;
            case nameof(AppState.Motion):
                _settings.Motion = _state.Motion;
                ThemeManager.Apply(_state.Theme, _state.Appearance, _state.AlbumTint, _state.Motion, _state.HasTrack ? _state.CoverSeed : null);
                break;
            case nameof(AppState.CoverSeed):
            case nameof(AppState.HasTrack):
                if (_state.AlbumTint)
                    ThemeManager.Apply(_state.Theme, _state.Appearance, _state.AlbumTint, _state.Motion, _state.HasTrack ? _state.CoverSeed : null);
                return;
            case nameof(AppState.GenreName):
                RememberManualPick();
                UpdateTrayToolTip();
                break;
            default:
                return;
        }
        _settings.Save();
    }

    private void RememberManualPick()
    {
        if (_state.AutoMode) return;
        _settings.ManualGenre = _state.Genre.ToString();
        _settings.ManualPreset = _state.ActiveCustom?.Name;
    }

    private void OpenFullWindow()
    {
        if (_state.OverlayVisible) _state.OverlayVisible = false; // Shows the main window.
        else ShowMain();
    }

    private void ShowMain()
    {
        if (_main is null) return;
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    private void ExitApp()
    {
        _exiting = true;
        _setup?.Close();
        _settings.Save();
        if (_main is not null)
        {
            _main.AllowClose = true;
            _main.Close();
        }
        _overlay?.Close();
        ThemeManager.StopWatchingSystemPreferences();
        _hotkeys?.Dispose();
        _quickVoice?.Dispose();
        _tray?.Dispose();
        _controller?.Dispose();
        Shutdown();
    }

    /// <summary>Signing out or shutting down doesn't go through Exit in the menu.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel)
        {
            if (_saveLater is { IsEnabled: true }) _settings.Save();
            ThemeManager.StopWatchingSystemPreferences();
            _hotkeys?.Dispose();
            _quickVoice?.Dispose();
            _controller?.Dispose();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ThemeManager.StopWatchingSystemPreferences();
        _hotkeys?.Dispose();
        _quickVoice?.Dispose();
        _tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
