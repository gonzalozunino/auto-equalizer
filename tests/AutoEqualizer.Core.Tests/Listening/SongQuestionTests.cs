using AutoEqualizer.Core.Listening;
using Xunit;

namespace AutoEqualizer.Core.Tests.Listening;

public class SongQuestionTests
{
    [Theory]
    [InlineData("Why does this sound boomy?", SongTopic.Boomy)]
    [InlineData("why does this song sound so boomy", SongTopic.Boomy)]
    [InlineData("Why is the bass so loud?", SongTopic.Boomy)]
    [InlineData("Why is there so much bass in this song?", SongTopic.Boomy)]
    [InlineData("What makes this so bass heavy?", SongTopic.Boomy)]
    [InlineData("How come it's so boomy", SongTopic.Boomy)]
    [InlineData("why is the low end too strong", SongTopic.Boomy)]
    [InlineData("It sounds boomy", SongTopic.Boomy)]
    [InlineData("the bass is too loud", SongTopic.Boomy)]
    [InlineData("why does it sound muddy", SongTopic.Muddy)]
    [InlineData("this song is a bit muddy", SongTopic.Muddy)]
    [InlineData("Why does this sound harsh?", SongTopic.Harsh)]
    [InlineData("why are the voices so sharp?", SongTopic.Harsh)]
    [InlineData("Why’s this so bright", SongTopic.Harsh)]
    [InlineData("why is the treble so loud", SongTopic.Harsh)]
    public void Knows_what_bothers_the_user(string words, SongTopic topic) => Assert.Equal(topic, SongQuestion.Parse(words));

    [Theory]
    // They ask for more of it, or say that there isn't.
    [InlineData("make it sound boomy")]
    [InlineData("How do I make this boomy?")]
    [InlineData("I want it boomy")]
    [InlineData("why isn't this boomy?")]
    [InlineData("Why doesn’t this sound boomy")]
    [InlineData("why is it not boomy")]
    [InlineData("why is this no longer harsh")]
    [InlineData("why is there so little bass?")]
    [InlineData("why is the bass so weak")]
    [InlineData("why is the bass so quiet")]
    [InlineData("why does this sound less boomy than before")]
    [InlineData("why has the bass gone")]
    [InlineData("it sounds boomy and I love it")]
    [InlineData("why do I like boomy songs")]
    // About something else, or about two things.
    [InlineData("why does this sound thin")]
    [InlineData("why does this sound boomy and harsh")]
    [InlineData("why is this so loud")]
    [InlineData("the boomy song")]
    [InlineData("boomy")]
    [InlineData("why the bass")]
    [InlineData("more bass")]
    [InlineData("Dinner with friends")]
    [InlineData("why")]
    [InlineData("")]
    public void Leaves_the_rest_alone(string words) => Assert.Null(SongQuestion.Parse(words));

    [Theory]
    [InlineData("a bit less bass")]
    [InlineData("Less bass please")]
    [InlineData("even less boom")]
    [InlineData("can you cut the bass a little more down", false)]
    [InlineData("take more bass off")]
    [InlineData("take off some more of the bass", false)]
    [InlineData("still too boomy")]
    [InlineData("it's still boomy")]
    [InlineData("too much bass")]
    [InlineData("the bass is still too loud")]
    [InlineData("way too much bass still")]
    [InlineData("turn the bass down")]
    [InlineData("less punch")]
    [InlineData("reduce the mud and the bass", false)]
    public void Takes_more_off(string words, bool clear = true) => Moves(SongTopic.Boomy, words, FollowUp.Stronger, clear);

    [Theory]
    [InlineData("a bit more bass")]
    [InlineData("keep more punch")]
    [InlineData("bring some bass back")]
    [InlineData("bring back the bass")]
    [InlineData("too thin")]
    [InlineData("it's too thin now")]
    [InlineData("not enough bass")]
    [InlineData("there's too little bass")]
    [InlineData("the bass is gone")]
    [InlineData("it lost the punch")]
    [InlineData("the bass is too weak")]
    [InlineData("more warmth")]
    public void Gives_some_back(string words) => Moves(SongTopic.Boomy, words, FollowUp.Weaker, clear: true);

    [Theory]
    [InlineData("a bit softer highs", FollowUp.Stronger)]
    [InlineData("still harsh", FollowUp.Stronger)]
    [InlineData("less treble", FollowUp.Stronger)]
    [InlineData("too bright", FollowUp.Stronger)]
    [InlineData("keep the detail", FollowUp.Weaker)]
    [InlineData("it's too dull", FollowUp.Weaker)]
    [InlineData("not enough detail", FollowUp.Weaker)]
    [InlineData("more sparkle", FollowUp.Weaker)]
    public void Moves_the_highs(string words, FollowUp expected) => Moves(SongTopic.Harsh, words, expected, clear: true);

