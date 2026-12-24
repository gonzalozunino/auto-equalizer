using Xunit;
using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.Core.Tests.Personalization;

public class MomentTests
{
    private const string Dinner = "Softer vocals  ·  Softer highs", Working = "Less bass  ·  Softer vocals",
        Night = "Less bass  ·  Softer highs", Party = "More bass  ·  More treble";

    [Theory]
    [InlineData("Dinner with friends", Dinner)]
    [InlineData("dinner with friends, keep it soft", Dinner)]
    [InlineData("Dinner with friends. Keep the voices soft.", Dinner)]
    [InlineData("having some people over for a barbecue", Dinner)]
    [InlineData("a dinner party at home", Dinner)]
    [InlineData("Working", Working)]
    [InlineData("I'm working, I need to focus", Working)]
    [InlineData("studying for an exam", Working)]
    [InlineData("Late at night", Night)]
    [InlineData("late at night, everyone is asleep", Night)]
    [InlineData("the baby is sleeping", Night)]
    [InlineData("I don't want to wake the neighbors", Night)]
    [InlineData("House party", Party)]
    [InlineData("working out at the gym", Party)]
    public void Moments_pick_from_the_assistants_changes(string request, string changes) =>
        Assert.Equal(changes, SoundAssistant.Suggest(request)?.Description);

    [Theory]
    [InlineData("dinner with friends", "Dinner with friends")]
    [InlineData("house party, less treble", "House party")]
    [InlineData("more bass", null)]
    public void The_moment_is_named_only_when_there_is_one(string request, string? moment) =>
        Assert.Equal(moment, SoundAssistant.Suggest(request)!.Moment);

    [Theory]
    [InlineData("late at night, clearer vocals", "Less bass  ·  Clearer vocals  ·  Softer highs")]
    [InlineData("party but less treble", "More bass  ·  Softer highs")] // What was asked for wins.
    [InlineData("dinner with friends and more bass", "More bass  ·  Softer vocals  ·  Softer highs")]
    [InlineData("less bass, the neighbors are sleepy", "Less bass  ·  Softer highs")]
    [InlineData("the high end is harsh at night", "Softer highs")]
    public void A_moment_and_a_change_work_together(string request, string changes) =>
        Assert.Equal(changes, SoundAssistant.Suggest(request)?.Description);

    [Theory]
    [InlineData("Softer highs, please", "Softer highs")] // How a microphone writes it.
    [InlineData("More base and clearer vocals", "More bass  ·  Clearer vocals")]
    [InlineData("keep the voices soft", "Softer vocals")]
    public void Dictated_requests_are_understood(string request, string changes) =>
        Assert.Equal(changes, SoundAssistant.Suggest(request)?.Description);

    [Theory]
    [InlineData("I'm not working")]
    [InlineData("no party")]
    [InlineData("what's for dinner")]
    [InlineData("is this working")]
    [InlineData("the subwoofer is working overtime")]
    [InlineData("party with louder guitars")] // Never half a request.
    [InlineData("dinner and less purple vocals")]
    [InlineData("play some jazz")]
    [InlineData("Like a rainy Tuesday")]
    [InlineData("cleaning the house")]
    [InlineData("my dog ate my shoes")]
    public void Anything_else_is_refused(string request) => Assert.Null(SoundAssistant.Suggest(request));

    [Fact]
    public void Moments_stay_inside_the_assistants_limits()
    {
        foreach (var request in new[] { "dinner with friends", "working", "late at night", "house party", "late at night, less bass and softer highs" })
            Assert.All(SoundAssistant.Suggest(request)!.Offsets, db => Assert.InRange(db, -2, 2));
    }
}
