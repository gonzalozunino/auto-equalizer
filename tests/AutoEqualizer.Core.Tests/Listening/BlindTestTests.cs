using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using Xunit;

namespace AutoEqualizer.Core.Tests.Listening;

public sealed class BlindTestTests : IDisposable
{
    private const string Of = BlindTests.Easing;
    private readonly string _folder = Directory.CreateTempSubdirectory("ae-blind-").FullName;
    private string File => Path.Combine(_folder, "blind-tests.json");

    public void Dispose() => Directory.Delete(_folder, true);

    private static void Finish(BlindTests tests, int won, BlindAnswer rest = BlindAnswer.CantTell)
    {
        for (var i = tests.For(Of).Done; i < BlindTest.Rounds; i++) tests.Add(Of, i < won ? BlindAnswer.Change : rest, $"song {i}", write: true);
    }

    [Theory]
    [InlineData(14, 17)]
    [InlineData(15, 48)]
    [InlineData(16, 170)]
    [InlineData(17, 780)]
    [InlineData(18, 5000)]
    [InlineData(20, 1000000)]
    public void Tells_how_often_guessing_does_it(int wins, int oneIn) => Assert.Equal(oneIn, BlindTest.OneIn(wins));

    [Theory]
    [InlineData(14, false)]
    [InlineData(15, true)]
    public void Needs_fifteen_wins(int won, bool passed)
    {
        var tests = new BlindTests(File);
        Finish(tests, won);
        Assert.Equal(passed, tests.Passed(Of));
        Assert.Equal(won, tests.For(Of).Won);
        Assert.Equal(0, tests.For(Of).Lost); // "Can't tell" is nobody's win.
        tests.Add(Of, BlindAnswer.Change); // Too late.
        Assert.Equal(BlindTest.Rounds, tests.For(Of).Done);
    }

    [Fact]
    public void Fifteen_early_wins_are_not_enough()
    {
        var tests = new BlindTests();
        for (var i = 0; i < 19; i++) tests.Add(Of, BlindAnswer.Change);
        Assert.False(tests.Passed(Of));
        Assert.False(tests.For(Of).Passed);
    }

    [Fact]
    public void Goes_on_another_day_and_the_last_result_stays_until_the_next()
    {
        var tests = new BlindTests(File);
        tests.Add(Of, BlindAnswer.Original, "a", write: true);
        tests.Add("headphones:x:100", BlindAnswer.Change);
        tests = new BlindTests(File);
        Assert.Equal([BlindAnswer.Original], tests.For(Of).Answers);
        Assert.Equal(1, tests.For("headphones:x:100").Won);
        Assert.True(tests.Has(Of, "a"));
        Assert.False(tests.Has("headphones:x:100", "a"));

        Finish(tests, 19);
        Assert.True(tests.Passed(Of));
        tests.Restart(Of);
        tests = new BlindTests(File);
        Assert.Equal(0, tests.For(Of).Done);
        Assert.False(tests.Has(Of, "a"));
        Assert.True(tests.Passed(Of));
        Finish(tests, 5, BlindAnswer.Original);
        Assert.False(new BlindTests(File).Passed(Of));
        Assert.Equal(15, tests.For(Of).Lost);
    }

    [Fact]
    public void Writes_no_names_unless_it_may()
    {
        var tests = new BlindTests(File);
        tests.Add(Of, BlindAnswer.Change, "secret song");
        Assert.True(tests.Has(Of, "secret song"));
        Assert.DoesNotContain("secret", System.IO.File.ReadAllText(File));
        tests.Add(Of, BlindAnswer.Change, "known song", write: true);
        Assert.Contains("known", System.IO.File.ReadAllText(File));
        tests.ForgetSongs();
        Assert.DoesNotContain("known", System.IO.File.ReadAllText(File));
        Assert.True(tests.Has(Of, "known song"));
        Assert.Equal(2, new BlindTests(File).For(Of).Won);
        tests.Restart(Of);
        Assert.False(tests.Has(Of, "known song"));
        Assert.False(tests.Has(Of, "secret song"));
    }

    [Theory]
    [InlineData("""[null,{"Of":"easing"},{"Of":"","Answers":[]},{"Of":"easing","Answers":["Change","Nope"]},{"Of":"easing","Answers":["7"]}]""")]
    [InlineData("nonsense")]
    public void Ignores_what_it_cant_use(string json)
    {
        System.IO.File.WriteAllText(File, json);
        Assert.Equal(0, new BlindTests(File).For(Of).Done);
    }

    [Fact]
    public void Claiming_a_pass_that_the_answers_deny_doesnt_work()
    {
        var answers = string.Join(",", Enumerable.Repeat("\"CantTell\"", 20));
        System.IO.File.WriteAllText(File, $$"""[{"Of":"easing","Answers":[{{answers}}],"Passed":true}]""");
        Assert.False(new BlindTests(File).Passed(Of));
    }

    [Fact]
    public void Changes_nothing_if_it_cant_save()
    {
        Directory.CreateDirectory(File); // Something is in the way.
        var tests = new BlindTests(File);
        Assert.ThrowsAny<Exception>(() => tests.Add(Of, BlindAnswer.Change, "a"));
        Assert.Equal(0, tests.For(Of).Done);
        Assert.False(tests.Has(Of, "a"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_round_needs_both_and_knows_the_letters(bool changeIsA)
    {
        var round = new BlindRound(changeIsA);
        round.Listen(true);
        round.Listen(true);
        Assert.False(round.CanAnswer);
        round.Listen(false);
        Assert.True(round.CanAnswer);
        Assert.Equal(changeIsA, round.HasChange(true));
        Assert.Equal(!changeIsA, round.HasChange(false));
        Assert.Equal(BlindAnswer.Change, round.Answer(changeIsA));
        Assert.Equal(BlindAnswer.Original, round.Answer(!changeIsA));
        Assert.Equal(BlindAnswer.CantTell, round.Answer(null));
    }

    [Fact]
    public void The_order_is_random()
    {
        var random = new Random(7);
        Assert.InRange(Enumerable.Range(0, 1000).Count(_ => new BlindRound(random).HasChange(true)), 440, 560);
    }

    [Fact]
    public void Loudness_depends_on_the_song()
    {
        var preset = EqPreset.Create(Genre.Rock, 6, 6, 0, 0, 0, 0, 0, 0, 0, 0);
        var filters = new ParametricEq([new PeqFilter(FilterType.Peak, 60, 3, 1)]);
        double[] typical = new double[10], bassy = [15, 15, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal(preset.LoudnessWith(filters), preset.LoudnessWith(filters, null));
        Assert.Equal(preset.LoudnessWith(filters), preset.LoudnessWith(filters, typical), 6);
        Assert.Equal(preset.LoudnessWith(filters), preset.LoudnessWith(filters, [.. typical.Select(_ => 4.0)]), 6); // Only the balance counts.
        Assert.True(preset.LoudnessWith(null, bassy) > preset.LoudnessWith(null) + 2);
    }
}
