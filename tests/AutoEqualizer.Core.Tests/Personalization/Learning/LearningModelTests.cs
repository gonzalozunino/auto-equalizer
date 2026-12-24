using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization.Learning;
using Xunit;

public sealed class LearningModelTests : IDisposable
{
    private static readonly Guid Speakers = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Headphones = new("22222222-2222-2222-2222-222222222222");

    private readonly string _root = Directory.CreateTempSubdirectory("ae-learning-model-").FullName;
    private readonly LearnedPreferences _learned;
    private readonly LearningModel _model;
    private int _changes, _soundChanges;

    public LearningModelTests()
    {
        _learned = new LearnedPreferences(Folder, Path.Combine(_root, "sound-profiles"));
        _model = new LearningModel(_learned);
        _model.Changed += (_, _) => _changes++;
        _model.SoundChanged += (_, _) => _soundChanges++;
        _model.Select(Speakers, "Speakers");
        _model.SetEnabled(true);
        (_changes, _soundChanges) = (0, 0);
    }

    private string Folder => Path.Combine(_root, "learned-preferences");

    public void Dispose() => Directory.Delete(_root, true);

    private void Save(Genre? genre, int times = 3, double bass = 2, double treble = 0, Guid? output = null)
    {
        double[] after = [bass, bass, bass, 0, 0, 0, 0, treble, treble, treble];
        for (var i = 0; i < times; i++) _model.PresetSaved(output ?? Speakers, genre, new double[10], after);
    }

    /// <summary>A folder where the file should go, so nothing can be written.</summary>
    private void BlockStorage()
    {
        var file = Path.Combine(Folder, $"{Speakers:N}.json");
        File.Delete(file);
        Directory.CreateDirectory(file);
    }

    [Fact]
    public void ASavedPresetBringsUpTheQuestion()
    {
        Save(Genre.Rock, 2);
        Assert.Null(_model.Suggestion);
        Save(Genre.Rock, 1);
        Assert.Equal(Genre.Rock, _model.Suggestion?.Genre);
        Assert.Null(_model.CardNotice);
    }

    [Fact]
    public void SavingAnotherGenreTakesTheQuestionAwayAndTheFirstOneCanComeBack()
    {
        Save(Genre.Rock);
        Save(Genre.Jazz, 1);
        Assert.Null(_model.Suggestion);
        Save(Genre.Rock, 1);
        Assert.NotNull(_model.Suggestion);
    }

    [Theory]
    [InlineData(LearningScope.ThisGenre, "More bass stays in Rock only.")]
    [InlineData(LearningScope.AllGenres, "More bass now applies to all genres.")]
    public void AnAnswerIsReportedWithUndo(LearningScope scope, string text)
    {
        Save(Genre.Rock);
        _soundChanges = 0;
        _model.Answer(scope);
        Assert.Null(_model.Suggestion);
        Assert.Equal(new LearningNotice(text, CanUndo: true), _model.CardNotice);
        Assert.Null(_model.SettingsNotice);
        Assert.Equal(1, _soundChanges);

        _model.Undo();
        Assert.NotNull(_model.Suggestion);
        Assert.Null(_model.CardNotice);
        Assert.False(Assert.Single(_model.Preferences).Confirmed);
        Assert.Equal(2, _soundChanges);
    }

    [Fact]
    public void DismissingSaysWhereItGoesAndCanBeUndone()
    {
        Save(Genre.Rock, treble: -2);
        _model.Dismiss();
        Assert.Null(_model.Suggestion);
        Assert.Equal(new LearningNotice("OK, only in Rock for now. You can change it in Settings.", CanUndo: true), _model.CardNotice);
        _model.Undo();
        Assert.Equal(2, _model.Suggestion?.Tones.Count);
    }

    [Fact]
    public void HidingTheCardAnswersNothing()
    {
        Save(Genre.Rock);
        _model.Hide();
        Assert.Null(_model.Suggestion);
        Assert.Null(_model.CardNotice);
        Save(Genre.Rock, 1);
        Assert.NotNull(_model.Suggestion);
    }