    /// <summary>A phrase may be refused, but never taken for the opposite.</summary>
    private static void Moves(SongTopic topic, string words, FollowUp expected, bool clear)
    {
        var got = SongQuestion.ParseFollowUp(topic, words);
        if (clear) Assert.Equal(expected, got);
        else Assert.Contains(got, new[] { expected, FollowUp.Unclear });
    }

    [Theory]
    [InlineData("a bit less")]
    [InlineData("more")]
    [InlineData("too much")]
    [InlineData("not enough")]
    [InlineData("a little softer")]
    [InlineData("don't cut the bass")]
    [InlineData("don't take the bass off")]
    [InlineData("not so much bass")]
    [InlineData("stop cutting the bass")]
    [InlineData("cut less bass")]
    [InlineData("less bass but keep the punch")]
    [InlineData("bass")]
    [InlineData("never less bass")]
    [InlineData("without less bass")]
    [InlineData("the bass isn't too loud")]
    [InlineData("not too thin")]
    public void Asks_when_it_isnt_sure(string words) => Assert.Equal(FollowUp.Unclear, SongQuestion.ParseFollowUp(SongTopic.Boomy, words));

    [Theory]
    [InlineData("clearer vocals")]
    [InlineData("less treble")]
    [InlineData("Dinner with friends")]
    [InlineData("")]
    public void Leaves_other_requests_to_the_assistant(string words) => Assert.Equal(FollowUp.None, SongQuestion.ParseFollowUp(SongTopic.Boomy, words));

    [Theory]
    [InlineData("why is there so little bass?")]
    [InlineData("why is the bass so weak")]
    [InlineData("why is the bass so quiet")]
    [InlineData("why has the bass gone")]
    [InlineData("why does this sound so thin")]
    [InlineData("why is this so dull")]
    [InlineData("why does this sound less boomy than before")]
    [InlineData("How do I make this boomy?")]
    [InlineData("why isn't this boomy?")]
    public void Other_questions_dont_go_the_other_way_either(string words)
    {
        var offsets = AutoEqualizer.Core.Personalization.SoundAssistant.Suggest(words)?.Offsets;
        Assert.True(offsets is null || (words.Contains("dull") ? offsets[8] : offsets[1]) >= 0, words);
    }

    /// <summary>Every way of asking, with every way of naming the sound: none may go the other way.</summary>
    [Fact]
    public void Never_goes_the_other_way()
    {
        string[] less = ["less {0}", "a bit less {0}", "much less {0}", "cut the {0}", "reduce the {0} a bit", "take some {0} off", "turn down the {0}",
            "too much {0}", "there's still too much {0}", "the {0} is too strong", "lower the {0} please", "could you tame the {0}", "I want less {0}", "drop the {0} a little",
            "less of the {0}", "way less {0}", "bring the {0} down", "get rid of the {0}", "the {0} is overwhelming", "I hate the {0}", "minus {0}"];
        string[] more = ["more {0}", "a bit more {0}", "bring back some {0}", "keep the {0}", "not enough {0}", "too little {0}", "I miss the {0}", "where did the {0} go",
            "raise the {0}", "boost the {0} a little", "don't lose the {0}", "leave me some {0}", "put the {0} back", "the {0} is too weak", "I need more {0}",
            "you cut too much {0}", "too much {0} is gone", "you took too much {0} away", "stop reducing the {0}", "don't cut the {0} so much", "less {0} cut", "undo the {0} cut",
            "you removed the {0}", "it needs {0}", "cut the {0} less", "no less {0}", "the {0} is too low", "take less {0} off", "take less {0} away", "why cut the {0}"];
        foreach (var (topic, names) in new[] { (SongTopic.Boomy, new[] { "bass", "punch", "low end", "lows", "kick", "boom" }), (SongTopic.Muddy, ["bass", "body", "warmth"]),
            (SongTopic.Harsh, ["treble", "highs", "detail", "sparkle", "presence"]) })
            foreach (var name in names)
            {
                foreach (var way in less) Assert.NotEqual(FollowUp.Weaker, SongQuestion.ParseFollowUp(topic, string.Format(way, name)));
                foreach (var way in more)
                {
                    var words = string.Format(way, name);
                    Assert.True(FollowUp.Stronger != SongQuestion.ParseFollowUp(topic, words), words);
                    Assert.Null(SongQuestion.Parse(words));
                }
            }
    }
}
