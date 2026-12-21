using System.ComponentModel;
using System.Runtime.CompilerServices;
using AutoEqualizer.Core;

namespace AutoEqualizer.Services;

/// <summary>Shared, observable state that every window binds to.</summary>
public sealed class AppState : INotifyPropertyChanged
{
    private Genre _genre = Genre.Flat;
    private string _trackTitle = "Nothing playing";
    private string _artist = "Start a song in Spotify";
    private bool _isPlaying;
    private bool _autoMode = true;
    private string _status = "Ready";
    private bool _overlayVisible;
    private bool _overlayClickThrough;
    private double _overlayOpacity = 0.9;
    private Genre? _detectedGenre;
    private ApoState _apoState = ApoState.NotInstalled;
    private bool _spotifyConnected;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Genre Genre
    {
        get => _genre;
        set
        {
            if (Set(ref _genre, value))
            {
                OnPropertyChanged(nameof(GenreName));
                OnPropertyChanged(nameof(Gains));
            }
        }
    }

    public string GenreName => _genre.DisplayName();

    public IReadOnlyList<double> Gains => DefaultPresets.For(_genre).Gains;

    public string TrackTitle { get => _trackTitle; set => Set(ref _trackTitle, value); }

    public string Artist { get => _artist; set => Set(ref _artist, value); }

    public bool IsPlaying { get => _isPlaying; set => Set(ref _isPlaying, value); }

    /// <summary>When on, the genre follows the playing song. When off, the user's manual pick sticks.</summary>
    public bool AutoMode { get => _autoMode; set => Set(ref _autoMode, value); }

    public string Status { get => _status; set => Set(ref _status, value); }

    /// <summary>The genre found for the playing song, even when a manual pick is active.</summary>
    public Genre? DetectedGenre { get => _detectedGenre; set => Set(ref _detectedGenre, value); }

    public ApoState ApoState
    {
        get => _apoState;
        set
        {
            if (Set(ref _apoState, value)) OnPropertyChanged(nameof(ApoNeedsAttention));
        }
    }

    public bool SpotifyConnected { get => _spotifyConnected; set => Set(ref _spotifyConnected, value); }

    public bool ApoNeedsAttention => _apoState != ApoState.Ready;

    public bool OverlayVisible { get => _overlayVisible; set => Set(ref _overlayVisible, value); }

    /// <summary>When on, the overlay ignores the mouse so it can sit over games or videos.</summary>
    public bool OverlayClickThrough { get => _overlayClickThrough; set => Set(ref _overlayClickThrough, value); }

    public double OverlayOpacity
    {
        get => _overlayOpacity;
        set => Set(ref _overlayOpacity, Math.Clamp(value, 0.3, 1));
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