    [Fact]
    public void AnAnswerThatCannotBeSavedKeepsTheQuestionAndSaysSo()
    {
        Save(Genre.Rock);
        BlockStorage();
        _model.Answer(LearningScope.AllGenres);
        Assert.NotNull(_model.Suggestion);
        Assert.Equal(new LearningNotice("Couldn't save your answer. Try again.", IsError: true), _model.CardNotice);
        Assert.False(Assert.Single(_model.Preferences).Confirmed);
    }

    [Fact]
    public void SettingsChangesAreReportedInSettingsOnly()
    {
        Save(Genre.Rock);
        _model.Hide();
        _model.SetScope(Assert.Single(_model.Preferences), LearningScope.AllGenres);
        Assert.Equal(new LearningNotice("More bass now applies to all genres.", CanUndo: true), _model.SettingsNotice);
        Assert.Null(_model.CardNotice);

        _model.Remove(Assert.Single(_model.Preferences));
        Assert.Equal(new LearningNotice("Forgot more bass in Rock.", CanUndo: true), _model.SettingsNotice);
        Assert.Empty(_model.Preferences);

        _model.Undo();
        Assert.Single(_model.Preferences);
        Assert.Null(_model.SettingsNotice);
        Assert.Null(_model.Suggestion); // Undoing something done in Settings doesn't open the card.

        _model.ForgetAll();
        Assert.Equal(new LearningNotice("Forgot everything learned on Speakers.", CanUndo: true), _model.SettingsNotice);
        Assert.True(_model.Enabled);
    }

    private double Bass(Genre genre) => Math.Round(_learned.ShiftFor(genre)[0], 9);

    [Fact]
    public void AllGenresGetTheAmountThatWasShown()
    {
        Save(Genre.Rock);
        _model.Answer(LearningScope.ThisGenre); // Answered at 0.5 dB.
        Save(Genre.Rock);
        Assert.Equal(1, Assert.Single(_model.Preferences).ShiftDb!.Value, 9);

        _model.SetScope(_model.Preferences[0], LearningScope.AllGenres);
        Assert.Equal(1, Assert.Single(_model.Preferences).ShiftDb!.Value, 9);
        Assert.Equal((1, 1), (Bass(Genre.Rock), Bass(Genre.Jazz)));
    }

    /// <summary>Rock taught more bass for all genres, and lately the opposite for itself.</summary>
    private void ChangeOfMind()
    {
        Save(Genre.Rock);
        _model.Answer(LearningScope.AllGenres);
        Save(Genre.Rock, 9, bass: -2);
        Assert.Equal([(1, true), (-1, false)], _model.Preferences.Select(p => (p.Tone.Direction, p.Confirmed)));
        Assert.Equal((-0.5, 0.5), (Bass(Genre.Rock), Bass(Genre.Jazz)));
    }

    [Fact]
    public void ForgettingTheNewPreferenceKeepsTheOneBefore()
    {
        ChangeOfMind();
        _model.Remove(_model.Preferences[1]);
        var left = Assert.Single(_model.Preferences);
        Assert.Equal((1, LearningScope.AllGenres, true), (left.Tone.Direction, left.Scope, left.Confirmed));
        Assert.Equal((0.5, 0.5), (Bass(Genre.Rock), Bass(Genre.Jazz)));
        Assert.Null(_model.Suggestion);

        _model.Undo();
        Assert.Equal((-0.5, 0.5), (Bass(Genre.Rock), Bass(Genre.Jazz)));
    }

