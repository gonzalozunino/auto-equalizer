using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Listening;

namespace AutoEqualizer.SoundDna;

/// <summary>What Sound Assistant needs from the app.</summary>
public sealed class AssistantHost
{
    /// <summary>Name of the preset in use.</summary>
    public required string Preset { get; set; }

    /// <summary>Title of the song, or null if there is none.</summary>
    public string? Track { get; set; }

    /// <summary>Output gains including My Sound and low-volume compensation, without a session.</summary>
    public required double[] Basis { get; set; }

    /// <summary>The session to adjust, or null.</summary>
    public SoundSession? Session { get; init; }

    /// <summary>What repeats the same passage for Before and After. True if it's only about the playing song.</summary>
    public required Func<bool, ComparisonPlayer> Player { get; init; }

    /// <summary>Plays the suggested gains, or the original with false. False if it couldn't.</summary>
    public required Func<double[], bool, bool> Compare { get; init; }

    /// <summary>Goes back to the sound in use.</summary>
    public required Action EndCompare { get; init; }

    /// <summary>Turns the music down while the microphone listens, and back up.</summary>
    public required Action<bool> SetListening { get; init; }

    /// <summary>For questions about the playing song, or null where they can't be answered.</summary>
    public SongHost? Song { get; init; }

    /// <summary>What plays under the suggestion changed: another song, preset or change for the song.</summary>
    public event Action? Changed;

    /// <summary>Another song plays, or the music stopped or went on.</summary>
    public event Action? MusicChanged;

    public void OnMusicChanged() => MusicChanged?.Invoke();

    public void Update(string preset, string? track, double[] basis)
    {
        if (preset == Preset && track == Track && ReferenceEquals(basis, Basis)) return;
        (Preset, Track, Basis) = (preset, track, basis);
        Changed?.Invoke();
    }
}
