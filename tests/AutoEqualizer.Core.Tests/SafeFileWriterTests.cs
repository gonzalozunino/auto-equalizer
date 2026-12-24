using AutoEqualizer.Core;
using Xunit;

namespace AutoEqualizer.Core.Tests;

public class SafeFileWriterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aeq-").FullName;
    private string PresetPath => Path.Combine(_dir, "preset.txt");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void IdenticalRoundedPresetDoesNotReloadApoAndExternalEditsAreDetected()
    {
        var basis = DefaultPresets.For(Genre.Flat);
        Assert.Null(ApoConfig.WritePreset(PresetPath, basis));
        File.SetLastWriteTimeUtc(PresetPath, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var stamp = File.GetLastWriteTimeUtc(PresetPath);
        var tiny = EqPreset.Create(Genre.Flat, [0.01,0,0,0,0,0,0,0,0,0]);
        Assert.Null(ApoConfig.WritePreset(PresetPath, tiny));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(PresetPath));
        File.WriteAllText(PresetPath, "Changed elsewhere");
        Assert.Null(ApoConfig.WritePreset(PresetPath, basis));
        Assert.Equal(ApoConfig.RenderPreset(basis), File.ReadAllText(PresetPath));
    }

    [Fact]
    public void WritesNewText()
    {
        File.WriteAllText(PresetPath, "old");
        Assert.Null(SafeFileWriter.Write(PresetPath, "new", sleep: _ => { }));
        Assert.Equal("new", File.ReadAllText(PresetPath));
        Assert.False(File.Exists(PresetPath + ".tmp"));
    }

    [Fact]
    public void RetriesAccessDeniedThenSucceeds()
    {
        File.WriteAllText(PresetPath, "old");
        var calls = 0;
        var error = SafeFileWriter.Write(PresetPath, "new", (from, to) =>
        {
            if (++calls < 3) throw new UnauthorizedAccessException("Access to the path is denied.");
            File.Move(from, to, overwrite: true);
        }, _ => { });
        Assert.Null(error);
        Assert.Equal(3, calls);
        Assert.Equal("new", File.ReadAllText(PresetPath));
    }

    [Fact]
    public void KeepsTheOldFileIntactWhenEveryAttemptFails()
    {
        File.WriteAllText(PresetPath, "valid preset");
        var calls = 0;
        var error = SafeFileWriter.Write(PresetPath, "new", (_, _) =>
        {
            calls++;
            throw new UnauthorizedAccessException("Access to the path is denied.");
        }, _ => { });
        Assert.IsType<UnauthorizedAccessException>(error);
        Assert.Equal(SafeFileWriter.DefaultAttempts, calls);
        Assert.Equal("valid preset", File.ReadAllText(PresetPath));
        Assert.False(File.Exists(PresetPath + ".tmp"));
    }

    [Fact]
    public void SharingViolationsAreRetriedToo()
    {
        File.WriteAllText(PresetPath, "old");
        var calls = 0;
        Assert.Null(SafeFileWriter.Write(PresetPath, "new", (from, to) =>
        {
            if (++calls == 1) throw new IOException("The process cannot access the file because it is being used by another process.");
            File.Move(from, to, overwrite: true);
        }, _ => { }));
        Assert.Equal("new", File.ReadAllText(PresetPath));
    }
}
