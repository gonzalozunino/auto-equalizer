using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;
using Xunit.Abstractions;

/// <summary>The way the app will use a profile: profile, then low-volume boost, then one new preset with its own pre-amp.</summary>
public class CompositionTests(ITestOutputHelper output)
{
    private static readonly SoundProfile[] Profiles = new double[][]
    {
        new double[10],
        [3, 3, 3, 3, 3, 3, 3, 3, 3, 3],
        [-3, -3, -3, -3, -3, -3, -3, -3, -3, -3],
        [3, 3, 2, 1, 0, 0, 0, -1, -2, -3],
        [-3, -3, -2, -1, 0, 0, 0, 1, 2, 3],
        [3, 1, -1, -3, -1, 1, 3, 1, -1, -3],
    }.Select(offsets => new SoundProfile(SoundProfile.CurrentVersion, offsets))
        .Concat(Enumerable.Range(0, 10).Select(seed => Simulation.Run(seed, (pair, _) => Simulation.Prefer(pair, p => p.Gains[0])).Profile))
        .ToArray();

    private static readonly double[][] Extremes =
    [
        Enumerable.Repeat(12.0, 10).ToArray(),
        Enumerable.Repeat(-12.0, 10).ToArray(),
        [12, -12, 12, -12, 12, -12, 12, -12, 12, -12],
        [12, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        [0, 0, 0, 0, 0, 0, 0, 0, 0, 12],
        [0, 0, 0, 0, 0, -12, 0, 0, 0, 0],
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(0.4)]
    [InlineData(1)]
    public void EveryPresetKeepsTheLimitsAndTheMargin(double boost)
    {
        double quietest = 0;
        var shipped = DefaultPresets.All.Select(p => p.Gains).ToList();
        foreach (var gains in shipped.Concat(Extremes))
            foreach (var profile in Profiles)
                foreach (var intensity in new[] { 0, 0.5, 1 })
                {
                    var before = gains.ToArray();
                    var preset = EqPreset.Create(Genre.Flat, LowVolumeBoost.Apply(profile.Apply(gains, intensity), boost));
                    Assert.Equal(before, gains);
                    Assert.All(preset.Gains, g => Assert.InRange(g, EqPreset.MinGain, EqPreset.MaxGain));
                    Assert.True(double.IsFinite(preset.Preamp));
                    Assert.True(preset.Preamp + preset.Headroom <= (preset.Headroom > 0 ? -EqPreset.SafetyMargin : 0) + 1e-9);
                    var loudness = preset.LoudnessChange + preset.Preamp;
                    Assert.True(loudness <= EqPreset.TargetLoudness + 1e-9); // Never louder than the other presets.
                    if (shipped.Contains(gains)) quietest = Math.Min(quietest, loudness - EqPreset.TargetLoudness);
                }
        output.WriteLine($"Boost {boost}: shipped presets play at most {-quietest:0.00} dB below the common loudness");
    }

    [Fact]
    public void StrongLearnedProfilesCanCostSomeVolume()
    {
        // Listeners who always want more, or always less, of the bass, the presence and the treble.
        double[] wants = [-1, 0, 1];
        double strongest = 0, quietest = 0, dropped = 0;
        var cases = 0;
        var worst = "";
        foreach (var bass in wants)
            foreach (var presence in wants)
                foreach (var treble in wants)
                {
                    var profile = Simulation.Run(1, (pair, _) => Simulation.Prefer(pair, p => bass * p.Gains[0] + presence * p.Gains[6] + treble * p.Gains[9])).Profile;
                    strongest = Math.Max(strongest, profile.OffsetsDb.Max(Math.Abs));
                    foreach (var shipped in DefaultPresets.All)
                    {
                        var preset = EqPreset.Create(shipped.Genre, profile.Apply(shipped.Gains, 1));
                        var drop = EqPreset.TargetLoudness - preset.LoudnessChange - preset.Preamp;
                        if (drop > quietest) (quietest, worst) = (drop, $"{shipped.Genre}, {string.Join(' ', profile.OffsetsDb)}");
                        cases++;
                        if (drop > 0.2) dropped++;
                    }
                }
        output.WriteLine($"Strongest learned offset {strongest:0.0} dB; at most {quietest:0.00} dB quieter ({worst}); {dropped} of {cases} combinations over 0.2 dB");
        // A known limit, not a goal: the pre-amp makes room for the biggest boost first. See docs/personalization.md.
        Assert.True(quietest < 2.5, $"{quietest}");
    }

    [Fact]
    public void WithoutAProfileTheSoundIsWhatItWas()
    {
        var profile = Profiles[3];
        foreach (var preset in DefaultPresets.All)
            foreach (var boost in new[] { 0, 0.4, 1 })
                Assert.Equal(LowVolumeBoost.Apply(preset.Gains, boost), LowVolumeBoost.Apply(profile.Apply(preset.Gains, 0), boost));
    }
}
