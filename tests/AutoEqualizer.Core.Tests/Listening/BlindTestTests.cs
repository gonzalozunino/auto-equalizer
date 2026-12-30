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

    /// <summary>C is the change, O the original and - "Can't tell".</summary>
    private static BlindAnswer[] Votes(string votes) =>
        [.. votes.Select(v => v switch { 'C' => BlindAnswer.Change, 'O' => BlindAnswer.Original, _ => BlindAnswer.CantTell })];

    private static void Add(BlindTests tests, string votes, string of = Of)
    {
        foreach (var vote in Votes(votes)) tests.Add(of, vote, $"song {tests.For(of).Done}", write: true);
    }

    [Theory]
    [InlineData("", Verdict.Open)]
    [InlineData("CCCCC", Verdict.Open)]
    [InlineData("CCCCCC", Verdict.Change)]
    [InlineData("OOOOOO", Verdict.Original)]
    [InlineData("---", Verdict.NoDifference)]
    [InlineData("CC---", Verdict.NoDifference)]
    [InlineData("CO", Verdict.Open)] // At least three rounds.
    [InlineData("COC", Verdict.NoPreference)]
    [InlineData("CCCCCO", Verdict.NoPreference)]
    [InlineData("CCC-", Verdict.Open)] // It may be that they can't hear it.
    [InlineData("CCC-C", Verdict.NoPreference)]
    [InlineData("CCCC--", Verdict.NoPreference)] // Six rounds at most.
    public void Recommends_only_with_six_of_six(string votes, Verdict verdict) => Assert.Equal(verdict, BlindRules.Recommend.Of(Votes(votes)));

    [Theory]
    [InlineData("CCCCC", Verdict.Open)]
    [InlineData("CCCCCC", Verdict.Change)]
    [InlineData("OOOOOO", Verdict.Original)]
    [InlineData("CCOCCC", Verdict.Open)]
    [InlineData("-CCCCCC", Verdict.Open)] // Six in a row later isn't six of six.
    [InlineData("CCOCCCCCC", Verdict.Open)]
    [InlineData("CCOCCCCCCC", Verdict.Change)]
    [InlineData("OO-OOOOOOO", Verdict.Original)]
    [InlineData("CCOO", Verdict.NoPreference)]
    [InlineData("CCCCCOO", Verdict.NoPreference)]
    [InlineData("CO-", Verdict.Open)]
    [InlineData("CO---", Verdict.NoDifference)]
    [InlineData("---", Verdict.NoDifference)]
    public void Automates_with_six_of_six_or_nine_of_ten(string votes, Verdict verdict) => Assert.Equal(verdict, BlindRules.Automate.Of(Votes(votes)));

    [Fact]
    public void Tells_how_often_guessing_does_it()
    {
        foreach (var rules in new[] { BlindRules.Recommend, BlindRules.Automate })
        {
            double Chance(BlindAnswer[] answers) => rules.Of(answers) switch
            {
                Verdict.Change => 1,
                Verdict.Open => (Chance([.. answers, BlindAnswer.Change]) + Chance([.. answers, BlindAnswer.Original])) / 2,
                _ => 0,
            };
            Assert.Equal(rules.OneIn, 1 / Chance([]), 0.5);
        }
    }

    [Fact]
    public void Always_ends_in_the_rounds_it_promises()
    {
        foreach (var rules in new[] { BlindRules.Recommend, BlindRules.Automate })
        {
            var random = new Random(3);
            for (var i = 0; i < 5000; i++)
            {
                var answers = new List<BlindAnswer>();
                while (rules.Of(answers) == Verdict.Open) answers.Add((BlindAnswer)random.Next(3));
                Assert.InRange(answers.Count, 3, rules.Most);
            }
        }
    }

    [Fact]
    public void Each_test_has_its_rules_and_takes_no_more_answers()
    {
        var tests = new BlindTests(File);
        Add(tests, "CCOCCC");
        Add(tests, "CCOCCC", "headphones:x:100");
        Assert.False(tests.For(Of).IsOver);
        Assert.Equal((5, 1), (tests.For(Of).Won, tests.For(Of).Lost));
        Assert.Equal(3, tests.For("headphones:x:100").Done);
        Add(tests, "CCCCCC");
        Assert.True(tests.Passed(Of));
        Assert.Equal(10, tests.For(Of).Done);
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

        Add(tests, "CCCCCCCCC");
        Assert.True(tests.Passed(Of));
        tests.Restart(Of);
        tests = new BlindTests(File);
        Assert.Equal(0, tests.For(Of).Done);
        Assert.False(tests.Has(Of, "a"));
        Assert.True(tests.Passed(Of));
        Add(tests, "CC");
        Assert.True(tests.Passed(Of)); // Until the new one ends.
        Add(tests, "OO");
        Assert.False(new BlindTests(File).Passed(Of));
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
        var answers = string.Join(",", Enumerable.Repeat("\"CantTell\"", 3));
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
    public void A_round_knows_the_letters(bool changeIsA)
    {
        var round = new BlindRound(changeIsA);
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
        // Without a measurement, each band counts as if its whole octave had its gain.
        Assert.Equal(preset.LoudnessWith(filters), preset.LoudnessWith(filters, typical), 0.5);
        Assert.Equal(preset.LoudnessWith(filters, typical), preset.LoudnessWith(filters, [.. typical.Select(_ => 4.0)]), 6); // Only the balance counts.
        Assert.Equal(3, EqPreset.Create(Genre.Rock, [.. typical.Select(_ => 3.0)]).LoudnessWith(null, bassy), 6);
        Assert.True(preset.LoudnessWith(null, bassy) > preset.LoudnessWith(null) + 2);
    }

    [Fact]
    public void Between_two_measurements_each_counts_the_same()
    {
        double[] bassy = [15, 15, 0, 0, 0, 0, 0, 0, 0, 0], louder = [.. bassy.Select(b => b + 20)], typical = new double[10];
        var preset = EqPreset.Create(Genre.Rock, 6, 6, 0, 0, 0, 0, 0, 0, 0, 0);
        double With(double[] song) => preset.LoudnessWith(null, song);
        Assert.Equal(With(MeasuredMusic.Between(bassy, typical)), With(MeasuredMusic.Between(typical, louder)), 6);
        Assert.InRange(With(MeasuredMusic.Between(bassy, typical)), With(typical) + 0.5, With(bassy) - 0.5);
        Assert.Equal(With(bassy), With(MeasuredMusic.Between(bassy, louder)), 6);
    }
}
