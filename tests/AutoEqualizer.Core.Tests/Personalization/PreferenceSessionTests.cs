using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;
using Xunit.Abstractions;

public class PreferenceSessionTests(ITestOutputHelper output)
{
    private static PreferenceVote ByIndex(int round) => (PreferenceVote)(round * 7 % 3);

    [Fact]
    public void StrongConsistentAnswersCanFinishEarlyWithoutTies()
    {
        double[] target = [3, 2.5, 2, 1, 0, 0, 0, -0.5, -1.5, -2];
        var session = new PreferenceSession(42);
        int ceiling = session.MaximumRounds;
        while (!session.IsComplete)
        {
            var pair = session.NextPair();
            var vote = Simulation.Prefer(pair, p => -Simulation.Distance(p.Gains, target));
            Assert.NotEqual(PreferenceVote.NoDifference, vote);
            session.Vote(vote);
            Assert.InRange(session.MaximumRounds, session.CompletedRounds, ceiling);
            ceiling = session.MaximumRounds;
        }
        Assert.InRange(session.CompletedRounds, 9, 11);
        Assert.Equal(session.CompletedRounds, ceiling);
        Assert.False(session.Finish().IsNeutral);
        Assert.Throws<InvalidOperationException>(() => session.NextPair());
    }

    [Fact]
    public void ClearChoiceAfterInitialTieResumesRefinement()
    {
        var session = new PreferenceSession(43);
        foreach (double contrast in new[] { 12, 12, 8, 5 })
            for (int tone = 0; tone < 3; tone++)
            {
                session.NextPair();
                Assert.Equal(contrast, session.ContrastDb);
                session.Vote(session.CompletedRounds < 3 ? PreferenceVote.NoDifference : PreferenceVote.B);
            }
    }

    [Fact]
    public void TiesReboundOnlyTheirOwnTone()
    {
        var session = new PreferenceSession(43);
        double[][] expected = [[12, 12], [12, 8, 10, 9], [12, 8, 5, 3]];
        int[] visits = new int[3];
        while (!session.IsComplete)
        {
            var pair = session.NextPair();
            var delta = pair.A.Gains.Zip(pair.B.Gains, (a, b) => Math.Abs(a - b)).ToArray();
            int tone = delta[2] > 1 ? 0 : delta[6] > 1 ? 1 : 2;
            int block = visits[tone]++;
            Assert.Equal(expected[tone][block], session.ContrastDb);
            Assert.InRange(Math.Abs(delta.Max() - session.ContrastDb), 0, 0.11);
            Assert.Same(pair, session.NextPair());
            bool tie = tone == 0 || (tone == 1 && block == 1);
            session.Vote(tie ? PreferenceVote.NoDifference : PreferenceVote.B);
        }
        Assert.Equal(new[] { 2, 4, 4 }, visits);
        Assert.Equal(0, session.ContrastDb);
    }

    [Fact]
    public void StartsWithBroadContrastsAndRefinesEachTone()
    {
        var session = new PreferenceSession(37);
        foreach (double span in new[] { 12, 8, 5, 3 })
        {
            var bands = new List<int>();
            for (int i = 0; i < 3; i++)
            {
                var pair = session.NextPair();
                var delta = pair.A.Gains.Zip(pair.B.Gains, (a, b) => Math.Abs(a - b)).ToArray();
                var peak = new[] { 2, 6, 8 }.MaxBy(b => delta[b]);
                Assert.InRange(delta[peak], span - 0.11, span + 0.11);
                Assert.NotEmpty(session.ListeningTip);
                bands.Add(peak);
                session.Vote(PreferenceVote.A);
            }
            Assert.Equal(new[] { 2, 6, 8 }, bands.Order());
        }
        Assert.True(session.IsComplete);
        Assert.Empty(session.ListeningTip);
    }

    [Fact]
    public void TakesEightToTwelveRounds()
    {
        Assert.InRange(PreferenceSession.TotalRounds, 8, 12);
        var session = new PreferenceSession(1);
        for (var round = 0; round < PreferenceSession.TotalRounds; round++)
        {
            Assert.Equal(round, session.CompletedRounds);
            Assert.False(session.IsComplete);
            session.NextPair();
            Assert.Equal(round, session.CompletedRounds);
            session.Vote(PreferenceVote.A);
        }
        Assert.Equal(PreferenceSession.TotalRounds, session.CompletedRounds);
        Assert.True(session.IsComplete);
    }

