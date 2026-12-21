using System.ComponentModel;
using System.Windows;
using AutoEqualizer.Core;
using AutoEqualizer.Services;
using Wpf.Ui.Controls;

namespace AutoEqualizer;

public partial class MainWindow : FluentWindow
{
    private readonly AppState _state;
    private readonly Dictionary<Genre, Wpf.Ui.Controls.Button> _genreButtons = new();

    /// <summary>Set by the app when it is really exiting, so closing doesn't just hide to the tray.</summary>
    public bool AllowClose { get; set; }

    private readonly AutoEqController _controller;

    public MainWindow(AppState state, AutoEqController controller)
    {
        _state = state;
        _controller = controller;
        DataContext = state;
        InitializeComponent();

        foreach (var genre in GenreInfo.All)
        {
            var button = new Wpf.Ui.Controls.Button
            {
                Content = genre.DisplayName(),
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(14, 6, 14, 6),
                Tag = genre,
            };
            button.Click += (_, _) => PickGenre(genre);
            _genreButtons[genre] = button;
            GenrePanel.Children.Add(button);
        }

        state.PropertyChanged += OnStateChanged;
        RefreshGenreButtons();
        RefreshOverlayButton();
        RefreshApoBanner();
        RefreshSpotifyBanner();
        ClientIdBox.Text = controller.SpotifyClientId ?? "";
    }

    private void PickGenre(Genre genre)
    {
        // A manual pick means the user wants this sound now, so stop following the song.
        _state.AutoMode = false;
        _state.Genre = genre;
        _state.Status = $"Manual preset: {genre.DisplayName()}";
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.Genre): RefreshGenreButtons(); break;
            case nameof(AppState.OverlayVisible): RefreshOverlayButton(); break;
            case nameof(AppState.ApoState): RefreshApoBanner(); break;
            case nameof(AppState.SpotifyConnected): RefreshSpotifyBanner(); break;
        }
    }

    private void RefreshGenreButtons()
    {
        foreach (var (genre, button) in _genreButtons)
            button.Appearance = genre == _state.Genre ? ControlAppearance.Primary : ControlAppearance.Secondary;
    }

    private void RefreshOverlayButton() =>
        OverlayButton.Content = _state.OverlayVisible ? "Hide overlay" : "Show overlay";

    private void RefreshApoBanner()
    {
        ApoBanner.Visibility = _state.ApoNeedsAttention ? Visibility.Visible : Visibility.Collapsed;
        switch (_state.ApoState)
        {
            case ApoState.NotInstalled:
                ApoTitle.Text = "Install Equalizer APO to hear the changes";
                ApoMessage.Text = "It's the free system-wide equalizer AutoEqualizer controls. During setup, tick the "
                                  + "speakers or headphones you use, then restart Windows and press Check again.";
                ApoActionButton.Content = "Download";
                break;
            case ApoState.NeedsPermission:
                ApoTitle.Text = "Allow AutoEqualizer to change Equalizer APO's settings";
                ApoMessage.Text = "Windows will ask for administrator permission once.";
                ApoActionButton.Content = "Allow access";
                break;
        }
    }

    private void OnApoAction(object sender, RoutedEventArgs e)
    {
        if (_state.ApoState == ApoState.NotInstalled)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ApoService.DownloadUrl) { UseShellExecute = true });
        else
            _controller.FixApoPermissions();
    }

    private void RefreshSpotifyBanner() =>
        SpotifyBanner.Visibility = _state.SpotifyConnected ? Visibility.Collapsed : Visibility.Visible;

    private void OnOpenDashboard(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://developer.spotify.com/dashboard") { UseShellExecute = true });

    private async void OnConnectSpotify(object sender, RoutedEventArgs e)
    {
        ConnectSpotifyButton.IsEnabled = false;
        try
        {
            await _controller.ConnectSpotifyAsync(ClientIdBox.Text);
        }
        finally
        {
            ConnectSpotifyButton.IsEnabled = true;
        }
    }

    private void OnApoRecheck(object sender, RoutedEventArgs e) => _controller.CheckApo();

    private void OnOverlayClick(object sender, RoutedEventArgs e) => _state.OverlayVisible = !_state.OverlayVisible;

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing the window keeps the app running in the tray.
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
