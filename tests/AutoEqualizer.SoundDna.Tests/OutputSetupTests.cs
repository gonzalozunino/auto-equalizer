using System.IO;
using AutoEqualizer.Core;
using AutoEqualizer.Services;
using Xunit;

namespace AutoEqualizer.SoundDna.Tests;

public class OutputSetupTests
{
    [Fact]
    public void BusyPresetDoesNotRequestElevation()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var reader = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            ApoService.ProbePreset(path);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(OutputStatus.NotConfigured)]
    [InlineData(OutputStatus.EffectsDisabled)]
    public void DefaultOutputAloneDoesNotTriggerSetup(OutputStatus status)
    {
        var state = new AppState
        {
            Output = new OutputDevice(Guid.NewGuid(), "Unused Bluetooth", status),
            ApoState = ApoState.Ready,
            IsPlaying = true
        };
        Assert.False(state.ApoNeedsAttention);
        state.PlayerOnDefaultOutput = true;
        Assert.True(state.ApoNeedsAttention);
        state.PlayerOnDefaultOutput = false;
        Assert.False(state.ApoNeedsAttention);
        state.ApoState = ApoState.NeedsPermission;
        Assert.True(state.ApoNeedsAttention);
        state.ApoState = ApoState.NotInstalled;
        Assert.True(state.ApoNeedsAttention);
    }

    [Fact]
    public void SelectorUsesItsOwnFolderWhenInstalled()
    {
        var start = ApoService.DeviceSelectorStartInfo();
        if (start == null) return; // Optional external program on CI.
        Assert.True(start.UseShellExecute);
        Assert.True(System.IO.Path.IsPathFullyQualified(start.FileName));
        Assert.Equal(System.IO.Path.GetDirectoryName(start.FileName),
            System.IO.Path.TrimEndingDirectorySeparator(start.WorkingDirectory));
        Assert.Equal("DeviceSelector.exe", System.IO.Path.GetFileName(start.FileName));
    }
}
