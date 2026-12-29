using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.SoundDna;

/// <summary>What Sound Assistant needs from the app.</summary>
public sealed class AssistantHost
{
    /// <summary>Name of the preset in use.</summary>
    public required string Preset { get; init; }

    /// <summary>Title of the song, or null if there is none.</summary>
    public string? Track { get; init; }

    /// <summary>Output gains including My Sound and low-volume compensation, without a session.</summary>
    public required double[] Basis { get; init; }

    /// <summary>The session to adjust, or null.</summary>
    public SoundSession? Session { get; init; }

    /// <summary>Plays the suggested gains, or the original with false. False if it couldn't.</summary>
    public required Func<double[], bool, bool> Compare { get; init; }

    /// <summary>Goes back to the sound in use.</summary>
    public required Action EndCompare { get; init; }

    /// <summary>Turns the music down while the microphone listens, and back up.</summary>
    public required Action<bool> SetListening { get; init; }

    /// <summary>For questions about the playing song, or null where they can't be answered.</summary>
    public SongHost? Song { get; init; }
}
