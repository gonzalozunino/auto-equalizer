namespace AutoEqualizer.Core.AdaptiveModel;

/// <summary>
/// One second of sound in four numbers. The exact recipe for each is in docs/adaptive-model.md.
/// </summary>
/// <param name="RmsDb">Mean level over all channels, in dB full scale.</param>
/// <param name="PeakDb">Highest absolute sample, in dB full scale.</param>
/// <param name="BassShare">Energy left by a gentle low-pass at 160 Hz, as a share of the total. Not dB.</param>
/// <param name="HighShare">Energy above a gentle split at 3500 Hz, as a share of the total. Not dB.</param>
public readonly record struct SpectrumFrame(double RmsDb, double PeakDb, double BassShare, double HighShare);
