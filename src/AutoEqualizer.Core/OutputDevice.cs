namespace AutoEqualizer.Core;

public enum OutputStatus { Unknown, NoDevice, NotConfigured, EffectsDisabled, Registered }

/// <summary>Registration of audio effects on one Windows playback endpoint. This is not an audio measurement.</summary>
public sealed record OutputDevice(Guid? EndpointId, string Name, OutputStatus Status)
{
    public static OutputDevice Unknown { get; } = new(null, "Default output", OutputStatus.Unknown);
    public static OutputDevice None { get; } = new(null, "No default output", OutputStatus.NoDevice);

    public bool NeedsSetup => Status is OutputStatus.NotConfigured or OutputStatus.EffectsDisabled;

    public string Details => Status switch
    {
        OutputStatus.Registered => "Equalizer APO is registered for this output.",
        OutputStatus.NotConfigured => "Open Equalizer APO’s Device Selector, select this output and restart Windows if prompted.",
        OutputStatus.EffectsDisabled => "Turn on Audio enhancements for this output in Windows Sound settings.",
        OutputStatus.NoDevice => "Connect speakers or headphones and select an output in Windows Sound settings.",
        _ => "Couldn’t verify Equalizer APO for this output. Check the device in Equalizer APO’s Device Selector."
    };

    // The pre-mix and post-mix classes can occupy different effect slots depending on the installation mode.
    private static readonly Guid PreMix = new("EACD2258-FCAC-4FF4-B36D-419E924A6D79");
    private static readonly Guid PostMix = new("EC1CC9CE-FAED-4822-828A-82A81A6F018F");

    public static OutputStatus Classify(IEnumerable<string>? effects, bool disabled)
    {
        if (effects is null) return OutputStatus.Unknown;
        foreach (var effect in effects)
            if (Guid.TryParse(effect, out var id) && (id == PreMix || id == PostMix))
                return disabled ? OutputStatus.EffectsDisabled : OutputStatus.Registered;
        return OutputStatus.NotConfigured;
    }
}
