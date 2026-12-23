using System.Globalization;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;
using Xunit.Abstractions;

namespace ContinuousLearning;

/// <summary>The examples in docs/sound-dna-learning.md, in dB at 31 Hz unless stated otherwise.</summary>
public class WorkedExampleTests(ITestOutputHelper output)
{
    private static readonly SoundProfile Flat = new(1, new double[10]);

    private static Saved Edit(Genre? genre, double bass, double top = 0) =>
        ReferenceEstimator.Measure(genre, [bass, bass, 0, 0, 0, 0, 0, 0, 0, top])!;

    private static double Reference(Genre genre, params Saved[] history) =>
        ReferenceEstimator.Estimate(Flat, genre, history).OffsetsDb[0];

    private static double Candidate(Genre genre, params Saved[] history) =>
        ContinuousEstimator.Estimate(Flat, genre, history.Select(s => new SavedEdit(s.Source, s.Delta)).ToArray()).OffsetsDb[0];

    private void Check(string step, double reference, double candidate, Genre genre, params Saved[] history)
    {
        double r = Reference(genre, history), c = Candidate(genre, history);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{step}, {genre}: reference {r:+0.00;-0.00;0}, candidate {c:+0.00;-0.00;0}"));
        Assert.Equal(reference, r, 9);
        Assert.Equal(candidate, c, 9);
    }

    [Fact]
    public void Rock()
    {
        // Bass raised by 3 dB each time, which counts as 2. The middle save also touches 16 kHz.
        Saved[] rock = [Edit(Genre.Rock, 3), Edit(Genre.Rock, 3, 1), Edit(Genre.Rock, 3)];
        Check("Three Rock saves", 0.5, 0.5, Genre.Rock, rock);
        Check("Three Rock saves", 0.5, 0, Genre.Jazz, rock);
        Saved[] andJazz = [.. rock, Edit(Genre.Jazz, 2)];
        Check("Plus one Jazz save", 0.5, 0.5, Genre.Rock, andJazz);
        Check("Plus one Jazz save", 2 / 3.0, 2 / 3.0, Genre.Pop, andJazz);
        Saved[] against = [.. rock, Edit(Genre.Jazz, -2)];
        Check("Plus one opposite Jazz save", 0, 0, Genre.Pop, against);
    }

    [Fact]
    public void WhatBreaksTheCandidate()
    {
        // The same edit every time, meant every time.
        Check("Eight identical Rock saves", 1, 0, Genre.Rock, Enumerable.Repeat(Edit(Genre.Rock, 2), 8).ToArray());
        // Custom presets only, from someone who wants more bass everywhere.
        Check("Eight custom presets", 1, 0, Genre.Rock, [.. Enumerable.Range(0, 8).Select(i => Edit(null, 2, i % 2))]);
        // One slip in another genre is enough to confirm a taste that was only for Rock.
        Check("Rock taste and one slip", 1, 1, Genre.Classical, [.. Enumerable.Range(0, 6).Select(i => Edit(Genre.Rock, 2, i % 2)), Edit(Genre.Pop, 2)]);
        // Two genres that happen to agree.
        Check("Rock and Metal only", 1, 1, Genre.Classical, [.. Enumerable.Range(0, 6).Select(i => Edit(i % 2 == 0 ? Genre.Rock : Genre.Metal, 2))]);
    }

    /// <summary>Same saves, two listeners. Neither rule can be right for both, and what one gains the other loses.</summary>
    [Fact]
    public void IdenticalHistoriesWithDifferentIntent()
    {
        Saved[] history = [.. Enumerable.Range(0, 6).Select(i => Edit(Genre.Rock, 2, i % 2))];
        double Error(Func<Genre, Saved[], double> rule, Func<Genre, double> wanted) =>
            GenreInfo.All.Average(genre => Math.Abs(rule(genre, history) - wanted(genre)));
        double everywhereR = Error(Reference, _ => 2), everywhereC = Error(Candidate, _ => 2);
        double rockR = Error(Reference, g => g == Genre.Rock ? 2 : 0), rockC = Error(Candidate, g => g == Genre.Rock ? 2 : 0);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Average error over 11 genres. Wants it everywhere: reference {everywhereR:0.00}, candidate {everywhereC:0.00}. Only in Rock: {rockR:0.00}, {rockC:0.00}"));
        Assert.True(everywhereR < everywhereC && rockC < rockR);
        Assert.Equal(everywhereC - everywhereR, rockR - rockC, 9);
    }

    [Fact]
    public void SteepCalibration()
    {
        var calibration = new SoundProfile(1, [2, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Saved[] history = [Edit(Genre.Rock, 2), Edit(Genre.Jazz, 2), Edit(Genre.Pop, 2)];
        Assert.Equal([2, .5], ReferenceEstimator.Estimate(calibration, Genre.Rock, history).OffsetsDb.Take(2));
        Assert.Equal([2.5, .5], ContinuousEstimator.Estimate(calibration, Genre.Rock,
            history.Select(s => new SavedEdit(s.Source, s.Delta)).ToArray()).OffsetsDb.Take(2));
    }

    [Fact]
    public void TheSameSeedGivesTheSameScores()
    {
        var family = Listeners.Development[3];
        double[] Run() => [.. Evaluation.Run(ReferenceEstimator.Estimate, Evaluation.Make(family, 3, 5)).Select(s => s.WantedError.Sum)];
        Assert.Equal(Run(), Run());
    }
}
