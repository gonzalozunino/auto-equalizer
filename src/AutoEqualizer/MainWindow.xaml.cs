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

    public MainWindow(AppState state)
    {
        _state = state;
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
        }
    }

    private void RefreshGenreButtons()
    {
        foreach (var (genre, button) in _genreButtons)
            button.Appearance = genre == _state.Genre ? ControlAppearance.Primary : ControlAppearance.Secondary;
    }

    private void RefreshOverlayButton() =>
        OverlayButton.Content = _state.OverlayVisible ? "Hide overlay" : "Show overlay";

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
