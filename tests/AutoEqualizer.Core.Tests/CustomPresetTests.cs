using AutoEqualizer.Core;
using Xunit;

public class CustomPresetTests
{
    [Fact]
    public void SavesAndLoadsRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ae-presets-{Guid.NewGuid()}.json");
        try
        {
            var store = new CustomPresetStore(path);
            store.Save([new CustomPreset("Night", [-2, -1, 0, 1, 1, 1, 0, -2, -3, -4])]);
            var loaded = Assert.Single(store.Load());
            Assert.Equal("Night", loaded.Name);
            Assert.Equal(-4, loaded.Gains[9]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void IgnoresBrokenEntriesAndClamps()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ae-presets-{Guid.NewGuid()}.json");
        try
        {
            File.WriteAllText(path, """[{"Name":"","Gains":[0,0,0,0,0,0,0,0,0,0]},{"Name":"Short","Gains":[1]},{"Name":"Loud","Gains":[40,0,0,0,0,0,0,0,0,0]}]""");
            var loaded = Assert.Single(new CustomPresetStore(path).Load());
            Assert.Equal(EqPreset.MaxGain, loaded.Gains[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MissingFileIsEmpty() =>
        Assert.Empty(new CustomPresetStore(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid()}.json")).Load());

    [Fact]
    public void NextNameSkipsTakenNumbers() =>
        Assert.Equal("My preset 2", CustomPresetStore.NextName([new CustomPreset("my preset 1", new double[10])]));

    [Fact]
    public void ApoFileNamesCustomPreset() =>
        Assert.Contains("Preset: Night", ApoConfig.RenderPreset(new CustomPreset("Night", new double[10]).ToEqPreset(), "Night"));
}
