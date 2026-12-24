using AutoEqualizer.Core.Personalization;
using Xunit;

public class CompoundRequestTests
{
    // Each group operates on a different aspect of the mix. Exercise both orders.
    private static readonly string[][] Groups =
    [
        ["more bassy", "bassier", "a bit more bass", "extreme bass", "punchier", "deeper bass",
            "less bassy", "less boom", "more low end", "boost the bass"],
        ["cleaner vocals", "clearer voice", "vocal clarity", "better singing", "bring out the vocals",
            "softer vocals", "louder vocals", "improve the voice", "clear vocals", "quieter voices"],
        ["softer highs", "more treble", "less harsh", "less treble", "more sparkle", "brighter",
            "more air", "smoother highs"],
        ["warmer", "more warmth", "less muddy", "less boxy"]
    ];

    [Fact]
    public void AdjacentPhrasesMatchAllOrderedPairsWithSeparators()
    {
        int count = 0;
        foreach (var first in Groups)
        foreach (var second in Groups.Where(g => g != first))
        foreach (var a in first)
        foreach (var b in second)
        {
            Equivalent($"{a} {b}", $"{a}, {b}");
            count++;
        }
        Assert.Equal(744, count);
    }

    [Fact]
    public void ThreeChangesPreserveStrengthAndEveryBand()
    {
        foreach (var bass in Groups[0])
        foreach (var voice in Groups[1])
        foreach (var highs in Groups[2])
            Equivalent($"{voice} {bass} {highs}", $"{bass}, {voice}, {highs}");
    }

    [Fact]
    public void BassyAndCleanerVocalsApplyBothCurves()
    {
        var result = Assert.IsType<SoundSuggestion>(SoundAssistant.Suggest("more bassy cleaner vocals"));
        Assert.Equal("More bass  ·  Clearer vocals", result.Description);
        Assert.Equal(new double[] { 2, 2, 1, -0.5, 0, 1, 2, 1, 0, 0 }, result.Offsets.ToArray());
    }

    [Theory]
    [InlineData("More BASSY   cleaner Vocals!", "more bass, better vocals")]
    [InlineData("give me punchy bass crisp vocals", "more bass, clearer vocals")]
    [InlineData("Make it bassier clean up the vocals", "more bass, clearer vocals")]
    [InlineData("more bassy cleaner vocals and warmer", "more bass, clearer vocals, warmer")]
    [InlineData("cleaner voice a little more bass less sharp highs", "clearer vocals, slightly more bass, softer highs")]
    [InlineData("bass up vocals down treble up", "more bass, softer vocals, more treble")]
    [InlineData("warmer sound clearer vocals less bass", "warmer, clearer vocals, less bass")]
    [InlineData("more bass cleaner vocals more bass", "more bass, clearer vocals")]
    [InlineData("more bass cleaner vocals + softer highs", "more bass, clearer vocals, softer highs")]
    [InlineData("more bassy cleener vocals", "more bass, clearer vocals")]
    [InlineData("more bas cleaner voclas", "more bass, clearer vocals")]
    [InlineData("more bass better vocal clarity", "more bass, clearer vocals")]
    [InlineData("more bassy clean vocals soft highs", "more bass, clearer vocals, softer highs")]
    [InlineData("louder bass cleaner vocals", "more bass, clearer vocals")]
    [InlineData("quieter bass cleaner vocals", "less bass, clearer vocals")]
    [InlineData("more bassy clearer vocals quieter highs", "more bass, clearer vocals, softer highs")]
    [InlineData("turn the bass up make the vocals louder", "more bass, clearer vocals")]
    [InlineData("stronger low end more vocal presence", "more bass, clearer vocals")]
    [InlineData("raise the bass soften the highs", "more bass, softer highs")]
    [InlineData("more bassy clean up vocals reduce highs", "more bass, clearer vocals, softer highs")]
    [InlineData("more bassy less harsh treble", "more bass, softer highs")]
    public void NaturalCombinations(string text, string expected) => Equivalent(text, expected);

    [Theory]
    [InlineData("more bassy cleaner vocals quieter vocals")]
    [InlineData("more bassy less bassy")]
    [InlineData("more bassy don't boost vocals")]
    [InlineData("more bassy cleaner vocals wider stereo")]
    [InlineData("more bassy cleaner vocals more")]
    [InlineData("more bassy cleaner vocals no hiss")]
    [InlineData("more bassy cleaner vocals less noise")]
    [InlineData("more bassy cleaner vocals softer highs warmer")]
    [InlineData("no more bassy cleaner vocals")]
    [InlineData("more bassy cleaner vocals 20 dB")]
    [InlineData("more bass better highs")]
    public void NeverApplyJustPartOfTheRequest(string text) => Assert.Null(SoundAssistant.Suggest(text));

    [Fact]
    public void FeedbackPointsToUnrecognizedEnding()
    {
        Assert.Null(SoundAssistant.Suggest("more bassy cleaner vocals wider stereo", out var message));
        Assert.Contains("wider stereo", message);
    }

    private static void Equivalent(string text, string separated)
    {
        var expected = Assert.IsType<SoundSuggestion>(SoundAssistant.Suggest(separated));
        var actual = SoundAssistant.Suggest(text, out var feedback);
        Assert.True(actual?.Description == expected.Description && actual.Offsets.SequenceEqual(expected.Offsets),
            $"{text} → {actual?.Description ?? feedback}, expected {expected.Description}");
    }
}
