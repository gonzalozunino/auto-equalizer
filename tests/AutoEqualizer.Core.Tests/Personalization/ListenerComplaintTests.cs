using AutoEqualizer.Core.Personalization;
using Xunit;

public class ListenerComplaintTests
{
    [Theory]
    [InlineData("the vocals are way too far forward", "Softer vocals")]
    [InlineData("please move the vocals forward", "Clearer vocals")]
    [InlineData("the lead singer feels a bit too close", "Softer vocals")]
    [InlineData("push the singer a little closer", "Clearer vocals")]
    [InlineData("the kick is much too loud today", "Less bass")]
    [InlineData("the kick drum is much too quiet", "More bass")]
    [InlineData("the bass is too far forward", "Less bass")]
    [InlineData("the lower notes are barely there", "More bass")]
    [InlineData("the hi hats sound a bit too sharp", "Softer highs")]
    [InlineData("the treble is a bit too faint", "More treble")]
    [InlineData("the high end sounds way too strong", "Softer highs")]
    [InlineData("I can't make out the lyrics", "Clearer vocals")]
    [InlineData("I can’t really hear the singing", "Clearer vocals")]
    [InlineData("i can barely make out the words", "Clearer vocals")]
    [InlineData("I can't hear the kick drum", "More bass")]
    [InlineData("I can't hear much of the top end", "More treble")]
    [InlineData("i can hardly hear any bass at all", "More bass")]
    [InlineData("I wish I could hear the cymbals better", "More treble")]
    [InlineData("the singing is almost inaudible", "Clearer vocals")]
    [InlineData("the bass is practically inaudible", "More bass")]
    public void DistinguishesAComplaintFromADesiredChange(string text, string expected) =>
        Assert.Equal(expected, SoundAssistant.Suggest(text)?.Description);

    [Theory]
    [InlineData("why is my bass too loud")]
    [InlineData("is the singer too quiet")]
    [InlineData("how do I get more treble")]
    [InlineData("the vocals are loud enough already")]
    [InlineData("I can't hear the bass in my right ear")]
    [InlineData("I can't turn the treble up")]
    [InlineData("I can't hear anything")]
    [InlineData("I don't want the singer too close")]
    [InlineData("i love the extra bass")]
    [InlineData("is the treble too harsh")]
    [InlineData("i can hear the bass just fine")]
    [InlineData("the singer is already too quiet so never reduce it")]
    public void ExcludesQuestionsNegationsAndPlaybackFaults(string text) =>
        Assert.Null(SoundAssistant.Suggest(text));
}
