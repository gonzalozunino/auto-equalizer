using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna;

/// <summary>What Sound Assistant needs to answer questions about the playing song.</summary>
public sealed class SongHost
{
    /// <summary>The title of the song that can be asked about, or null if there is none.</summary>
    public required Func<string?> Track { get; init; }

    public required Func<SongTopic, SongAnswer> Ask { get; init; }

    /// <summary>The song of the answer is still the one that plays.</summary>
    public required Func<SongAnswer, bool> IsCurrent { get; init; }

    /// <summary>Plays the song with or without the filters. False if it couldn't.</summary>
    public required Func<SongAnswer, IReadOnlyList<PeqFilter>, bool, bool> Compare { get; init; }

    /// <summary>Keeps the filters for the song, or takes them back if there are none.</summary>
    public required Func<SongAnswer, IReadOnlyList<PeqFilter>, KeepResult> Keep { get; init; }

    /// <summary>Starts listening to the music app.</summary>
    public required Action TurnOn { get; init; }

    /// <summary>Tries to hear the song again.</summary>
    public required Action Retry { get; init; }

    /// <summary>My Sound can be opened for this output.</summary>
    public required bool CanTune { get; init; }

    /// <summary>The song, or what the app knows about it, may be different now.</summary>
    public event Action? Changed;

    public void OnChanged() => Changed?.Invoke();
}
