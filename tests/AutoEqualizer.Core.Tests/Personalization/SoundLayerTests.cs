using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;

public sealed class SoundLayerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ae-layers-").FullName;
    private static readonly EqPreset Rock = DefaultPresets.For(Genre.Rock);
    private static readonly double[] Flat = new double[10];
    private static readonly SoundProfile Bass = new(1, [3, 3, 1, 0, 0, 0, 0, 0, 0, 0]);
    private static SoundSession Dinner(double intensity = 1) =>
        new("Dinner with friends", SoundAssistant.Suggest("Dinner with friends")!, intensity);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private OutputProfiles Profiles(double? intensity = null)
    {
        var profiles = new OutputProfiles(_folder);
        profiles.Select(new OutputDevice(Guid.NewGuid(), "Audio", OutputStatus.Registered));
        if (intensity is not { } amount) return profiles;
        using var session = profiles.Begin(Rock, 0, (_, _) => true);
        Assert.True(session.Save(Bass, amount));
        return profiles;
    }

    [Theory]
    [InlineData("less bass")]
    [InlineData("more bass")]
    [InlineData("dinner with friends")]
    [InlineData("house party")]
    [InlineData("late at night")]
    [InlineData("more bassy cleaner vocals")]
    public void Assistant_preview_matches_the_live_session(string request)
    {
        var suggestion = Assert.IsType<SoundSuggestion>(SoundAssistant.Suggest(request));
        foreach (var profiles in new[] { Profiles(), Profiles(.7) })
        foreach (var genre in GenreInfo.All.Where(g => g != Genre.Flat))
        foreach (var strength in new[] { .5, 1 })
        foreach (var boost in new[] { 0, .5, 1 })
        {
            var preset = DefaultPresets.For(genre);
            var basis = profiles.SessionBasis(preset, boost, true);
            var preview = EqPreset.Create(Genre.Flat, suggestion.Apply(basis, strength));
            var session = new SoundSession(request, suggestion, strength);
            var live = profiles.Stack(preset, boost, true, session);
            Assert.Equal(live[^1].Before, basis);
            Assert.Equal(live[^1].After, preview.Gains);
        }
    }

    [Fact]
    public void Only_the_preset_when_nothing_else_is_in_use()
    {
        var layer = Assert.Single(Profiles().Stack(Rock, 0, true, null));
        Assert.Equal(SoundLayerKind.Preset, layer.Kind);
        Assert.Equal(Flat, layer.Before);
        Assert.Equal(Rock.Gains, layer.After);
    }

    [Fact]
    public void Every_layer_starts_where_the_previous_one_ended_and_the_last_is_what_plays()
    {
        var profiles = Profiles(0.5);
        var layers = profiles.Stack(Rock, 0.6, true, Dinner());
        Assert.Equal([SoundLayerKind.Preset, SoundLayerKind.MySound, SoundLayerKind.LowVolume, SoundLayerKind.Session],
            layers.Select(l => l.Kind));
        for (var i = 1; i < layers.Count; i++) Assert.Equal(layers[i - 1].After, layers[i].Before);
        Assert.Equal(Rock.Gains.Select((g, i) => g + Bass.OffsetsDb[i] / 2), layers[1].After);
        Assert.Equal(Dinner().Apply(profiles.Compose(Rock, 0.6, true).Gains), layers[^1].After);
    }

    [Fact]
    public void What_the_song_gives_back_comes_before_the_session()
    {
        double[] change = [-2, -1, 0, 0, 0, 0, 0, 0, 0, 0];
        var profiles = Profiles(0.5);
        var layers = profiles.Stack(Rock, 0.6, true, Dinner(), change);
        Assert.Equal([SoundLayerKind.Preset, SoundLayerKind.MySound, SoundLayerKind.LowVolume, SoundLayerKind.Song, SoundLayerKind.Session],
            layers.Select(l => l.Kind));
        for (var i = 1; i < layers.Count; i++) Assert.Equal(layers[i - 1].After, layers[i].Before);
        Assert.Equal(profiles.SessionBasis(Rock, 0.6, true, change), layers[^1].Before);
        Assert.Equal(Rock.Gains.Select((g, i) => g + change[i]), Profiles(0).Stack(Rock, 0, true, null, change)[^1].After);
    }

    [Fact]
    public void A_profile_that_is_off_or_at_zero_is_left_out()
    {
        Assert.Single(Profiles(0).Stack(Rock, 0, true, null));
        var profiles = Profiles(1);
        Assert.Equal(2, profiles.Stack(Rock, 0, true, null).Count);
        Assert.True(profiles.SetPlayback(false, 1));
        Assert.Single(profiles.Stack(Rock, 0, true, null));
    }

    [Theory]
    [InlineData(Genre.Flat, "No change")]
    [InlineData(Genre.Rock, "More bass · More treble")]
    [InlineData(Genre.Jazz, "More bass · A little more treble")]
    [InlineData(Genre.Acoustic, "Clearer vocals · More treble")]
    [InlineData(Genre.Classical, "A little more bass · More treble")]
    public void Presets_in_words(Genre genre, string expected) =>
        Assert.Equal(expected, SoundChange.Describe(Flat, DefaultPresets.For(genre).Gains));

    [Fact]
    public void A_session_in_words_matches_what_the_assistant_said()
    {
        var after = Dinner().Apply(Rock.Gains);
        Assert.Equal("Softer vocals · Softer highs", SoundChange.Describe(Rock.Gains, after));
        Assert.Equal("Clearer vocals · More treble", SoundChange.Describe(after, Rock.Gains).Replace("A little clearer", "Clearer"));
    }

    [Fact]
    public void A_change_outside_the_named_parts_is_not_hidden() =>
        Assert.Equal("Small changes", SoundChange.Describe(Flat, [0, 0, 0, -1, -1, 0, 0, 0, 0, 0]));
}