    [Fact]
    public void ForgettingTheOldPreferenceKeepsTheNewOne()
    {
        ChangeOfMind();
        _model.Remove(_model.Preferences[0]);
        var left = Assert.Single(_model.Preferences);
        Assert.Equal((-1, false), (left.Tone.Direction, left.Confirmed));
        Assert.Equal((-0.5, 0), (Bass(Genre.Rock), Bass(Genre.Jazz)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ForgettingBothLeavesNothingBehind(int first)
    {
        ChangeOfMind();
        _model.Remove(_model.Preferences[first]);
        _model.Remove(Assert.Single(_model.Preferences));
        Assert.Empty(_model.Preferences);
        Assert.Equal((0, 0), (Bass(Genre.Rock), Bass(Genre.Jazz)));
        Save(Genre.Rock, 2);
        Assert.Empty(_model.Preferences); // It starts from zero.
    }

    [Fact]
    public void AnsweringInSettingsClosesTheCard()
    {
        Save(Genre.Rock);
        _model.SetScope(Assert.Single(_model.Preferences), LearningScope.ThisGenre);
        Assert.Null(_model.Suggestion);
    }

    [Fact]
    public void ASettingsChangeThatCannotBeSavedSaysSo()
    {
        Save(Genre.Rock);
        BlockStorage();
        _model.Remove(Assert.Single(_model.Preferences));
        Assert.Equal(new LearningNotice("Couldn't save the change. Try again.", IsError: true), _model.SettingsNotice);
        Assert.Single(_model.Preferences);
        _model.SetEnabled(false);
        Assert.True(_model.Enabled);
    }

    [Fact]
    public void SwitchingOffClosesTheQuestionAndKeepsTheList()
    {
        Save(Genre.Rock);
        _model.SetEnabled(false);
        Assert.Null(_model.Suggestion);
        Assert.Single(_model.Preferences);
        Assert.False(_model.Enabled);
    }

    [Fact]
    public void AnotherOutputStartsWithACleanCard()
    {
        Save(Genre.Rock);
        _model.Select(Headphones, "Headphones");
        Assert.Null(_model.Suggestion);
        Assert.Empty(_model.Preferences);
        Assert.Equal("Headphones", _model.OutputName);

        Save(Genre.Rock, output: Speakers); // Edits that began on the speakers.
        Assert.Empty(_model.Preferences);

        _model.Select(Speakers, "Speakers");
        _model.Answer(LearningScope.AllGenres); // Nothing is being asked.
        Assert.False(Assert.Single(_model.Preferences).Confirmed);
        Assert.Null(_model.CardNotice);
    }

    [Fact]
    public void RenamingTheOutputKeepsTheQuestion()
    {
        Save(Genre.Rock);
        _model.Select(Speakers, "Desk speakers");
        Assert.NotNull(_model.Suggestion);
        Assert.Equal("Desk speakers", _model.OutputName);
    }

    [Fact]
    public void WithoutAnOutputThereIsNothingToShow()
    {
        _model.Select(null, "");
        Assert.False(_model.HasOutput);
        Assert.True(_model.Readable);
        _model.SetEnabled(true);
        Assert.False(_model.Enabled);
    }

    [Fact]
    public void DamagedDataCanBeReadAgainOrStartedOver()
    {
        Save(Genre.Rock);
        var file = Path.Combine(Folder, $"{Speakers:N}.json");
        var good = File.ReadAllText(file);
        File.WriteAllText(file, "damaged");
        _model.Select(Headphones, "Headphones");
        _model.Select(Speakers, "Speakers");
        Assert.False(_model.Readable);

        _model.Retry();
        Assert.False(_model.Readable);
        Assert.Equal(new LearningNotice("It still can't be read.", IsError: true), _model.SettingsNotice);
        File.WriteAllText(file, good);
        _model.Retry();
        Assert.True(_model.Readable);
        Assert.Null(_model.SettingsNotice);
        Assert.Single(_model.Preferences);

        File.WriteAllText(file, "damaged");
        _model.Select(null, "");
        _model.Select(Speakers, "Speakers");
        _model.ForgetAll();
        Assert.True(_model.Readable);
        Assert.Equal(new LearningNotice("Forgot everything learned on Speakers."), _model.SettingsNotice); // It can't come back.
    }

    [Fact]
    public void EveryActionTellsTheControlsOnce()
    {
        Save(Genre.Rock, 1);
        Assert.Equal(1, _changes);
        Save(Genre.Rock, 2);
        _model.Answer(LearningScope.AllGenres);
        Assert.Equal(4, _changes);
    }

    [Fact]
    public void ASaveOnlyReportsANewSoundWhenItMovesSomething()
    {
        Save(Genre.Rock, 2);
        Assert.Equal(0, _soundChanges);
        Save(Genre.Rock, 1);
        Assert.Equal(1, _soundChanges);
        _model.Hide();
        _model.Select(Speakers, "Speakers");
        Assert.Equal(1, _soundChanges);
    }
}
