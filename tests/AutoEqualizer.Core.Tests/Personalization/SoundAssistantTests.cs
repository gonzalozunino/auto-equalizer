using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;

public class SoundAssistantTests
{
    [Theory]
    [InlineData("cleaner", "less muddy")]
    [InlineData("make the mix cleaner", "less muddy")]
    [InlineData("more clarity", "less muddy")]
    [InlineData("cleaner vocals", "clearer vocals")]
    [InlineData("more bassy", "more bass")]
    [InlineData("bassier", "more bass")]
    [InlineData("give me more low-end", "more bass")]
    [InlineData("too bassy", "less bass")]
    [InlineData("less bassy", "less bass")]
    [InlineData("cleaner and more bassy", "less muddy and more bass")]
    [InlineData("extreme bass, cleaner vocals", "massive bass and better vocals")]
    [InlineData("a lot more bass", "extreme bass")]
    [InlineData("extreme bass and more bass", "extreme bass")]
    public void ShortRequestsPreserveMeaning(string request, string equivalent)
    {
        var expected = Assert.IsType<SoundSuggestion>(SoundAssistant.Suggest(equivalent));
        var actual = Assert.IsType<SoundSuggestion>(SoundAssistant.Suggest(request));
        Assert.Equal(expected.Description, actual.Description);
        Assert.Equal(expected.Offsets.ToArray(), actual.Offsets.ToArray());
    }

    [Fact]
    public void BassStrengthChangesTheCurveWithoutRaisingTheLimit()
    {
        var light = SoundAssistant.Suggest("slightly more bass")!;
        var normal = SoundAssistant.Suggest("more bassy")!;
        var strong = SoundAssistant.Suggest("extreme bass")!;
        Assert.True(light.Offsets.Sum() < normal.Offsets.Sum());
        Assert.True(normal.Offsets.Sum() < strong.Offsets.Sum());
        Assert.All(strong.Offsets, gain => Assert.InRange(gain, 0, 2));
        Assert.All(strong.Offsets.Skip(4), gain => Assert.Equal(0, gain));
        Assert.Equal(12, strong.Apply(Enumerable.Repeat(11.5, 10).ToArray(), 1)[0]);
    }

    [Theory]
    [InlineData("extreme bass and less bassy")]
    [InlineData("more bassy and less bass")]
    [InlineData("no extreme bass")]
    [InlineData("not cleaner")]
    [InlineData("it sounds bad")]
    [InlineData("more vibe")]
    [InlineData("more energy")]
    [InlineData("don't make it bassy")]
    [InlineData("cleaner and surround sound")]
    [InlineData("bass")]
    public void ShorthandRejectsContradictionsAndUnknowns(string request) =>
        Assert.Null(SoundAssistant.Suggest(request));

    [Theory]
    [InlineData("the low end needs some oomph", "more bass")]
    [InlineData("the bass shakes the room too much", "less bass")]
    [InlineData("the singer gets drowned out", "clearer vocals")]
    [InlineData("i can barely hear the singer", "clearer vocals")]
    [InlineData("the vocals are in my face", "softer vocals")]
    [InlineData("give it some sparkle", "more treble")]
    [InlineData("the top end is a bit dull", "more treble")]
    [InlineData("those highs are killing my ears", "softer highs")]
    [InlineData("the cymbals sting", "softer highs")]
    [InlineData("it sounds ice cold", "warmer")]
    [InlineData("sounds like a blanket over the speakers", "less muddy")]
    [InlineData("it sounds underwater", "less muddy")]
    [InlineData("the kick sounds thin", "more bass")]
    [InlineData("the bass drowns everything out", "less bass")]
    [InlineData("the singer is barely audible", "clearer vocals")]
    [InlineData("the singer dominates the mix", "softer vocals")]
    [InlineData("the highs feel lifeless", "more treble")]
    [InlineData("the cymbals are too sharp", "softer highs")]
    [InlineData("make the track feel warmer", "warmer")]
    [InlineData("the whole song sounds muddy", "less muddy")]
    [InlineData("the bass feels weak, help me hear the lyrics better", "more bass, better vocals")]
    [InlineData("more bass and the singer gets lost behind the instruments", "more bass, better vocals")]
    public void SemanticParaphrasesUseCuratedCurves(string request, string expected)
    {
        var result = SoundAssistant.Suggest(request, out var feedback);
        Assert.True(result != null, feedback);
        Assert.Equal(SoundAssistant.Suggest(expected)!.Description, result.Description);
    }

