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
            var all = store.Load();
            Assert.Equal(2, all.Count);
            Assert.True(all[0].IsDefault);
            var loaded = all[1];
            Assert.Equal("Night", loaded.Name);
            Assert.Equal(-4, loaded.Gains[9]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void KeepsTheSourceGenreAndLoadsPresetsWithoutOne()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ae-presets-{Guid.NewGuid()}.json");
        try
        {
            var store = new CustomPresetStore(path);
            store.Save([new CustomPreset("Night", new double[10], "Jazz")]);
            Assert.Equal(Genre.Jazz, store.Load()[1].Source);

            File.WriteAllText(path, """
                [{"Name":"Old","Gains":[0,0,0,0,0,0,0,0,0,0],"IsDefault":false},
                 {"Name":"Newer","Gains":[0,0,0,0,0,0,0,0,0,0],"LearnedFrom":"Unheard"}]
                """);
            Assert.Equal(["Default", "Old", "Newer"], store.Load().Select(p => p.Name));
            Assert.All(store.Load(), p => Assert.Null(p.Source));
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
            var all = new CustomPresetStore(path).Load();
            Assert.Equal(2, all.Count);
            var loaded = all[1];
            Assert.Equal(EqPreset.MaxGain, loaded.Gains[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MissingFileHasOnlyFlatDefault()
    {
        var only = Assert.Single(new CustomPresetStore(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid()}.json")).Load());
        Assert.True(only.IsDefault);
        Assert.All(only.Gains, g => Assert.Equal(0, g));
    }

    [Fact]
    public void DefaultMovesToFrontKeepsEditedSoundAndIsNotDuplicated()
    {
        var list = CustomPresetStore.WithDefaultFirst([
            new CustomPreset("Night", new double[10]),
            new CustomPreset("default", [3, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
            new CustomPreset("Default", new double[10]),
        ]);
        Assert.Equal(["Default", "Night"], list.Select(p => p.Name));
        Assert.Equal(3, list[0].Gains[0]);
    }

    [Fact]
    public void NextNameSkipsTakenNumbers() =>
        Assert.Equal("My preset 2", CustomPresetStore.NextName([new CustomPreset("my preset 1", new double[10])]));

    [Fact]
    public void ApoFileNamesCustomPreset() =>
        Assert.Contains("Preset: Night", ApoConfig.RenderPreset(new CustomPreset("Night", new double[10]).ToEqPreset(), "Night"));
}
