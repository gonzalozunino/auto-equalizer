using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Learning;
using Xunit;

public sealed class LearnedPreferencesTests : IDisposable
{
    private static readonly Guid Speakers = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Headphones = new("22222222-2222-2222-2222-222222222222");

    private readonly string _root = Directory.CreateTempSubdirectory("ae-learned-").FullName;
    private readonly LearnedPreferences _learned;

    private string Folder => Path.Combine(_root, "learned-preferences");
    private string ProfileFolder => Path.Combine(_root, "sound-profiles");
    private string FileFor(Guid output) => Path.Combine(Folder, $"{output:N}.json");

    public LearnedPreferencesTests()
    {
        Directory.CreateDirectory(ProfileFolder);
        _learned = Open();
        _learned.SetEnabled(Speakers, true);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private LearnedPreferences Open(Guid? output = null)
    {
        var learned = new LearnedPreferences(Folder, ProfileFolder);
        learned.Select(output ?? Speakers);
        return learned;
    }

    private static double[] Bands(double bass = 0, double mids = 0, double treble = 0) =>
        [bass, bass, bass, mids, mids, mids, mids, treble, treble, treble];

    /// <summary>Saves the same kind of edit several times and returns the last question.</summary>
    private LearningSuggestion? Edit(Genre? genre, int times = 1, double bass = 0, double mids = 0, double treble = 0, Guid? output = null)
    {
        LearningSuggestion? last = null;
        for (var i = 0; i < times; i++)
            Assert.True(_learned.Record(output ?? Speakers, genre, new double[10], Bands(bass, mids, treble), out last));
        return last;
    }

    private double Bass(Genre genre) => _learned.ShiftFor(genre)[0];
    private double Treble(Genre genre) => _learned.ShiftFor(genre)[9];

    // Detecting and asking

    [Fact]
    public void AsksOnceThreeSavesAgree()
    {
        Assert.Null(Edit(Genre.Rock, 2, bass: 2));
        Assert.Equal(0, Bass(Genre.Rock));
        var asked = Edit(Genre.Rock, bass: 2);
        Assert.Equal("You seem to enjoy more bass in Rock.", asked!.Text);
        Assert.Equal("Apply it to other genres too?", asked.Question);
        Assert.Empty(asked.Replaces);
    }

    [Fact]
    public void AppliesOnlyToItsGenreUntilTheUserConfirmsOtherwise()
    {
        var asked = Edit(Genre.Rock, 3, bass: 2)!;
        Assert.Equal(0.5, Bass(Genre.Rock), 9);
        Assert.All(GenreInfo.All.Where(g => g != Genre.Rock), genre => Assert.Equal(new double[10], _learned.ShiftFor(genre)));
        Assert.True(_learned.Answer(asked, LearningScope.AllGenres));
        Assert.All(GenreInfo.All, genre => Assert.Equal(0.5, Bass(genre), 9));
    }

    [Fact]
    public void OnlyThisGenreKeepsItThereAndStopsAsking()
    {
        Assert.True(_learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.ThisGenre));
        Assert.Null(Edit(Genre.Rock, 5, bass: 2));
        Assert.Equal(0, Bass(Genre.Jazz));
        Assert.Equal(1, Bass(Genre.Rock), 9);
    }

    [Theory]
    [InlineData(2, 0, 0, "You seem to enjoy more bass in Hip-hop.", "Apply it to other genres too?")]
    [InlineData(2, 0, -2, "You seem to enjoy more bass and less treble in Hip-hop.", "Apply them to other genres too?")]
    [InlineData(-2, 1, 2, "You seem to enjoy less bass, more mids and more treble in Hip-hop.", "Apply them to other genres too?")]
    public void QuestionsNameThePartsThatMove(double bass, double mids, double treble, string text, string question)
    {
        var asked = Edit(Genre.HipHop, 3, bass, mids, treble)!;
        Assert.Equal((text, question), (asked.Text, asked.Question));
    }

    [Fact]
    public void QuestionsSayWhatAllGenresWouldReplace()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        var other = Edit(Genre.Jazz, 3, bass: -2, treble: 2)!;
        Assert.Equal("You seem to enjoy less bass and more treble in Jazz.", other.Text);
        Assert.Equal("Your other genres get more bass, learned from Rock. Apply these instead?", other.Question);

