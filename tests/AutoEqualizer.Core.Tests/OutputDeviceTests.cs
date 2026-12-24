using AutoEqualizer.Core;
using Xunit;

public class OutputDeviceTests
{
    private const string MicrosoftEffect = "{C9453E73-8C5C-4463-9984-AF8BAB2F5447}";
    private const string PreMix = "{EACD2258-FCAC-4FF4-B36D-419E924A6D79}";
    private const string PostMix = "ec1cc9ce-faed-4822-828a-82a81a6f018f";

    [Theory]
    [InlineData(PreMix)]
    [InlineData(PostMix)]
    public void RecognizesEitherClassAmongOtherEffects(string effect)
    {
        string[] effects = [MicrosoftEffect, effect, "invalid"];
        Assert.Equal(OutputStatus.Registered, OutputDevice.Classify(effects, disabled: false));
        Assert.Equal(OutputStatus.EffectsDisabled, OutputDevice.Classify(effects, disabled: true));
    }

    [Fact]
    public void OtherEffectsAreNotEvidenceOfEqualizerApo()
    {
        Assert.Equal(OutputStatus.NotConfigured, OutputDevice.Classify([MicrosoftEffect], false));
        Assert.Equal(OutputStatus.NotConfigured, OutputDevice.Classify([], false));
    }

    [Fact]
    public void MissingEffectStoreIsInconclusive()
    {
        Assert.Equal(OutputStatus.Unknown, OutputDevice.Classify(null, false));
        Assert.False(OutputDevice.Unknown.NeedsSetup);
        Assert.False(OutputDevice.None.NeedsSetup);
        Assert.NotEqual(OutputDevice.None.Status, OutputDevice.Unknown.Status);
    }

    [Theory]
    [InlineData(OutputStatus.Registered, false)]
    [InlineData(OutputStatus.NotConfigured, true)]
    [InlineData(OutputStatus.EffectsDisabled, true)]
    public void SetupWarningDependsOnTheEndpoint(OutputStatus status, bool warn)
    {
        var device = new OutputDevice(Guid.NewGuid(), "Speakers", status);
        Assert.Equal(warn, device.NeedsSetup);
        Assert.NotEqual(device, device with { EndpointId = Guid.NewGuid() });
    }
}