    [Theory]
    [InlineData("the singer gets buried and the singer dominates the mix")]
    [InlineData("the kick sounds thin but less bass")]
    [InlineData("the singer is barely audible, add surround sound")]
    [InlineData("the vocals need more reverb")]
    [InlineData("more bass in my left ear")]
    [InlineData("the kick is fine")]
    [InlineData("the bass")]
    [InlineData("never boost the kick drum")]
    [InlineData("the singer is not too loud")]
    [InlineData("the singer is 10 db too loud")]
    public void SemanticFallbackRejectsAmbiguousRequests(string text) => Assert.Null(SoundAssistant.Suggest(text));

    [Theory]
    [InlineData("Deeper bass with vocal clarity", "More bass and clearer vocals")]
    [InlineData("more bass, better vocals", "More bass and clearer vocals")]
    [InlineData("More bass, and better vocals.", "More bass and clearer vocals")]
    [InlineData("Could you boost the bass & improve the voice?", "More bass and clearer vocals")]
    [InlineData("Fuller lows plus clearer dialogue", "More bass and clearer vocals")]
    [InlineData("Make the vocals stand out", "Clearer vocals")]
    [InlineData("Enhanced vocals", "Clearer vocals")]
    [InlineData("Can you give me a little more bass and less treble?", "slightly more bass, softer highs")]
    [InlineData("More warmth", "Make it warmer")]
    [InlineData("Less bass", "Reduce bass please")]
    [InlineData("Quieter vocals", "softer vocals")]
    [InlineData("Brighter", "more treble")]
    [InlineData("Remove muddiness", "less muddy")]
    [InlineData("Increase bass but lower the treble", "Make the bass deeper and reduce treble")]
    public void EnglishPhrasingsMatch(string request, string equivalent)
    {
        var suggestion = Assert.IsType<SoundSuggestion>(SoundAssistant.Suggest(request));
        var other = Assert.IsType<SoundSuggestion>(SoundAssistant.Suggest(equivalent));
        Assert.Equal(other.Offsets.ToArray(), suggestion.Offsets.ToArray());
        Assert.Equal(other.Description, suggestion.Description);
    }

    [Theory]
    [InlineData("Más graves")]
    [InlineData("More bass y menos agudos")]
    [InlineData("Quiero more bass")]
    [InlineData("Menos agudos")]
    [InlineData("Don't increase bass")]
    [InlineData("more bass, don't improve vocals")]
    [InlineData("better vocals and quieter voices")]
    [InlineData("more bass and less bass")]
    [InlineData("more bass and turn it up")]
    [InlineData("más graves y menos agudos y más brillo")]
    [InlineData("more bass 12 dB")]
    [InlineData("less bass boost")]
    [InlineData("spotify")]
    [InlineData("")]
    public void UnclearOrContradictoryRequestsMakeNoChange(string text) => Assert.Null(SoundAssistant.Suggest(text));

    [Fact]
    public void UnknownClauseIdentifiesThePartToRephraseWithoutApplyingTheRest()
    {
        Assert.Null(SoundAssistant.Suggest("more bass, surround sound", out var feedback));
        Assert.Contains("part 2", feedback);
        Assert.Null(SoundAssistant.Suggest("more bass and lower bass", out var conflict));
        Assert.Contains("Choose one direction", conflict);
    }

    [Fact]
    public void BoundedStrengthNeverMutatesOriginalOrStacksRepeats()
    {
        var suggestion = SoundAssistant.Suggest("More bass and more bass and warmer")!;
        var basis = new double[10];
        basis[0] = 11.5;
        var result = suggestion.Apply(basis, 1);
        Assert.Equal(11.5, basis[0]);
        Assert.Equal(12, result[0]);
        Assert.Equal(2, result[1]);
        Assert.Equal(1, suggestion.Apply(basis, 0.5)[1]);
        Assert.Equal(basis, suggestion.Apply(basis, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => suggestion.Apply(basis, double.NaN));
    }
}
