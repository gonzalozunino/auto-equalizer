using AutoEqualizer.Core.Personalization;
using Xunit;

public class ListenerLanguageTests
{
    // Original scenarios informed by the sources in docs/listener-language.md.
    [Theory]
    [InlineData("all i hear is bass", "Less bass")]
    [InlineData("the bass swallows the rest of the song", "Less bass")]
    [InlineData("the bass is drowning out the singer", "Less bass")]
    [InlineData("the bass covers up the lyrics", "Less bass")]
    [InlineData("too much rumble", "Less bass")]
    [InlineData("i want to feel the kick", "More bass")]
    [InlineData("give the low end more kick", "More bass")]
    [InlineData("the bass has no punch", "More bass")]
    [InlineData("there is barely any bass", "More bass")]
    [InlineData("the drums need more thump", "More bass")]
    [InlineData("i can hardly hear the words", "Clearer vocals")]
    [InlineData("the singing gets lost in the music", "Clearer vocals")]
    [InlineData("the vocals sound far away", "Clearer vocals")]
    [InlineData("the words get buried under the guitars", "Clearer vocals")]
    [InlineData("the s sounds are too sharp", "Softer highs")]
    [InlineData("every s is piercing", "Softer highs")]
    [InlineData("the cymbals are way too bright", "Softer highs")]
    [InlineData("make it darker", "Softer highs")]
    [InlineData("the highs are too bright", "Softer highs")]
    [InlineData("it sounds too dark", "More treble")]
    [InlineData("make it brighter", "More treble")]
    [InlineData("the music needs some sparkle", "More treble")]
    [InlineData("it sounds like a tin can", "Warmer tone")]
    [InlineData("it sounds too thin and tinny", "Warmer tone")]
    [InlineData("make it warmer", "Warmer tone")]
    [InlineData("all the instruments blur together", "Less muddiness")]
    [InlineData("the mix sounds like a blanket is over it", "Less muddiness")]
    [InlineData("everything sounds muffled", "Less muddiness")]
    [InlineData("i want better sound", null)]
    [InlineData("make it normal", null)]
    [InlineData("the voices disappear when i plug in my headphones", null)]
    [InlineData("remove the crackling", null)]
    [InlineData("more bass without changing the vocals", null)]
    [InlineData("i do not want more bass", null)]
    [InlineData("don't make it darker", null)]
    [InlineData("no more bass", null)]
    [InlineData("it sounds underwater when i plug in the cable", null)]
    [InlineData("the bass is fine", null)]
    [InlineData("make it wider", null)]
    [InlineData("the singer drowns out the bass", "Softer vocals")]
    [InlineData("the low end covers up the vocals", "Less bass")]
    [InlineData("the voice is overpowering the music", "Softer vocals")]
    [InlineData("i can barely hear the lyrics", "Clearer vocals")]
    [InlineData("the singing sounds distant", "Clearer vocals")]
    [InlineData("the vocals get buried in the mix", "Clearer vocals")]
    [InlineData("i want to feel the kick drum more", "More bass")]
    [InlineData("the kick has no weight", "More bass")]
    [InlineData("all i hear is the bass", "Less bass")]
    [InlineData("the treble sounds piercing", "Softer highs")]
    [InlineData("the high notes are way too sharp", "Softer highs")]
    [InlineData("the music sounds like a tin can", "Warmer tone")]
    [InlineData("everything is muffled", "Less muddiness")]
    [InlineData("i need a wider soundstage", null)]
    [InlineData("the sound cuts out when i plug in my speakers", null)]
    [InlineData("do not turn down the bass", null)]
    [InlineData("make it louder", null)]
    public void ListenerRequestsSelectTheIntendedCurve(string request, string? expected)
    {
        Assert.Equal(expected, SoundAssistant.Suggest(request)?.Description);
    }

    [Fact]
    public void ConnectionSymptomsGetSpecificFeedbackEvenWithAValidClause()
    {
        Assert.Null(SoundAssistant.Suggest("more bass, the cable is crackling", out var feedback));
        Assert.Contains("connection", feedback);
    }
}
