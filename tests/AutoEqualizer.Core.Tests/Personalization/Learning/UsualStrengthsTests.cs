using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Learning;
using Xunit;

namespace AutoEqualizer.Core.Tests.Personalization.Learning;

public sealed class UsualStrengthsTests : IDisposable
{
    private static readonly Guid Speakers = Guid.NewGuid(), Headphones = Guid.NewGuid();
    private static readonly SoundSuggestion Bass = SoundAssistant.Suggest("more bass")!, Vocals = SoundAssistant.Suggest("clearer vocals")!,
        Both = SoundAssistant.Suggest("more bass, clearer vocals")!, Dinner = SoundAssistant.Suggest("dinner with friends")!;

    private readonly string _folder = Directory.CreateTempSubdirectory("ae-usual-").FullName;
    private string FilePath => Path.Combine(_folder, "usual-strengths.json");

    public void Dispose() => Directory.Delete(_folder, true);

    private UsualStrengths Open(Guid? output = null, bool on = true)
    {
        var usual = new UsualStrengths(FilePath);
        usual.Select(output ?? Speakers, "Speakers");
        if (on) Assert.True(usual.SetEnabled(true));
        return usual;
    }

    private static void Use(UsualStrengths usual, SoundSuggestion suggestion, Genre genre, params int[] percents)
    {
        foreach (var percent in percents) Assert.True(usual.Used(usual.Output, suggestion, genre, percent));
    }

    [Fact]
    public void Nothing_is_learned_until_it_is_on()
    {
        var usual = Open(on: false);
        Assert.True(usual.CanOffer);
        Use(usual, Bass, Genre.Rock, 60, 60, 60);
        Assert.False(File.Exists(FilePath));
        Assert.True(usual.SetEnabled(true));
        Assert.Null(usual.StartFor(Bass, Genre.Rock));
        Assert.False(usual.CanOffer);
    }

    [Fact]
    public void Saying_no_is_remembered_on_every_output()
    {
        Open(on: false).SetEnabled(false);
        Assert.False(Open(Headphones, on: false).CanOffer);
    }

    [Fact]
    public void Three_choices_set_the_start_and_one_odd_choice_does_not_move_it()
    {
        var usual = Open();
        Use(usual, Bass, Genre.Rock, 60, 100);
        Assert.Null(usual.StartFor(Bass, Genre.Rock));
        Use(usual, Bass, Genre.Rock, 58);
        Assert.Equal(60, usual.StartFor(Bass, Genre.Rock));
        Assert.Equal([new UsualStrength("More bass", Genre.Rock, LearningScope.ThisGenre, 60, 3)], usual.Usual);
        Assert.Equal(60, Open().StartFor(Bass, Genre.Rock)); // From the file.
    }

    [Fact]
    public void Genres_outputs_and_changes_are_apart()
    {
        var usual = Open();
        Use(usual, Bass, Genre.Rock, 40, 40, 40);
        Assert.Null(usual.StartFor(Bass, Genre.Pop));
        Assert.Null(usual.StartFor(Vocals, Genre.Rock));
        Assert.Null(usual.StartFor(SoundAssistant.Suggest("a little more bass")!, Genre.Rock)); // It says how much already.
        usual.Select(Headphones, "Headphones");
        Assert.Null(usual.StartFor(Bass, Genre.Rock));
        // A window opened before the output changed.
        Assert.True(usual.Used(Speakers, Bass, Genre.Rock, 90));
        Assert.False(usual.HasChoices);
        usual.Select(Speakers, "Speakers");
        Assert.Equal(3, usual.Usual.Single().Choices);
    }

    [Fact]
    public void Turned_down_counts_as_wanting_half()
    {
        var usual = Open();
        for (var i = 0; i < 3; i++) Assert.True(usual.TurnedDown(Speakers, Bass, Genre.Rock, 60));
        Assert.Equal(30, usual.StartFor(Bass, Genre.Rock));
        for (var i = 0; i < 9; i++) usual.TurnedDown(Speakers, Bass, Genre.Rock, 5);
        Assert.Equal(10, usual.StartFor(Bass, Genre.Rock)); // It never starts at nothing.
    }

    [Fact]
    public void Moments_several_changes_and_music_without_a_genre_teach_nothing()
    {
        var usual = Open();
        for (var i = 0; i < 3; i++)
        {
            usual.Used(Speakers, Dinner, Genre.Rock, 50);
            usual.Used(Speakers, Both, Genre.Rock, 50);
            usual.Used(Speakers, Bass, Genre.Flat, 50);
            usual.Used(Speakers, Bass, null, 50);
            usual.Used(Speakers, Bass, Genre.Rock, 0);
        }
        Assert.False(usual.HasChoices);
    }

    [Fact]
    public void Several_changes_start_between_what_is_known_and_full()
    {
        var usual = Open();
        Assert.Null(usual.StartFor(Both, Genre.Rock));
        Use(usual, Bass, Genre.Rock, 60, 60, 60);
        Assert.Equal(80, usual.StartFor(Both, Genre.Rock));
        Use(usual, Vocals, Genre.Rock, 40, 40, 40);
        Assert.Equal(50, usual.StartFor(Both, Genre.Rock));
        Assert.Null(usual.StartFor(Dinner, Genre.Rock));
    }

