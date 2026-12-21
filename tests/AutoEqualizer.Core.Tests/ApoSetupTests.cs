using AutoEqualizer.Core;
using Xunit;

namespace AutoEqualizer.Core.Tests;

public class ApoSetupTests
{
    private static readonly DateTime Boot = new(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NotInstalledAsksToInstall() =>
        Assert.Equal(ApoSetupStep.Install, ApoSetup.StepFor(false, false, null, Boot));

    [Fact]
    public void InstalledSinceLastBootAsksToRestart() =>
        Assert.Equal(ApoSetupStep.Restart, ApoSetup.StepFor(true, false, Boot.AddMinutes(5), Boot));

    [Fact]
    public void RestartComesFirstEvenIfWritable() =>
        Assert.Equal(ApoSetupStep.Restart, ApoSetup.StepFor(true, true, Boot.AddMinutes(5), Boot));

    [Fact]
    public void InstalledBeforeBootButReadOnlyAsksForAccess() =>
        Assert.Equal(ApoSetupStep.Access, ApoSetup.StepFor(true, false, Boot.AddDays(-1), Boot));

    [Fact]
    public void UnknownInstallTimeSkipsRestart() =>
        Assert.Equal(ApoSetupStep.Access, ApoSetup.StepFor(true, false, null, Boot));

    [Fact]
    public void WritableAfterRestartIsDone() =>
        Assert.Equal(ApoSetupStep.Done, ApoSetup.StepFor(true, true, Boot.AddDays(-1), Boot));
}
