using AutoEqualizer.Core.Personalization;
using Xunit;

public class ListenerDirectionTests
{
    [Theory]
    [InlineData("less warm")]
    [InlineData("make it less warm")]
    [InlineData("too warm")]
    [InlineData("the sound is too warm")]
    [InlineData("vocals too clear")]
    [InlineData("less body")]
    [InlineData("too full")]
    [InlineData("too clean")]
    [InlineData("the sound is too clean")]
    [InlineData("the bass isnt too loud")]
    [InlineData("the vocals arent harsh")]
    [InlineData("the treble isnt harsh")]
    [InlineData("the guitar is too loud")]
    [InlineData("less vocal clarity")]
    [InlineData("the bass wasnt too loud")]
    [InlineData("the treble doesnt sound harsh")]
    [InlineData("cut the warmth")]
    [InlineData("take away some warmth")]
    [InlineData("dial the warmth back")]
    [InlineData("too cozy")]
    [InlineData("cut the clarity")]
    [InlineData("reduce the vocal clarity")]
    [InlineData("reduce the darkness")]
    [InlineData("more darkness")]
    [InlineData("the bass hasnt been too loud")]
    [InlineData("the bass hasn't been too loud")]
    [InlineData("the bass aint too loud")]
    [InlineData("the bass wont be too loud")]
    [InlineData("the bass cant be too loud")]
    [InlineData("the vocals havent been too loud")]
    [InlineData("the treble hasnt been harsh")]
    [InlineData("the vocals are hardly too loud")]
    public void NeverInvertAnUnsupportedRequest(string text) => Assert.Null(SoundAssistant.Suggest(text));

    public static TheoryData<string> Reductions =>
    [
        "less", "reduce the", "lower the", "cut the", "remove the", "remove some of the", "take away some", "take out the",
        "too much", "way too much", "drop the", "tame the", "tone down the", "turn down the", "pull back the", "dial back the",
        "get rid of the", "decrease the", "ease off the", "there is too much", "i want less", "a little less",
    ];

    [Theory]
    [MemberData(nameof(Reductions))]
    public void AskingForLessNeverRaisesIt(string reduce)
    {
        string[] raising = ["More bass", "Clearer vocals", "More treble", "Warmer tone", "Less muddiness"];
        foreach (var quality in new[]
                 {
                     "warmth", "body", "richness", "clarity", "sparkle", "air", "brightness", "detail", "brighter highs", "crisp highs",
                     "treble", "bass", "deep bass", "punch", "low end", "vocals", "clear vocals", "vocal clarity", "presence", "shimmer",
                 })
        {
            var description = SoundAssistant.Suggest($"{reduce} {quality}")?.Description ?? "";
            Assert.False(raising.Any(description.Contains), $"{reduce} {quality}: {description}");
        }
    }

    [Theory]
    [InlineData("too forward vocals", "Softer vocals")]
    [InlineData("the vocals are too far forward", "Softer vocals")]
    [InlineData("too forward highs", "Softer highs")]
    [InlineData("bring vocals forward", "Clearer vocals")]
    [InlineData("i cant hear the bass", "More bass")]
    [InlineData("i can't hear the vocals", "Clearer vocals")]
    [InlineData("i cant stand the harsh treble", "Softer highs")]
    [InlineData("too quiet bass", "More bass")]
    [InlineData("too dark", "More treble")]
    [InlineData("too thin", "Warmer tone")]
    [InlineData("reduce muddiness", "Less muddiness")]
    public void TheGuardKeepsValidComplaints(string text, string expected) =>
        Assert.Equal(expected, SoundAssistant.Suggest(text)?.Description);

    [Theory]
    [InlineData("highs too soft", "More treble")]
    [InlineData("too crisp highs", "Softer highs")]
    [InlineData("less brighter", "Softer highs")]
    [InlineData("too deep bass", "Less bass")]
    [InlineData("could you make the low end a little louder", "More bass")]
    [InlineData("can you make the low end a little quieter", "Less bass")]
    [InlineData("bring the lead vocals up a notch", "Clearer vocals")]
    [InlineData("bring the lead vocals down a notch", "Softer vocals")]
    [InlineData("dial up the top end a touch", "More treble")]
    [InlineData("dial back the top end a touch", "Softer highs")]
    [InlineData("the hi hats could be a little louder", "More treble")]
    [InlineData("the hi hats could be a little quieter", "Softer highs")]
    [InlineData("the bass needs to be louder", "More bass")]
    [InlineData("the bass is far too loud", "Less bass")]
    [InlineData("a bit louder on the vocals please", "Clearer vocals")]
    [InlineData("a bit quieter on the vocals please", "Softer vocals")]
    [InlineData("ease off the kick drum a bit", "Less bass")]
    [InlineData("turn the singer up a bit", "Clearer vocals")]
    [InlineData("turn the singer down a bit", "Softer vocals")]
    public void UnderstandsDirectedBandAdjustments(string request, string expected)
    {
        Assert.Equal(expected, SoundAssistant.Suggest(request)?.Description);
    }

    [Theory]
    [InlineData("make it louder")]
    [InlineData("can you make the track louder")]
    [InlineData("make the voice louder than the bass")]
    [InlineData("the vocals are already loud enough")]
    [InlineData("the cymbals are fine")]
    [InlineData("do not make the low end louder")]
    [InlineData("please leave the lead vocals alone")]
    [InlineData("make the bass quieter and louder")]
    [InlineData("turn up the stereo")]
    [InlineData("make the kick drum louder in the left ear")]
    public void RejectsUnsupportedOrAmbiguousAdjustments(string request)
    {
        Assert.Null(SoundAssistant.Suggest(request));
    }
}
