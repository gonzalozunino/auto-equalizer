namespace AutoEqualizer.Controls;

/// <summary>What a curve needs so that the user can move it: <see cref="EqVisualizer.Live"/>.</summary>
public interface ILiveEq
{
    /// <summary>How many dB the user already moved this band.</summary>
    double ChangeAt(int band);

    /// <summary>False if it can't be moved now.</summary>
    bool AdjustBand(int band, double change);

    void ResetBand(int band);
    void ResetAdjustment();
    void SaveAdjustment();
    void UndoAdjustment();
}
