using AutoEqualizer.Core.Personalization.Learning;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using Xunit;

public sealed class ContinuousLearningTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ae-learning-").FullName;
    private readonly OutputDevice _device = new(Guid.NewGuid(), "Test", OutputStatus.Registered);
    private readonly OutputProfiles _profiles;
    private readonly EqPreset _rock = DefaultPresets.For(Genre.Rock);
    private Guid Id => _device.EndpointId!.Value;
    private string FileName => Path.Combine(_folder, $"{Id:N}.json");

    public ContinuousLearningTests()
    {
        _profiles = new OutputProfiles(_folder);
        _profiles.Select(_device);
        Calibrate();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(.4)]
    public void EditorCarriesLearnedDeltaOnce(double intensity)
    {
        _profiles.Learning.SetEnabled(true);
        Edit(); Edit(); Edit();
        _profiles.Learning.Answer(LearningScope.AllGenres);
        _profiles.SetPlayback(true, intensity);
        var jazz = DefaultPresets.For(Genre.Jazz);
        var draft = _profiles.Draft(Genre.Jazz, jazz.Gains).Start.ToArray();
        var before = _profiles.Compose(jazz, 0, true);
        Assert.True(draft[0] > jazz.Gains[0]);
        draft[0]++;
        Assert.Equal(1, _profiles.Compose(EqPreset.Create(Genre.Jazz, draft), 0).Gains[0] - before.Gains[0], 6);
    }

    [Fact]
    public void PositiveIntensityChangeKeepsPendingEdit()
    {
        _profiles.Learning.SetEnabled(true);
        var save = _profiles.BeginEdit(Genre.Rock, new double[10])!;
        _profiles.SetPlayback(true, .4);
        Assert.True(save([2,2,0,0,0,0,0,0,0,0]));
        Assert.Equal(1, _profiles.SavedChanges);
    }

    private void Calibrate()
    {
        using var session = _profiles.Begin(_rock, 0, (_, _) => true);
        Assert.True(session.Save(new SoundProfile(1, new double[10]), 1));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private void Edit(double amount = 2, Genre? source = Genre.Rock)
    {
        var save = _profiles.BeginEdit(source, new double[10]);
        Assert.NotNull(save);
        Assert.True(save([amount, amount, 0, 0, 0, 0, 0, 0, 0, 0]));
    }

    private double Shift(EqPreset preset) =>
        _profiles.Compose(preset, 0, learned: true).Gains[0] - preset.Gains[0];

    [Fact]
    public void LegacyHistorySurvivesRecalibrationBeforeFirstLearningWrite()
    {
        var edit = new { Source = Genre.Rock, Delta = new double[] { 2,2,0,0,0,0,0,0,0,0 } };
        File.WriteAllText(FileName, System.Text.Json.JsonSerializer.Serialize(new
        {
            Profile = new SoundProfile(1, new double[10]), Intensity = 1, Learning = true,
            History = Enumerable.Repeat(edit, 3)
        }));
        _profiles.Select(OutputDevice.None);
        _profiles.Select(_device);
        Assert.Equal(.5, Shift(_rock));
        Assert.Equal(0, Shift(DefaultPresets.For(Genre.Jazz)));
        Calibrate();
        var reopened = new OutputProfiles(_folder);
        reopened.Select(_device);
        Assert.True(reopened.Learning.Enabled);
        Assert.Equal(3, reopened.SavedChanges);
        Assert.Equal(_rock.Gains[0] + .5, reopened.Compose(_rock, 0, true).Gains[0]);
    }

    [Fact]
    public void CardScopeUndoAndBypassAffectFactoryPresetsOnly()
    {
        _profiles.Learning.SetEnabled(true);
        Edit(); Edit(); Edit();
        var jazz = DefaultPresets.For(Genre.Jazz);
        Assert.NotNull(_profiles.Learning.Suggestion);
        Assert.Equal(0, Shift(jazz));
        _profiles.Learning.Answer(LearningScope.AllGenres);
        Assert.Equal(.5, Shift(jazz));
        Assert.Equal(.5, Shift(_rock));
        Assert.Equal(jazz.Gains, _profiles.Compose(jazz, 0, false).Gains);
        _profiles.Learning.Undo();
        Assert.Equal(0, Shift(jazz));
        Assert.NotNull(_profiles.Learning.Suggestion);
        _profiles.SetPlayback(false, 1);
        Assert.Null(_profiles.Learning.Suggestion);
        Assert.Null(_profiles.BeginEdit(Genre.Rock, _rock.Gains));
        _profiles.SetPlayback(true, 0);
        Assert.Equal(0, Shift(_rock));
        Assert.Null(_profiles.BeginEdit(Genre.Rock, _rock.Gains));
    }

    [Fact]
    public void OptInAndThreeSavedChangesAreRequired()
    {
        Assert.False(_profiles.Learning.Enabled);
        Assert.Null(_profiles.BeginEdit(null, _rock.Gains));
        _profiles.Learning.SetEnabled(true);
        _profiles.BeginEdit(null, _rock.Gains); // cancelled
        Edit(0);
        Edit(.4);
        _profiles.BeginEdit(Genre.Rock, new double[10])!(Enumerable.Repeat(1d, 10).ToArray());
        Assert.Equal(0, _profiles.SavedChanges);
        Edit();
        Edit();
        Assert.Equal(0, Shift(_rock));
        Edit();
        Assert.Equal(.5, Shift(_rock));
        Assert.Equal(_rock.Gains.ToArray(), _profiles.Compose(_rock, 0).Gains.ToArray());
        Edit(-2);
        Assert.Equal(0, Shift(_rock));
    }

    [Fact]
    public void GenreEvidenceWinsAndHistoryIsBounded()
    {
        _profiles.Learning.SetEnabled(true);
        for (int i = 0; i < 14; i++) Edit(10, Genre.Pop);
        Assert.Equal(12, _profiles.SavedChanges);
        Assert.Equal(0, Shift(_rock));
        _profiles.Learning.Answer(LearningScope.AllGenres);
        Assert.Equal(1, Shift(_rock));
        for (int i = 0; i < 3; i++) Edit(-2);
        Assert.Equal(-.5, Shift(_rock));
        Assert.Equal(1, Shift(DefaultPresets.For(Genre.Pop)));
        _profiles.SetPlayback(true, .5);
        Assert.Equal(-.25, Shift(_rock));
        _profiles.SetPlayback(false, 1);
        Assert.Equal(0, Shift(_rock));
        Assert.Null(_profiles.BeginEdit(null, _rock.Gains));
        _profiles.SetPlayback(true, 0);
        Assert.Null(_profiles.BeginEdit(null, _rock.Gains));
    }

    [Fact]
    public void ReopeningPausingAndClearingPreserveCalibration()
    {
        using (var session = _profiles.Begin(_rock, 0, (_, _) => true))
            session.Save(new SoundProfile(1, [1,1,0,0,0,0,0,0,0,0]), 1);
        _profiles.Learning.SetEnabled(true);
        Edit(); Edit(); Edit();
        var reopened = new OutputProfiles(_folder);
        Assert.True(reopened.Select(_device));
        Assert.True(reopened.Learning.Enabled);
        Assert.Equal(3, reopened.SavedChanges);
        Assert.Equal(1.5, Shift(_rock));
        reopened.Learning.SetEnabled(false);
        Assert.Equal(1, reopened.Compose(_rock, 0, true).Gains[0] - _rock.Gains[0]);
        reopened.Learning.SetEnabled(true);
        Assert.Equal(1.5, reopened.Compose(_rock, 0, true).Gains[0] - _rock.Gains[0]);
        reopened.Learning.ForgetAll();
        Assert.Equal(0, reopened.SavedChanges);
        Assert.Equal(1, reopened.Compose(_rock, 0, true).Gains[0] - _rock.Gains[0]);
    }

    [Fact]
    public void StaleEditsAndCallbacksCannotTrainAnotherOutput()
    {
        _profiles.Learning.SetEnabled(true);
        var record = _profiles.BeginEdit(Genre.Rock, new double[10])!;
        _profiles.Select(new OutputDevice(Guid.NewGuid(), "Test", OutputStatus.Registered));
        Calibrate();
        Assert.False(_profiles.Learning.Enabled);
        _profiles.Select(_device);
        record(_rock.Gains);
        Assert.Equal(0, _profiles.SavedChanges);
        var once = _profiles.BeginEdit(Genre.Rock, new double[10])!;
        once(_rock.Gains);
        once(_rock.Gains);
        Assert.Equal(1, _profiles.SavedChanges);
        Calibrate();
        Assert.True(_profiles.Learning.Enabled);
        Assert.Equal(1, _profiles.SavedChanges);
    }

    [Fact]
    public void FailedWriteDoesNotChangeLearning()
    {
        _profiles.Learning.SetEnabled(true);
        Edit(); Edit();
        Directory.CreateDirectory(Path.Combine(_folder, "learned-preferences", $"{Id:N}.json.tmp"));
        Assert.False(_profiles.BeginEdit(Genre.Rock, new double[10])!(_rock.Gains));
        Assert.Equal(2, _profiles.SavedChanges);
        Assert.Equal(0, Shift(_rock));
        _profiles.Learning.SetEnabled(false);
        Assert.True(_profiles.Learning.SettingsNotice?.IsError);
        Assert.True(_profiles.Learning.Enabled);
    }

    [Fact]
    public void LearnedOffsetsRespectCalibrationLimitsBeforeBoost()
    {
        using (var session = _profiles.Begin(_rock, 0, (_, _) => true))
            session.Save(new SoundProfile(1, [3,1,-1,-3,-1,1,3,1,-1,-3]), 1);
        _profiles.Learning.SetEnabled(true);
        for (int i = 0; i < 12; i++) Edit();
        _profiles.Learning.Answer(LearningScope.AllGenres);
        var flat = DefaultPresets.For(Genre.Flat);
        var gains = _profiles.Compose(flat, 0, true).Gains;
        Assert.All(gains, x => Assert.InRange(x, -3, 3));
        Assert.All(gains.Zip(gains.Skip(1)), p => Assert.True(Math.Abs(p.First - p.Second) <= 2));
        Assert.Equal(LowVolumeBoost.Apply(gains, 1), _profiles.Compose(flat, 1, true).Gains);
    }
}
