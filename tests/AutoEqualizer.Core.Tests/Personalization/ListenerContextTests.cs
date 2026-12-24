using AutoEqualizer.Core.Personalization;
using Xunit;

public class ListenerContextTests
{
    [Theory]
    [InlineData("can we crank the bass up a couple of notches", "More bass")]
    [InlineData("the sub feels too faint on these headphones", "More bass")]
    [InlineData("i can barely feel the low end", "More bass")]
    [InlineData("make that kick drum louder than it is now", "More bass")]
    [InlineData("turn those lows down a little bit", "Less bass")]
    [InlineData("the bass sounds louder than everything else", "Less bass")]
    [InlineData("please dial down the sub a notch", "Less bass")]
    [InlineData("i wish the kick was quieter", "Less bass")]
    [InlineData("i cannot hear the lead singer during the chorus", "Clearer vocals")]
    [InlineData("could you bring those voices up slightly", "Clearer vocals")]
    [InlineData("the singing is difficult to follow", "Clearer vocals")]
    [InlineData("i want the dialogue louder than it is now", "Clearer vocals")]
    [InlineData("the vocals are louder than the rest of the track", "Softer vocals")]
    [InlineData("can we ease off the singing a touch", "Softer vocals")]
    [InlineData("could you turn that voice down some", "Softer vocals")]
    [InlineData("the singer is too in my face", "Softer vocals")]
    [InlineData("the high notes sound muted on my speakers", "More treble")]
    [InlineData("crank up the highs please", "More treble")]
    [InlineData("the cymbals need to come up a notch", "More treble")]
    [InlineData("i wish the treble were louder", "More treble")]
    [InlineData("the hi hats sound louder than everything else", "Softer highs")]
    [InlineData("could we reduce the top end a bit", "Softer highs")]
    [InlineData("turn down those cymbals", "Softer highs")]
    [InlineData("the high end needs to come down slightly", "Softer highs")]
    [InlineData("make the music a little less tinny", "Warmer tone")]
    [InlineData("can we make this track warmer", "Warmer tone")]
    [InlineData("make this song less muddy please", "Less muddiness")]
    [InlineData("can we make this recording less boxy", "Less muddiness")]
    [InlineData("are the vocals too loud on my speakers", null)]
    [InlineData("what makes the bass sound louder", null)]
    [InlineData("make the kick louder than the vocals", null)]
    [InlineData("make the sound louder overall", null)]
    [InlineData("do not lower the singing", null)]
    [InlineData("turn down my left headphone", null)]
    [InlineData("can you make the playback faster", null)]
    [InlineData("i like my bass as it is", null)]
    [InlineData("never crank the highs up", null)]
    [InlineData("the drums are loud enough", null)]
    [InlineData("make this louder than yesterday", null)]
    [InlineData("bring those vocals up without touching the highs", null)]
    public void InterpretRequestsAndComparisons(string text, string? expected)
    {
        Assert.Equal(expected, SoundAssistant.Suggest(text)?.Description);
    }
}