    [Fact]
    public void Adjusting_the_session_corrects_the_choice()
    {
        var usual = Open();
        Use(usual, Bass, Genre.Rock, 80, 80, 80);
        Assert.True(usual.Used(Speakers, Bass, Genre.Rock, 40, insteadOf: 80));
        Assert.Equal((80, 3), (usual.Usual.Single().Percent, usual.Usual.Single().Choices));
        Assert.True(usual.Used(Speakers, Bass, Genre.Rock, 50, insteadOf: 100)); // That session wasn't counted.
        Assert.Equal(4, usual.Usual.Single().Choices);
    }

    [Fact]
    public void Only_the_last_twelve_choices_count()
    {
        var usual = Open();
        Use(usual, Vocals, Genre.Rock, 30, 30, 30);
        Use(usual, Bass, Genre.Rock, [.. Enumerable.Repeat(100, 12), .. Enumerable.Repeat(40, 12)]);
        Assert.Equal([("Clearer vocals", 30, 3), ("More bass", 40, 12)], usual.Usual.Select(u => (u.Change, u.Percent, u.Choices)));
    }

    [Fact]
    public void All_genres_fills_in_for_those_without_their_own()
    {
        var usual = Open();
        Use(usual, Bass, Genre.Rock, 60, 60, 60);
        Use(usual, Bass, Genre.Pop, 30, 30, 30);
        Assert.True(usual.SetScope(usual.Usual[0], LearningScope.AllGenres));
        Assert.Equal("More bass now starts at 60% in all genres.", usual.Notice?.Text);
        Assert.Equal((60, 30), (usual.StartFor(Bass, Genre.Jazz), usual.StartFor(Bass, Genre.Pop)));
        Assert.Equal(60, usual.StartFor(Bass, null));
        // Another genre takes over.
        Assert.True(usual.SetScope(usual.Usual.Single(u => u.Genre == Genre.Pop), LearningScope.AllGenres));
        Assert.Equal((30, 60), (usual.StartFor(Bass, Genre.Jazz), usual.StartFor(Bass, Genre.Rock)));
        Assert.Single(usual.Usual, u => u.Scope == LearningScope.AllGenres);
        Assert.True(usual.Undo());
        Assert.Equal(60, usual.StartFor(Bass, Genre.Jazz));
        Assert.False(usual.Undo());
    }

    [Fact]
    public void Off_keeps_it_without_using_it()
    {
        var usual = Open();
        Use(usual, Bass, Genre.Rock, 60, 60, 60);
        usual.SetEnabled(false);
        Use(usual, Bass, Genre.Rock, 10, 10, 10, 10);
        Assert.Null(usual.StartFor(Bass, Genre.Rock));
        usual.SetEnabled(true);
        Assert.Equal(60, usual.StartFor(Bass, Genre.Rock));
    }

    [Fact]
    public void Forgetting_one_or_all_can_be_undone_and_leaves_other_outputs()
    {
        var usual = Open();
        Use(usual, Bass, Genre.Rock, 60, 60, 60);
        Use(usual, Vocals, Genre.Rock, 80, 80, 80);
        usual.Select(Headphones, "Headphones");
        Use(usual, Bass, Genre.Rock, 20, 20, 20);
        Assert.True(usual.ForgetAll());
        usual.Select(Speakers, "Speakers");
        Assert.False(usual.Undo()); // It was about the other output.
        Assert.Equal(2, usual.Usual.Count);

        Assert.True(usual.Remove(usual.Usual.Single(u => u.Change == "More bass")));
        Assert.Equal("Forgot more bass in Rock.", usual.Notice?.Text);
        Assert.Equal("Clearer vocals", usual.Usual.Single().Change);
        Assert.True(usual.Undo());
        Assert.True(usual.ForgetAll());
        Assert.Empty(usual.Usual);
        Assert.True(usual.Undo());
        Assert.Equal(2, Open().Usual.Count);
        Assert.True(Open().Enabled);
    }

    [Theory]
    [InlineData("{ nonsense")]
    [InlineData("null")]
    [InlineData("""{ "Version": 2, "Enabled": true, "Outputs": {} }""")]
    [InlineData("""{ "Version": 1, "Enabled": true, "Outputs": { "11111111-1111-1111-1111-111111111111": { "Choices": [{ "Change": "More bass", "Genre": "Rock", "Percent": 900 }], "Everywhere": [] } } }""")]
    public void A_file_that_cannot_be_read_is_left_alone_until_the_user_starts_over(string text)
    {
        File.WriteAllText(FilePath, text);
        var usual = Open(on: false);
        Assert.False(usual.Readable || usual.Enabled || usual.CanOffer);
        Assert.False(usual.SetEnabled(true));
        Assert.True(usual.Used(Speakers, Bass, Genre.Rock, 50));
        Assert.Equal(text, File.ReadAllText(FilePath));
        Assert.True(usual.StartOver());
        Assert.True(usual.Readable);
        Assert.False(usual.Enabled || usual.CanOffer);
        Assert.True(Open().Enabled);
    }

    [Fact]
    public void A_failed_save_changes_nothing()
    {
        var usual = Open();
        Use(usual, Bass, Genre.Rock, 60, 60, 60);
        File.Delete(FilePath);
        Directory.CreateDirectory(FilePath);
        Assert.False(usual.Used(Speakers, Bass, Genre.Rock, 20));
        Assert.False(usual.Remove(usual.Usual.Single()));
        Assert.True(usual.Notice?.IsError);
        Assert.Equal((60, 3), (usual.Usual.Single().Percent, usual.Usual.Single().Choices));
    }
}
