using System.Globalization;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;

public sealed class OutputProfilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ae-profiles-").FullName;
    private readonly OutputDevice _speakers = new(Guid.NewGuid(), "Audio", OutputStatus.Registered);
    private readonly OutputDevice _headphones = new(Guid.NewGuid(), "Audio", OutputStatus.Registered);
    private static readonly EqPreset Flat = DefaultPresets.For(Genre.Flat);
    private static readonly SoundProfile Bass = new(1, [3, 3, 1, 0, 0, 0, 0, 0, 0, 0]);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void EveryPreviewSaysWhatItIsComparedWithUntilClose()
    {
        var profiles = new OutputProfiles(_folder);
        profiles.Select(_speakers);
        var played = new List<(EqPreset Play, EqPreset Other)>();
        using var session = profiles.Begin(Flat, 0, (play, other) => { played.Add((play, other)); return true; });
        var pair = new PreferenceSession(4).NextPair();
        Assert.True(session.Audition(pair.A, pair.B));
        Assert.True(session.Audition(pair.B, pair.A));
        Assert.True(session.Compare(Bass, 1, false));
        Assert.True(session.Compare(Bass, 1, true));
        Assert.Equal(4, played.Count);
        Assert.Equal((pair.A, pair.B), played[0]);
        Assert.Equal((pair.B, pair.A), played[1]);
        Assert.Equal(Flat.Gains, played[2].Play.Gains);
        Assert.Equal(Bass.OffsetsDb, played[2].Other.Gains);
        Assert.Equal(Bass.OffsetsDb, played[3].Play.Gains);
        Assert.Equal(Flat.Gains, played[3].Other.Gains);
        session.Dispose();
        Assert.False(session.Audition(pair.A, pair.B));
    }

    [Fact]
    public void RemoveOnlyTheConfirmedEndpointAndNeverDuringCalibration()
    {
        var profiles = new OutputProfiles(_folder);
        foreach (var output in new[] { _speakers, _headphones })
        {
            profiles.Select(output);
            using var session = profiles.Begin(Flat, 0, (_, _) => true);
            Assert.True(session.Save(Bass, 1));
            Assert.False(profiles.Remove(output.EndpointId!.Value));
        }
        Assert.False(profiles.Remove(_speakers.EndpointId!.Value));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
        Assert.True(profiles.Remove(_headphones.EndpointId!.Value));
        Assert.Null(profiles.Intensity);
        Assert.Equal(Flat.Gains, profiles.Compose(Flat, 0).Gains);
        Assert.Single(Directory.GetFiles(_folder));
        profiles.Select(_speakers);
        Assert.True(profiles.Enabled);
    }

    [Fact]
    public void ExistingProfileStartsOnAndBypassSurvivesRestartWithoutLosingIntensity()
    {
        File.WriteAllText(Path.Combine(_folder, $"{_speakers.EndpointId:N}.json"),
            """{"Profile":{"Version":1,"OffsetsDb":[0.1,0.1,0.1,0,0.4,0.7,1.1,0.2,-0.7,-1.6]},"Intensity":1}""");
        var profiles = new OutputProfiles(_folder);
        var rock = DefaultPresets.For(Genre.Rock);
        Assert.False(profiles.SetPlayback(true, 1));
        Assert.True(profiles.Select(_speakers));
        Assert.True(profiles.Enabled);
        Assert.Equal(3.1, profiles.Compose(rock, 0).Gains[6], 6);
        Assert.True(profiles.SetPlayback(false, 0.73));
        profiles = new OutputProfiles(_folder);
        Assert.True(profiles.Select(_speakers));
        Assert.False(profiles.Enabled);
        Assert.Equal(0.73, profiles.Intensity);
        Assert.Equal(rock.Gains.ToArray(), profiles.Compose(rock, 0).Gains.ToArray());
        Assert.Equal(LowVolumeBoost.Apply(rock.Gains, 1), profiles.Compose(rock, 1).Gains);
        Assert.True(profiles.SetPlayback(true, 0.73));
        Assert.Equal(2.803, profiles.Compose(rock, 0).Gains[6], 6);
        Assert.True(profiles.Select(_headphones));
        Assert.False(profiles.Enabled);
        Assert.Null(profiles.Intensity);
        Assert.True(profiles.Select(_speakers));
        Assert.True(profiles.Enabled);
        Assert.Equal(0.73, profiles.Intensity);
    }

    [Fact]
    public void InvalidOrUnwritableChangesKeepTheActiveCorrection()
    {
        var profiles = new OutputProfiles(_folder);
        profiles.Select(_speakers);
        using (var session = profiles.Begin(Flat, 0, (_, _) => true))
        {
            Assert.True(session.Save(Bass, 1));
            Assert.False(profiles.SetPlayback(false, 0));
        }
        Assert.False(profiles.SetPlayback(false, double.NaN));
        Assert.False(profiles.SetPlayback(true, 1.1));
        Assert.False(profiles.SetPlayback(true, -0.1));
        Directory.CreateDirectory(Assert.Single(Directory.GetFiles(_folder)) + ".tmp");
        Assert.False(profiles.SetPlayback(false, 0.5));
        Assert.True(profiles.Enabled);
        Assert.Equal(1, profiles.Intensity);
        Assert.Equal(3, profiles.Compose(Flat, 0).Gains[0]);
    }

    [Fact]
    public void LearnedProfileSurvivesRestartAndAnAbandonedRecalibration()
    {
        var profiles = new OutputProfiles(_folder);
        profiles.Select(_speakers);
        var listener = new PreferenceSession(13);
        var samples = new List<EqPreset>();
        using (var session = profiles.Begin(Flat, 0, (preset, _) => { samples.Add(preset); return true; }))
        {
            while (!listener.IsComplete)
            {
                var pair = listener.NextPair();
                Assert.True(session.Audition(pair.A, pair.B));
                Assert.True(session.Audition(pair.B, pair.A));
                listener.Vote(Simulation.Prefer(pair, p => -Simulation.Distance(p.Gains, Bass.OffsetsDb), 0.05));
            }
            Assert.Equal(2 * listener.CompletedRounds, samples.Count);
            Assert.True(session.Save(listener.Finish(), 0.75));
        }
        var expected = profiles.Compose(Flat, 0);
        Assert.True(expected.Gains[0] > 0);
        profiles = new OutputProfiles(_folder);
        Assert.True(profiles.Select(_speakers));
        using (var session = profiles.Begin(Flat, 1, (preset, other) => preset == Flat && other == Flat))
            Assert.True(session.Audition(Flat, Flat));
        Assert.Equal(expected.Gains.ToArray(), profiles.Compose(Flat, 0).Gains.ToArray());
    }

    [Fact]
    public void SameNameDifferentDevicesRememberIndependentProfilesAcrossRestarts()
    {
        var profiles = new OutputProfiles(_folder);
        foreach (var (device, intensity) in new[] { (_speakers, 0.5), (_headphones, 1.0) })
        {
            Assert.True(profiles.Select(device));
            Assert.Null(profiles.Intensity);
            using var session = profiles.Begin(Flat, 0, (_, _) => true);
            Assert.False(session.Save(Bass, double.NaN));
            Assert.True(session.Save(Bass, intensity));
            Assert.False(session.Save(Bass, 0));
        }
        profiles = new OutputProfiles(_folder);
        Assert.True(profiles.Select(_speakers with { Name = "Renamed" }));
        Assert.Equal(0.5, profiles.Intensity);
        Assert.Equal(LowVolumeBoost.Apply(Bass.Apply(Flat.Gains, 0.5), 0.8), profiles.Compose(Flat, 0.8).Gains);
        Assert.True(profiles.Select(_headphones));
        Assert.Equal(3, profiles.Compose(Flat, 0).Gains[0]);
        profiles.Select(OutputDevice.None);
        Assert.Equal(0, profiles.Compose(Flat, 0).Gains[0]);
    }

    [Theory]
    [InlineData(OutputStatus.NotConfigured)]
    [InlineData(OutputStatus.EffectsDisabled)]
    [InlineData(OutputStatus.Unknown)]
    [InlineData(OutputStatus.NoDevice)]
    public void UnverifiedOutputStopsPreviewAndRejectsQueuedCallbacks(OutputStatus status)
    {
        var profiles = new OutputProfiles(_folder);
        profiles.Select(_speakers);
        using var session = profiles.Begin(Flat, 0, (_, _) => true);
        var closed = false;
        session.OutputChanged += () => closed = true;
        profiles.Select(_speakers with { Status = status });
        Assert.True(closed);
        Assert.False(profiles.CanCalibrate);
        profiles.Select(_headphones);
        Assert.False(session.Audition(Flat, Flat));
        Assert.False(session.Compare(Bass, 1, true));
        Assert.False(session.Save(Bass, 1));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void SameEndpointRetriesAfterLockedProfile()
    {
        var initial = new OutputProfiles(_folder);
        initial.Select(_speakers);
        using (var session = initial.Begin(Flat, 0, (_, _) => true)) Assert.True(session.Save(Bass, .73));
        var profiles = new OutputProfiles(_folder);
        using (File.Open(Assert.Single(Directory.GetFiles(_folder)), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(profiles.Select(_speakers));
            Assert.False(profiles.CanCalibrate);
        }
        Assert.True(profiles.Select(_speakers));
        Assert.Equal(.73, profiles.Intensity);
    }

    [Fact]
    public void FailedDiskWriteAndDiscardLeaveSavedProfileIntact()
    {
        var profiles = new OutputProfiles(_folder);
        profiles.Select(_speakers);
        using (var initial = profiles.Begin(Flat, 0, (_, _) => true)) Assert.True(initial.Save(Bass, 0.5));
        var path = Assert.Single(Directory.GetFiles(_folder));
        Directory.CreateDirectory(path + ".tmp");
        using (var next = profiles.Begin(Flat, 1, (_, _) => false))
        {
            Assert.False(next.Audition(Flat, Flat));
            Assert.False(next.Save(Bass, 1));
        }
        Assert.Equal(0.5, profiles.Intensity);
        Assert.True(profiles.CanCalibrate);
        profiles = new OutputProfiles(_folder);
        Assert.True(profiles.Select(_speakers));
        Assert.Equal(0.5, profiles.Intensity);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"Profile":null,"Intensity":1}""")]
    [InlineData("""{"Profile":{"Version":2,"OffsetsDb":[0,0,0,0,0,0,0,0,0,0]},"Intensity":1}""")]
    [InlineData("""{"Profile":{"Version":1,"OffsetsDb":[0,0,0,0,0,0,0,0,0,0]},"Intensity":2}""")]
    public void BadDataFallsBackWithoutOverwritingFile(string json)
    {
        var profiles = new OutputProfiles(_folder);
        var path = Path.Combine(_folder, $"{_speakers.EndpointId:N}.json");
        File.WriteAllText(path, json);
        Assert.False(profiles.Select(_speakers));
        Assert.Null(profiles.Intensity);
        Assert.False(profiles.CanCalibrate);
        Assert.Throws<InvalidOperationException>(() => profiles.Begin(Flat, 0, (_, _) => true));
        Assert.Equal(json, File.ReadAllText(path));

        Assert.False(profiles.StartOver(Guid.NewGuid()));
        Assert.True(profiles.StartOver(_speakers.EndpointId!.Value));
        Assert.Equal(json, File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "*.unreadable-*"))));
        Assert.True(profiles.Learning.Readable);
        using (var session = profiles.Begin(Flat, 0, (_, _) => true)) Assert.True(session.Save(Bass, 0.5));
        profiles = new OutputProfiles(_folder);
        Assert.True(profiles.Select(_speakers));
        Assert.Equal(0.5, profiles.Intensity);
    }

    [Fact]
    public void StartOverUsesAProfileThatCanBeReadAgain()
    {
        var profiles = new OutputProfiles(_folder);
        profiles.Select(_speakers);
        using (var session = profiles.Begin(Flat, 0, (_, _) => true)) Assert.True(session.Save(Bass, 0.5));
        var path = Assert.Single(Directory.GetFiles(_folder));
        var json = File.ReadAllText(path);
        File.WriteAllText(path, "{");
        profiles = new OutputProfiles(_folder);
        Assert.False(profiles.Select(_speakers));
        File.WriteAllText(path, json);
        Assert.True(profiles.StartOver(_speakers.EndpointId!.Value));
        Assert.Equal(0.5, profiles.Intensity);
        Assert.Empty(Directory.GetFiles(_folder, "*.unreadable-*"));
        Assert.False(profiles.StartOver(_speakers.EndpointId!.Value));
    }

    [Fact]
    public void DamagedPreferencesDoNotBlockTheCalibration()
    {
        var learned = Directory.CreateTempSubdirectory("ae-learned-").FullName;
        try
        {
            var file = Path.Combine(learned, $"{_speakers.EndpointId:N}.json");
            var profiles = new OutputProfiles(_folder, learned);
            profiles.Select(_speakers);
            using (var session = profiles.Begin(Flat, 0, (_, _) => true)) Assert.True(session.Save(Bass, 0.5));
            File.WriteAllText(file, "{");
            profiles = new OutputProfiles(_folder, learned);
            Assert.True(profiles.Select(_speakers));
            Assert.False(profiles.Learning.Readable);
            Assert.True(profiles.SetPlayback(false, 0.5));
            Assert.True(profiles.SetPlayback(true, 0.2));
            using (var session = profiles.Begin(Flat, 0, (_, _) => true)) Assert.True(session.Save(Bass, 1));
            Assert.True(profiles.Remove(_speakers.EndpointId!.Value));
            Assert.Equal("{", File.ReadAllText(file));
        }
        finally
        {
            Directory.Delete(learned, true);
        }
    }

    [Fact]
    public void ComparisonsMatchAtRenderedPrecisionWithoutRaisingThePreamp()
    {
        var profiles = new OutputProfiles(_folder);
        profiles.Select(_speakers);
        double level = 0, largestCut = 0;
        bool Preview(EqPreset preset, EqPreset other)
        {
            var cut = preset.MatchCut(other);
            Assert.True(cut >= 0);
            largestCut = Math.Max(cut, largestCut);
            var lines = ApoConfig.RenderPreset(preset, extraCutDb: cut).Split('\n');
            var inv = CultureInfo.InvariantCulture;
            var preamp = double.Parse(lines[1].Split(' ')[1], inv);
            var bands = lines[2]["GraphicEQ: ".Length..].Split(';').Select(b => double.Parse(b.Trim().Split(' ')[1], inv));
            var rendered = EqPreset.Create(Genre.Flat, bands.ToArray());
            Assert.True(preamp <= 0 && preamp + rendered.Headroom <= -0.9 + 1e-9);
            level = rendered.LoudnessChange + preamp;
            return true;
        }
        foreach (var preset in DefaultPresets.All)
        foreach (var boost in new[] { 0, 0.5, 1 })
        foreach (var intensity in new[] { 0, 0.33, 0.75, 1 })
        {
            using var session = profiles.Begin(preset, boost, Preview);
            Assert.True(session.Audition(Flat, Flat));
            Assert.Equal(-5, level, 6);
            Assert.True(session.Compare(Bass, intensity, false));
            var before = level;
            Assert.True(session.Compare(Bass, intensity, true));
            Assert.InRange(Math.Abs(level - before), 0, 0.2);
        }
        Assert.True(largestCut > 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => ApoConfig.RenderPreset(Flat, extraCutDb: -1));
    }
}
