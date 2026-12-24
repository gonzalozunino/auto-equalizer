using AutoEqualizer.Core.Personalization;
using Xunit;

public class ListenerClassifierTests
{
    [Theory]
    [InlineData("the sub hits way too hard for this track", "Less bass")]
    [InlineData("let me hear the vocals over those drums", "Clearer vocals")]
    [InlineData("the highs seem absent on my new buds", "More treble")]
    [InlineData("the high end is harsh at night", "Softer highs")]
    [InlineData("the entire thing sounds metallic on these buds", "Warmer tone")]
    [InlineData("the song sounds boxy on these little speakers", "Less muddiness")]
    public void LocalWeightsRouteParaphrases(string request, string expected)
    {
        var suggestion = Assert.IsType<SoundSuggestion>(SoundAssistant.Suggest(request));
        Assert.Equal(expected, suggestion.Description);
        Assert.All(suggestion.Offsets, gain => Assert.InRange(gain, -2, 2));
    }

    [Theory]
    [InlineData("make this more exciting")]
    [InlineData("give me less and more treble at once")]
    [InlineData("can you make the vocals sit deeper in the mix")]
    [InlineData("more bass, cut out the background chatter")]
    [InlineData("the bassline needs to sit further back")]
    public void RefusesAmbiguousOrConflictingPredictions(string request) =>
        Assert.Null(SoundAssistant.Suggest(request));
}
