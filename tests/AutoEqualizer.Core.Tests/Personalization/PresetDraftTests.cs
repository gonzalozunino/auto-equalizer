using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Learning;
using Xunit;

/// <summary>Presets are shared by every output, what an output learned isn't.</summary>
public sealed class PresetDraftTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ae-draft-").FullName;
    private readonly OutputDevice _speaker = new(Guid.NewGuid(), "Speaker", OutputStatus.Registered);
    private readonly OutputDevice _headphones = new(Guid.NewGuid(), "Headphones", OutputStatus.Registered);
    private readonly OutputProfiles _profiles;
    private readonly GenrePresets _presets = new();
    private static IReadOnlyList<double> Jazz => DefaultPresets.For(Genre.Jazz).Gains;

    public PresetDraftTests()
    {
        _profiles = new OutputProfiles(_folder);
        _profiles.Select(_speaker);
        using (var session = _profiles.Begin(DefaultPresets.For(Genre.Flat), 0, (_, _) => true))
            Assert.True(session.Save(new SoundProfile(1, new double[10]), 1));
        _profiles.Learning.SetEnabled(true);
        for (var i = 0; i < 3; i++)
            Assert.True(_profiles.BeginEdit(Genre.Rock, new double[10])!([2, 2, 0, 0, 0, 0, 0, 0, 0, 0]));
        _profiles.Learning.Answer(LearningScope.AllGenres);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private double[] Play(Genre genre) =>
        _profiles.Compose(new EqPreset(genre, _presets.GainsFor(genre)), 0, learned: true).Gains.ToArray();

    private static void Same(IEnumerable<double> expected, IEnumerable<double> actual) =>
        Assert.All(expected.Zip(actual), p => Assert.Equal(p.First, p.Second, 0.051));

    private void EditTreble()
    {
        var draft = _profiles.Draft(Genre.Jazz, _presets.GainsFor(Genre.Jazz));
        var edited = draft.Start.ToArray();
        edited[9] += 2;
        _presets.Set(Genre.Jazz, draft.ToSave(edited));
        Same(edited, Play(Genre.Jazz));
    }

    [Fact]
    public void AnEditKeepsTheLearnedSoundOnlyWhereItWasLearned()
    {
        var before = Play(Genre.Jazz);
        Assert.True(before[0] > Jazz[0]);
        EditTreble();

        Assert.Equal(Jazz.Take(9), _presets.GainsFor(Genre.Jazz).Take(9));
        Assert.Equal(before[0], Play(Genre.Jazz)[0]);
        _profiles.Select(_headphones);
        Assert.Equal(Jazz[0], Play(Genre.Jazz)[0]);
        _profiles.Select(_speaker);
        _profiles.SetPlayback(false, 1);
        Assert.Equal(Jazz[0], Play(Genre.Jazz)[0]);
        _profiles.SetPlayback(true, 1);
        _profiles.Learning.ForgetAll();
        Assert.Equal(Jazz[0], Play(Genre.Jazz)[0]);
    }

    [Fact]
    public void AnEditedBandDoesNotGetTheLearnedChangeAgain()
    {
        var draft = _profiles.Draft(Genre.Jazz, Jazz);
        var edited = draft.Start.ToArray();
        edited[0] += 1;
        _presets.Set(Genre.Jazz, draft.ToSave(edited));
        Same(edited, Play(Genre.Jazz));

        var again = _profiles.Draft(Genre.Jazz, _presets.GainsFor(Genre.Jazz));
        Same(edited, again.Start);
        Assert.Equal(_presets.GainsFor(Genre.Jazz), again.ToSave(again.Start));
    }

    [Fact]
    public void SavingWithoutChangesOrAfterResetLeavesTheShippedPreset()
    {
        var draft = _profiles.Draft(Genre.Jazz, Jazz);
        _presets.Set(Genre.Jazz, draft.ToSave(draft.Start));
        Assert.False(_presets.IsEdited(Genre.Jazz));

        EditTreble();
        Assert.True(_presets.IsEdited(Genre.Jazz));
        draft = _profiles.Draft(Genre.Jazz, _presets.GainsFor(Genre.Jazz));
        _presets.Set(Genre.Jazz, draft.ToSave(draft.Original));
        Assert.False(_presets.IsEdited(Genre.Jazz));
    }

    [Fact]
    public void ANewPresetSoundsLikeItsDraftAndStaysNeutralElsewhere()
    {
        var draft = _profiles.Draft(Genre.Jazz, Jazz);
        var edited = draft.Start.ToArray();
        edited[9] += 2;
        var preset = new CustomPreset("Mine", draft.ToSave(edited), draft.SourceToSave(edited)?.ToString());
        Assert.Equal(Genre.Jazz, preset.Source);
        Same(edited, _profiles.Compose(new EqPreset(preset.Source!.Value, preset.Gains), 0, learned: true).Gains);
        _profiles.Select(_headphones);
        Assert.Equal(Jazz[0], _profiles.Compose(new EqPreset(Genre.Jazz, preset.Gains), 0, learned: true).Gains[0]);
    }

    [Fact]
    public void APresetWithNothingLearnedInItNeedsNoSource()
    {
        _profiles.Select(_headphones);
        var draft = _profiles.Draft(Genre.Jazz, Jazz);
        Assert.Null(draft.SourceToSave(draft.Start));
        var own = _profiles.Draft(null, [1, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        double[] edited = [2, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal(edited, own.ToSave(edited));
        Assert.Null(own.SourceToSave(edited));
    }
}
