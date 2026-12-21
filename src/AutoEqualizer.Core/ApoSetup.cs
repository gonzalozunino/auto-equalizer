namespace AutoEqualizer.Core;

/// <summary>Where the user is in getting Equalizer APO working (the Store build can't install it for them).</summary>
public enum ApoSetupStep
{
    Install,
    Restart,
    Access,
    Done,
}

public static class ApoSetup
{
    /// <summary>
    /// Picks the step to show. APO only starts processing audio after Windows restarts, so an install
    /// newer than the last boot still needs a restart.
    /// </summary>
    public static ApoSetupStep StepFor(bool installed, bool writable, DateTime? installedUtc, DateTime lastBootUtc)
    {
        if (!installed) return ApoSetupStep.Install;
        if (installedUtc is { } at && at > lastBootUtc) return ApoSetupStep.Restart;
        return writable ? ApoSetupStep.Done : ApoSetupStep.Access;
    }
}