    [Fact]
    public void RepeatsThePairUntilItIsVoted()
    {
        var session = new PreferenceSession(5);
        var pair = session.NextPair();
        Assert.Same(pair, session.NextPair());
        session.Vote(PreferenceVote.B);
        Assert.NotEqual(pair.A.Gains, session.NextPair().A.Gains);
    }

    [Fact]
    public void PairsAreFlatPresetsThatCannotBeChanged()
    {
        var pair = new PreferenceSession(5).NextPair();
        Assert.Equal(Genre.Flat, pair.A.Genre);
        Assert.Equal(Genre.Flat, pair.B.Genre);
        Assert.Throws<NotSupportedException>(() => ((IList<double>)pair.A.Gains)[0] = 1);
        Assert.Throws<NotSupportedException>(() => ((IList<double>)pair.B.Gains)[0] = 1);
    }

    [Fact]
    public void RejectsAVoteWithoutAPair()
    {
        var session = new PreferenceSession(1);
        Assert.Throws<InvalidOperationException>(() => session.Vote(PreferenceVote.A));
        session.NextPair();
        session.Vote(PreferenceVote.A);
        Assert.Throws<InvalidOperationException>(() => session.Vote(PreferenceVote.A)); // The same vote twice.
        Assert.Equal(1, session.CompletedRounds);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void RejectsUnknownVotesAndKeepsThePair(int vote)
    {
        var session = new PreferenceSession(1);
        var pair = session.NextPair();
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Vote((PreferenceVote)vote));
        Assert.Equal(0, session.CompletedRounds);
        Assert.Same(pair, session.NextPair());
        session.Vote(PreferenceVote.A);
        Assert.Equal(1, session.CompletedRounds);
    }

    [Fact]
    public void FinishesOnlyAfterTheLastRound()
    {
        var session = new PreferenceSession(1);
        for (var round = 0; round < PreferenceSession.TotalRounds; round++)
        {
            Assert.Throws<InvalidOperationException>(() => session.Finish());
            session.NextPair();
            Assert.Throws<InvalidOperationException>(() => session.Finish());
            session.Vote(PreferenceVote.A);
        }
        Assert.Throws<InvalidOperationException>(() => session.NextPair());
        Assert.Throws<InvalidOperationException>(() => session.Vote(PreferenceVote.A));
        Assert.Equal(session.Finish().OffsetsDb, session.Finish().OffsetsDb);
    }

    [Fact]
    public void TheSameSeedAndVotesGiveTheSameSession()
    {
        var (pairs, profile) = Simulation.Run(42, (_, round) => ByIndex(round));
        var (again, sameProfile) = Simulation.Run(42, (_, round) => ByIndex(round));
        Assert.Equal(pairs.SelectMany(p => p.A.Gains.Concat(p.B.Gains)), again.SelectMany(p => p.A.Gains.Concat(p.B.Gains)));
        Assert.Equal(profile.OffsetsDb, sameProfile.OffsetsDb);
    }

    [Fact]
    public void TheSeedChangesTheOrder()
    {
        var firstPairs = Enumerable.Range(0, 20).Select(seed => string.Join(' ', new PreferenceSession(seed).NextPair().A.Gains));
        Assert.True(firstPairs.Distinct().Count() > 3); // Both the question and which side is A vary.
    }

    [Fact]
    public void SessionsDoNotAffectEachOther()
    {
        var alone = Simulation.Run(7, (_, round) => ByIndex(round)).Profile;
        var session = new PreferenceSession(7);
        var other = new PreferenceSession(7);
        for (var round = 0; !session.IsComplete; round++)
        {
            session.NextPair();
            other.NextPair();
            other.Vote(PreferenceVote.B);
            session.Vote(ByIndex(round));
        }
        Assert.Equal(alone.OffsetsDb, session.Finish().OffsetsDb);
    }

    [Fact]
    public void DroppingASessionLeavesEarlierProfilesAlone()
    {
        var profile = Simulation.Run(3, (_, _) => PreferenceVote.A).Profile;
        var before = profile.OffsetsDb.ToArray();
        var cancelled = new PreferenceSession(3);
        cancelled.NextPair();
        cancelled.Vote(PreferenceVote.B);
        Simulation.Run(4, (_, _) => PreferenceVote.B);
        Assert.Equal(before, profile.OffsetsDb);
    }