        var turned = Edit(Genre.Rock, 12, bass: -2)!;
        Assert.Equal("You now seem to enjoy less bass in Rock.", turned.Text);
        Assert.Equal("Your other genres still get more bass. Change them too?", turned.Question);
    }

    // What Settings shows

    [Fact]
    public void PreferencesSayHowMuchTheyChange()
    {
        double[] after = [0.8, 1.6, 0.8, 0, 0, 0, 0, -2, -2, -2];
        for (var i = 0; i < 3; i++) Assert.True(_learned.Record(Speakers, Genre.Rock, new double[10], after, out _));
        Assert.Equal([0.4, -0.5], _learned.Preferences.Select(p => Math.Round(p.ShiftDb!.Value, 9))); // The band that moves most.
    }

    [Theory]
    [InlineData(0.5, true, "up to +0.5 dB · learned from Rock")]
    [InlineData(-1.0, false, "up to −1.0 dB · learned from Rock · not confirmed yet")]
    [InlineData(null, true, "learned from Rock · not in use, your latest edits say the opposite")]
    public void TheAmountIsWrittenTheSameInEveryCountry(double? shift, bool confirmed, string text)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new("es-AR"); // Uses a decimal comma.
        try { Assert.Equal(text, ToneText.Detail(new(Genre.Rock, new(ToneRegion.Bass, 1), LearningScope.ThisGenre, confirmed, shift))); }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void APreferenceForAllGenresShowsWhatTheOthersGet()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        Edit(Genre.Rock, 3, bass: 2); // Rock itself moves on to 1 dB.
        Assert.Equal(0.5, Assert.Single(_learned.Preferences).ShiftDb!.Value, 9);
        Assert.Equal(0.5, Bass(Genre.Jazz), 9);
    }

    [Fact]
    public void APreferenceThatNewEditsContradictHasNoAmount()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.ThisGenre);
        Edit(Genre.Rock, 12, bass: -2);
        Assert.Equal([null, -1.0], _learned.Preferences.Select(p => p.ShiftDb));
        Assert.Equal(-1, Bass(Genre.Rock), 9);
    }

    [Fact]
    public void AScopeCanBeChangedEvenIfTheAmountMovedOn()
    {
        Edit(Genre.Rock, 3, bass: 2);
        var shown = Assert.Single(_learned.Preferences);
        Edit(Genre.Rock, bass: 2);
        Assert.True(_learned.SetScope(Speakers, shown, LearningScope.AllGenres));
    }

    [Fact]
    public void AnAnswerAboutTheBassDoesNotSettleTheTreble()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        var asked = Edit(Genre.Rock, 3, bass: 2, treble: -2)!;
        Assert.Equal([new Tone(ToneRegion.Treble, -1)], asked.Tones);
        _learned.Answer(asked, LearningScope.ThisGenre);
        Assert.True(Bass(Genre.Jazz) > 0);
        Assert.Equal(0, Treble(Genre.Jazz));
    }

    [Fact]
    public void VolumeTinyAndInvalidChangesTeachNothing()
    {
        for (var i = 0; i < 3; i++)
        {
            Assert.True(_learned.Record(Speakers, Genre.Rock, new double[10], Enumerable.Repeat(3d, 10).ToArray(), out _));
            Assert.True(_learned.Record(Speakers, Genre.Rock, new double[10], Bands(bass: 0.4), out _));
            Assert.True(_learned.Record(Speakers, Genre.Rock, new double[10], Bands(bass: double.NaN), out _));
            Assert.True(_learned.Record(Speakers, Genre.Rock, new double[9], Bands(bass: 2), out _));
            Assert.True(_learned.Record(Speakers, Genre.Rock, new double[10], Bands(bass: 13), out _));
        }
        Assert.Empty(_learned.Preferences);
        Assert.Equal(0, Bass(Genre.Rock));
    }

    [Fact]
    public void EditsWithoutAGenreTeachNothing()
    {
        Assert.Null(Edit(null, 5, bass: 2));
        Assert.Empty(_learned.Preferences);
    }

    // Conflicts

    [Fact]
    public void OppositeEditsCancelOut()
    {
        for (var i = 0; i < 6; i++) Assert.Null(Edit(Genre.Rock, bass: i % 2 == 0 ? 2 : -2));
        Assert.Equal(0, Bass(Genre.Rock));
    }

    [Fact]
    public void AGenreThatDisagreesKeepsItsOwnTaste()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        var asked = Edit(Genre.Jazz, 3, bass: -2)!;
        Assert.Equal([new LearnedTone(Genre.Rock, new(ToneRegion.Bass, 1))], asked.Replaces);
        Assert.Equal(-0.5, Bass(Genre.Jazz), 9);
        Assert.Equal(0.5, Bass(Genre.Pop), 9);
    }

    [Fact]
    public void TheLatestAnswerForAllGenresReplacesTheOneBefore()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        Assert.True(_learned.Answer(Edit(Genre.Jazz, 3, bass: -2)!, LearningScope.AllGenres));
        Assert.Equal(-0.5, Bass(Genre.Pop), 9);
        Assert.Equal(0.5, Bass(Genre.Rock), 9);
        Assert.Equal([(Genre.Rock, LearningScope.ThisGenre), (Genre.Jazz, LearningScope.AllGenres)],
            _learned.Preferences.Select(p => (p.Genre, p.Scope)));
    }

    [Fact]
    public void AgreeingWithWhatAlreadyAppliesEverywhereAsksNothing()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        Assert.Null(Edit(Genre.Pop, 4, bass: 2));
        Assert.Equal(2 * 4 / 12.0, Bass(Genre.Pop), 9); // Its own, not added to the one for all genres.
    }

    [Fact]
    public void AsksAgainWhenThePreferenceTurnsAround()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        Assert.Null(Edit(Genre.Rock, 5, bass: -2));
        var asked = Edit(Genre.Rock, bass: -2)!;
        Assert.Equal([new Tone(ToneRegion.Bass, -1)], asked.Tones);
        Assert.True(Bass(Genre.Rock) < 0);
        Assert.Equal(0.5, Bass(Genre.Jazz), 9); // What was confirmed stays until there is a new answer.
        Assert.Equal([new LearnedTone(Genre.Rock, new(ToneRegion.Bass, 1))], asked.Replaces);
        Assert.True(_learned.Answer(asked, LearningScope.ThisGenre));
        Assert.Equal(0, Bass(Genre.Jazz));
    }

    // Dismissing and undoing

    [Fact]
    public void ADismissedQuestionStaysClosedAndChangesNothing()
    {
        Assert.True(_learned.Dismiss(Edit(Genre.Rock, 3, bass: 2)!));
        Assert.Null(Edit(Genre.Rock, 9, bass: 2));
        Assert.True(Bass(Genre.Rock) > 0);
        Assert.Equal(0, Bass(Genre.Jazz));
        Assert.Null(Open().SuggestionFor(Genre.Rock));
        Assert.Equal([new LearnedPreference(Genre.Rock, new(ToneRegion.Bass, 1), LearningScope.ThisGenre, false, 1)], _learned.Preferences);
    }

    [Fact]
    public void ADismissedPreferenceCanStillBeAppliedToAllGenresLater()
    {
        _learned.Dismiss(Edit(Genre.Rock, 3, bass: 2)!);
        Assert.True(_learned.SetScope(Speakers, _learned.Preferences[0], LearningScope.AllGenres));
        Assert.Equal(0.5, Bass(Genre.Jazz), 9);
        Assert.True(_learned.SetScope(Speakers, _learned.Preferences[0], LearningScope.ThisGenre));
        Assert.Equal(0, Bass(Genre.Jazz));
    }

    [Fact]
    public void DismissingDoesNotSilenceOtherGenresOrAChangeOfMind()
    {
        _learned.Dismiss(Edit(Genre.Rock, 3, bass: 2)!);
        Assert.NotNull(Edit(Genre.Jazz, 3, bass: 2));
        Assert.NotNull(Edit(Genre.Rock, 6, bass: -2));
    }

    [Fact]
    public void EveryAnswerCanBeUndone()
    {
        var asked = Edit(Genre.Rock, 3, bass: 2)!;
        Assert.False(_learned.CanUndo);
        foreach (var act in new Func<bool>[]
                 {
                     () => _learned.Answer(asked, LearningScope.AllGenres),
                     () => _learned.Answer(asked, LearningScope.ThisGenre),
                     () => _learned.Dismiss(asked),
                     () => _learned.Remove(Speakers, _learned.Preferences.First(p => p.Tone.Region == ToneRegion.Bass)),
                     () => _learned.ForgetAll(Speakers),
                 })
        {
            Assert.True(act());
            Assert.True(_learned.CanUndo);
            Assert.True(_learned.Undo(Speakers));
            Assert.False(_learned.CanUndo);
            Assert.False(_learned.Undo(Speakers));
            Assert.Equal(asked.Text, _learned.SuggestionFor(Genre.Rock)?.Text);
            Assert.Equal(asked.Text, Open().SuggestionFor(Genre.Rock)?.Text);
            Assert.Equal(0, Bass(Genre.Jazz));
        }
    }

    [Fact]
    public void RemovingForgetsOnlyThatPart()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2, treble: -2)!, LearningScope.AllGenres);
        Assert.True(_learned.Remove(Speakers, _learned.Preferences.First(p => p.Tone.Region == ToneRegion.Bass)));
        Assert.Equal(0, Bass(Genre.Rock));
        Assert.Equal(0, Bass(Genre.Jazz));
        Assert.Equal(-0.5, Treble(Genre.Jazz), 9);
    }

    [Fact]
    public void AnOldQuestionCannotBeAnswered()
    {
        var asked = Edit(Genre.Rock, 3, bass: 2)!;
        _learned.Remove(Speakers, _learned.Preferences.First(p => p.Tone.Region == ToneRegion.Bass));
        Assert.False(_learned.Answer(asked, LearningScope.AllGenres));
        Assert.False(_learned.Dismiss(asked));
        Assert.Empty(_learned.Preferences);
    }

    // Outputs

    [Fact]
    public void OutputsLearnSeparately()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        var speakers = File.ReadAllText(FileFor(Speakers));
        Assert.True(_learned.Select(Headphones));
        Assert.False(_learned.Enabled);
        _learned.SetEnabled(Headphones, true);
        Assert.Empty(_learned.Preferences);
        _learned.Answer(Edit(Genre.Rock, 3, bass: -2, output: Headphones)!, LearningScope.AllGenres);
        Assert.Equal(-0.5, Bass(Genre.Jazz), 9);
        Assert.Equal(speakers, File.ReadAllText(FileFor(Speakers)));
        _learned.Select(Speakers);
        Assert.Equal(0.5, Bass(Genre.Jazz), 9);
    }

    [Fact]
    public void WhatStartedOnOneOutputCannotReachAnother()
    {
        var asked = Edit(Genre.Rock, 3, bass: 2)!;
        var preference = _learned.Preferences[0];
        _learned.Select(Headphones);
        _learned.SetEnabled(Headphones, true);
        Edit(Genre.Rock, 3, bass: 2, output: Headphones);
        var before = File.ReadAllText(FileFor(Headphones));
        Assert.False(_learned.Answer(asked, LearningScope.AllGenres));
        Assert.False(_learned.Dismiss(asked));
        Assert.False(_learned.SetScope(Speakers, preference, LearningScope.AllGenres));
        Assert.False(_learned.Remove(Speakers, _learned.Preferences.First(p => p.Tone.Region == ToneRegion.Bass)));
        Assert.False(_learned.SetEnabled(Speakers, false));
        Assert.False(_learned.ForgetAll(Speakers));
        Assert.False(_learned.Undo(Speakers));
        Assert.Null(Edit(Genre.Rock, 3, bass: 2)); // Editing began on the speakers.
        Assert.Equal(before, File.ReadAllText(FileFor(Headphones)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void WithoutAnOutputNothingIsLearnedOrStored(string? output)
    {
        _learned.Select(output is null ? null : Guid.Parse(output));
        var files = Directory.GetFiles(_root, "*", SearchOption.AllDirectories);
        Assert.Null(Edit(Genre.Rock, 3, bass: 2));
        Assert.False(_learned.SetEnabled(Guid.Empty, true));
        Assert.Equal(files, Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
    }

    // Switching off

    [Fact]
    public void SwitchedOffItLearnsAppliesAndAsksNothingButForgetsNothing()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        Edit(Genre.Jazz, 3, treble: 2);
        Assert.True(_learned.SetEnabled(Speakers, false));
        Assert.Null(Edit(Genre.Pop, 5, bass: -2));
        Assert.Null(_learned.SuggestionFor(Genre.Jazz));
        Assert.All(GenreInfo.All, genre => Assert.Equal(new double[10], _learned.ShiftFor(genre)));
        var calibration = new SoundProfile(1, Bands(bass: 1));
        Assert.Same(calibration, _learned.Apply(calibration, Genre.Rock));
        Assert.True(_learned.SetEnabled(Speakers, true));
        Assert.Equal(0.5, Bass(Genre.Pop), 9);
        Assert.NotNull(_learned.SuggestionFor(Genre.Jazz));
    }

    [Fact]
    public void ANewOutputStartsSwitchedOff()
    {
        _learned.Select(Headphones);
        Assert.False(_learned.Enabled);
        Assert.Null(Edit(Genre.Rock, 5, bass: 2, output: Headphones));
        Assert.False(File.Exists(FileFor(Headphones)));
    }

    // Calibration

    [Fact]
    public void TheCalibrationIsNeitherChangedNorNeeded()
    {
        var calibration = new SoundProfile(1, Bands(bass: 1, treble: -1));
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        Assert.Equal(1.5, _learned.Apply(calibration, Genre.Jazz).OffsetsDb[0], 9);
        Assert.Equal(Bands(bass: 1, treble: -1), calibration.OffsetsDb);
        Assert.Equal(0.5, _learned.Apply(null, Genre.Jazz).OffsetsDb[0], 9);

        // Calibrating again replaces the profile file, and forgetting what was learned leaves it alone.
        var profile = Path.Combine(ProfileFolder, $"{Speakers:N}.json");
        File.WriteAllText(profile, """{"Profile":{"Version":1,"OffsetsDb":[0,0,0,0,0,0,0,0,0,0]},"Intensity":1}""");
        Assert.Equal(0.5, Open().ShiftFor(Genre.Jazz)[0], 9);
        var text = File.ReadAllText(profile);
        Assert.True(_learned.ForgetAll(Speakers));
        Assert.Equal(text, File.ReadAllText(profile));
        Assert.True(_learned.Enabled);
        Assert.Same(calibration, _learned.Apply(calibration, Genre.Rock));
    }

    [Fact]
    public void AnyMixStaysWithinTheLimitsOfAProfile()
    {
        for (var seed = 0; seed < 40; seed++)
        {
            var r = new Random(seed);
            var offsets = new double[10];
            offsets[0] = r.Next(-3, 4);
            for (var i = 1; i < 10; i++) offsets[i] = Math.Clamp(offsets[i - 1] + (r.Next(2) == 0 ? 2 : -2), -3, 3);
            var calibration = new SoundProfile(1, offsets);
            for (var save = 0; save < 15; save++)
            {
                var genre = (Genre)r.Next(3);
                _learned.Record(Speakers, genre, new double[10], Enumerable.Range(0, 10).Select(_ => (double)r.Next(-12, 13)).ToArray(), out var asked);
                if (asked is not null) Assert.True(_learned.Answer(asked, (LearningScope)r.Next(2)));
                foreach (var each in GenreInfo.All) // The profile checks its own limits.
                    Assert.All(_learned.Apply(calibration, each).OffsetsDb.Zip(offsets), p => Assert.InRange(p.First - p.Second, -1 - 1e-9, 1 + 1e-9));
            }
            Assert.True(new LearnedPreferences(Folder, ProfileFolder).Select(Speakers)); // What was written can be read.
        }
    }

    // Storage

    [Fact]
    public void AnswersSurviveARestartAndFadingEdits()
    {
        _learned.Answer(Edit(Genre.Rock, 3, bass: 2)!, LearningScope.AllGenres);
        Edit(Genre.Rock, 12, treble: 2);
        Assert.Equal(0.5, Bass(Genre.Rock), 9);
        var reopened = Open();
        foreach (var genre in GenreInfo.All) Assert.Equal(_learned.ShiftFor(genre), reopened.ShiftFor(genre));
        Assert.Equal(_learned.Preferences, reopened.Preferences);
    }

    [Fact]
    public void AFailedWriteChangesNothing()
    {
        var asked = Edit(Genre.Rock, 3, bass: 2)!;
        Directory.CreateDirectory(FileFor(Speakers) + ".tmp");
        Assert.False(_learned.Answer(asked, LearningScope.AllGenres));
        Assert.False(_learned.Record(Speakers, Genre.Rock, new double[10], Bands(bass: -2), out var suggestion));
        Assert.Null(suggestion);
        Assert.False(_learned.SetEnabled(Speakers, false));
        Assert.True(_learned.Enabled);
        Assert.Equal(0.5, Bass(Genre.Rock), 9);
        Assert.Equal(0, Bass(Genre.Jazz));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Version":2,"Enabled":true,"Changes":[],"Decisions":[],"Dismissals":[]}""")]
    [InlineData("""{"Version":1,"Enabled":true,"Changes":[{"Genre":"Polka","DeltaDb":[2,0,0,0,0,0,0,0,0,0]}],"Decisions":[],"Dismissals":[]}""")]
    [InlineData("""{"Version":1,"Enabled":true,"Changes":[{"Genre":"Rock","DeltaDb":[9,0,0,0,0,0,0,0,0,0]}],"Decisions":[],"Dismissals":[]}""")]
    [InlineData("""{"Version":1,"Enabled":true,"Changes":[null],"Decisions":[],"Dismissals":[]}""")]
    [InlineData("""{"Version":1,"Enabled":true,"Changes":[],"Decisions":[{"Genre":"Rock","Region":"Bass","Scope":"AllGenres","ShiftDb":[3,0,0,0,0,0,0,0,0,0]}],"Dismissals":[]}""")]
    public void UnreadableDataIsNeitherUsedNorOverwritten(string text)
    {
        File.WriteAllText(FileFor(Speakers), text);
        var learned = new LearnedPreferences(Folder, ProfileFolder);
        Assert.False(learned.Select(Speakers));
        Assert.False(learned.Select(Speakers)); // Asking again doesn't make it readable.
        Assert.False(learned.Enabled);
        Assert.False(learned.SetEnabled(Speakers, true));
        Assert.Equal(new double[10], learned.ShiftFor(Genre.Rock));
        Assert.Equal(text, File.ReadAllText(FileFor(Speakers)));
        Assert.True(learned.ForgetAll(Speakers));
        Assert.True(learned.SetEnabled(Speakers, true));
    }

    // Carrying over from sound profile files

    private const string Rock = """{"Source":1,"Delta":[2,2,2,0,0,0,0,0,0,0]}""";

    private string OldProfile(string fields)
    {
        var path = Path.Combine(ProfileFolder, $"{Headphones:N}.json");
        File.WriteAllText(path, $$"""{"Profile":{"Version":1,"OffsetsDb":[1,1,0,0,0,0,0,0,0,0],"IsNeutral":false},"Intensity":0.5,"Enabled":true{{fields}}}""");
        return path;
    }

    [Fact]
    public void EarlierEditsBecomeAQuestionNotAnAnswer()
    {
        var path = OldProfile($$""","Learning":true,"History":[{{Rock}},{{Rock}},{"Source":null,"Delta":[0,0,0,0,0,0,0,0,2,2]},{{Rock}}]""");
        var before = File.ReadAllBytes(path);
        var learned = Open(Headphones);
        Assert.True(learned.Enabled);
        Assert.Equal(0.5, learned.ShiftFor(Genre.Rock)[0], 9);
        Assert.Equal(new double[10], learned.ShiftFor(Genre.Jazz));
        Assert.False(File.Exists(FileFor(Headphones))); // Looking writes nothing.
        Assert.True(learned.Answer(learned.SuggestionFor(Genre.Rock)!, LearningScope.AllGenres));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(0.5, Open(Headphones).ShiftFor(Genre.Jazz)[0], 9);
    }

    [Fact]
    public void LearningThatWasOffStaysOffAndKeepsItsEdits()
    {
        OldProfile($$""","Learning":false,"History":[{{Rock}},{{Rock}},{{Rock}}]""");
        var learned = Open(Headphones);
        Assert.False(learned.Enabled);
        Assert.Null(learned.SuggestionFor(Genre.Rock));
        Assert.Equal(new double[10], learned.ShiftFor(Genre.Rock));
        Assert.True(learned.SetEnabled(Headphones, true));
        Assert.NotNull(learned.SuggestionFor(Genre.Rock));
    }

    [Fact]
    public void WhatWasCarriedOverIsNotCarriedOverTwice()
    {
        OldProfile($$""","Learning":true,"History":[{{Rock}},{{Rock}},{{Rock}}]""");
        Assert.True(Open(Headphones).ForgetAll(Headphones));
        Assert.Empty(Open(Headphones).Preferences);
    }

    [Theory]
    [InlineData("")] // A profile from before learning existed.
    [InlineData(""","Learning":true,"History":[{"Source":99,"Delta":[2,0,0,0,0,0,0,0,0,0]}]""")]
    [InlineData(""","Learning":true,"History":[{"Source":1,"Delta":[5,0,0,0,0,0,0,0,0,0]}]""")]
    [InlineData(""","Learning":true,"History":[{"Source":1}]""")]
    [InlineData(""","Learning":true,"History":[null]""")]
    [InlineData(""","Learning":true,"History":7""")]
    public void ProfilesWithoutUsableLearningStartSwitchedOff(string fields)
    {
        var path = OldProfile(fields);
        var before = File.ReadAllBytes(path);
        var learned = new LearnedPreferences(Folder, ProfileFolder);
        Assert.True(learned.Select(Headphones));
        Assert.False(learned.Enabled);
        Assert.Empty(learned.Preferences);
        Assert.True(learned.SetEnabled(Headphones, true));
        Assert.Equal(before, File.ReadAllBytes(path));
    }
}