    [Fact]
    public void OnlyTiesGiveExactlyZero()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var profile = Simulation.Run(seed, (_, _) => PreferenceVote.NoDifference).Profile;
            Assert.True(profile.IsNeutral);
            // Bit by bit, so -0 (shown as "-0.0") doesn't pass either.
            Assert.All(profile.OffsetsDb, o => Assert.Equal(0L, BitConverter.DoubleToInt64Bits(o)));
        }
    }

    [Fact]
    public void TheNextPairFollowsTheVotes()
    {
        // The same question comes back in a later block, moved towards what was chosen.
        var likesBass = Simulation.Run(9, (pair, _) => Simulation.Prefer(pair, p => p.Gains[0])).Pairs;
        var dislikesBass = Simulation.Run(9, (pair, _) => Simulation.Prefer(pair, p => -p.Gains[0])).Pairs;
        Assert.Equal(likesBass[0].A.Gains, dislikesBass[0].A.Gains);
        static double LastBassCenter(List<PreferencePair> pairs)
        {
            var last = pairs.Last(p => p.A.Gains[0] != p.B.Gains[0]);
            return (last.A.Gains[0] + last.B.Gains[0]) / 2;
        }
        Assert.True(LastBassCenter(likesBass) > 0);
        Assert.True(LastBassCenter(dislikesBass) < 0);
    }

    /// <summary>What Equalizer APO reads: gains and pre-amp rounded to tenths by <see cref="ApoConfig.RenderPreset"/>.</summary>
    private static double RenderedLoudness(EqPreset preset)
    {
        var lines = ApoConfig.RenderPreset(preset).Split('\n');
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var preamp = double.Parse(lines[1].Split(' ')[1], inv);
        var gains = lines[2]["GraphicEQ: ".Length..].Split(';').Select(b => double.Parse(b.Trim().Split(' ')[1], inv));
        return EqPreset.Create(Genre.Flat, gains.ToArray()).LoudnessChange + preamp;
    }

    [Fact]
    public void EveryPairIsGentleSmoothAndEquallyLoud()
    {
        double worst = 0, worstRendered = 0;
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            Func<PreferencePair, int, PreferenceVote>[] voters =
            [
                (_, _) => PreferenceVote.A,
                (_, _) => PreferenceVote.NoDifference,
                (_, _) => (PreferenceVote)random.Next(3),
                (pair, _) => Simulation.Prefer(pair, p => p.Gains[0] - p.Gains[9]),
                (pair, _) => Simulation.Prefer(pair, p => p.Gains.Sum()),
                (pair, _) => Simulation.Prefer(pair, p => -p.Gains.Sum()),
                (pair, _) => Simulation.Prefer(pair, p => p.Gains[6] - p.Gains[9] - p.Gains[0]),
            ];
            foreach (var voter in voters)
            {
                var (pairs, profile) = Simulation.Run(seed, voter);
                foreach (var pair in pairs)
                {
                    Assert.True(pair.A.Gains.Zip(pair.B.Gains, (a, b) => Math.Abs(a - b)).Max() >= 1.9, "A and B are too alike");
                    foreach (var option in new[] { pair.A, pair.B })
                    {
                        Assert.All(option.Gains, g => Assert.InRange(g, -6, 6));
                        AssertSmooth(option.Gains, 4);
                        Assert.True(option.Preamp + option.Headroom <= (option.Headroom > 0 ? -EqPreset.SafetyMargin : 0) + 1e-9);
                    }
                    worst = Math.Max(worst, Math.Abs(pair.A.LoudnessChange + pair.A.Preamp - pair.B.LoudnessChange - pair.B.Preamp));
                    worstRendered = Math.Max(worstRendered, Math.Abs(RenderedLoudness(pair.A) - RenderedLoudness(pair.B)));
                }
                Assert.All(profile.OffsetsDb, o => Assert.InRange(o, -3, 3));
                AssertSmooth(profile.OffsetsDb);
            }
        }
        Assert.True(worst <= 0.2, $"exact: {worst}");
        Assert.True(worstRendered <= 0.2, $"rendered: {worstRendered}");
        output.WriteLine($"Worst loudness difference in a pair: {worst:0.0000} dB exact, {worstRendered:0.0000} dB as rendered");
    }

    private static void AssertSmooth(IReadOnlyList<double> gains, double limit = 2)
    {
        for (var i = 1; i < gains.Count; i++) Assert.InRange(Math.Abs(gains[i] - gains[i - 1]), 0, limit + 1e-9);
    }
}
