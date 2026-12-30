namespace AutoEqualizer.Core.Listening;

/// <summary>What the user preferred in one round, once the letters are known.</summary>
public enum BlindAnswer
{
    /// <summary>The sound with the change.</summary>
    Change,
    /// <summary>The sound without it.</summary>
    Original,
    CantTell,
}

public enum Verdict
{
    /// <summary>It goes on.</summary>
    Open,
    Change,
    Original,
    /// <summary>The user couldn't tell them apart several times in a row.</summary>
    NoDifference,
    /// <summary>Neither side can win anymore.</summary>
    NoPreference,
}

/// <summary>
/// When a blind comparison has enough to decide. The rules are fixed beforehand and the score is shown only at the end:
/// stopping when it looks good would let chance win more often.
/// </summary>
public abstract class BlindRules
{
    /// <summary>To recommend something the user can hear and take back: 6 of 6. From 3 rounds to 6.</summary>
    public static BlindRules Recommend { get; } = new Unanimous();

    /// <summary>To let the app decide by itself in other songs: 6 of the first 6, or else 9 of 10. Up to 10 rounds.</summary>
    public static BlindRules Automate { get; } = new Majority();

    /// <summary>The rounds that decide if every answer goes the same way.</summary>
    public const int Sure = 6;
    /// <summary>No comparison is longer than this.</summary>
    public const int Longest = 10;
    /// <summary>This many "Can't tell" in a row end it.</summary>
    public const int Alike = 3;

    /// <summary>The rounds it can take.</summary>
    public abstract int Most { get; }

    /// <summary>Guessing every round makes a given side win about one time in this many.</summary>
    public abstract int OneIn { get; }

    /// <summary>The verdict after exactly these answers.</summary>
    protected abstract Verdict Decide(int change, int original, int done);

    public Verdict Of(IReadOnlyList<BlindAnswer> answers)
    {
        int change = 0, original = 0, alike = 0;
        for (var done = 1; done <= answers.Count; done++)
        {
            var answer = answers[done - 1];
            if (answer == BlindAnswer.Change) change++;
            else if (answer == BlindAnswer.Original) original++;
            alike = answer == BlindAnswer.CantTell ? alike + 1 : 0;
            if (alike == Alike) return Verdict.NoDifference;
            var verdict = Decide(change, original, done);
            // After a "Can't tell", the next answers can still show that there's no difference to hear.
            if (verdict == Verdict.NoPreference && alike > 0 && done < Most) continue;
            if (verdict != Verdict.Open) return verdict;
        }
        return Verdict.Open;
    }

    private sealed class Unanimous : BlindRules
    {
        private const int Fewest = 3;

        public override int Most => Sure;
        public override int OneIn => 64;

        protected override Verdict Decide(int change, int original, int done) =>
            change == Sure ? Verdict.Change
            : original == Sure ? Verdict.Original
            : done >= Fewest && change < done && original < done ? Verdict.NoPreference
            : Verdict.Open;
    }

    private sealed class Majority : BlindRules
    {
        private const int Enough = 9;

        public override int Most => Longest;
        public override int OneIn => 47;

        protected override Verdict Decide(int change, int original, int done) =>
            Wins(change, done) ? Verdict.Change
            : Wins(original, done) ? Verdict.Original
            : done - change > Most - Enough && done - original > Most - Enough ? Verdict.NoPreference
            : Verdict.Open;

        private bool Wins(int votes, int done) => (done == Sure && votes == Sure) || (done == Most && votes >= Enough);
    }
}

/// <summary>The answers so far to a blind comparison between a sound with a change and the same sound without it.</summary>
public sealed record BlindTest(IReadOnlyList<BlindAnswer> Answers, BlindRules Rules)
{
    public int Done => Answers.Count;
    public Verdict Verdict { get; } = Rules.Of(Answers);
    public bool IsOver => Verdict != Verdict.Open;
    public bool Passed => Verdict == Verdict.Change;

    /// <summary>"Can't tell" isn't a win for any side.</summary>
    public int Won => Answers.Count(a => a == BlindAnswer.Change);
    public int Lost => Answers.Count(a => a == BlindAnswer.Original);
}

/// <summary>One round: which letter has the change.</summary>
public sealed class BlindRound(bool changeIsA)
{
    public BlindRound(Random random) : this(random.Next(2) == 0) { }

    public bool HasChange(bool a) => a == changeIsA;

    /// <param name="a">The letter that sounded better, or null if the user can't tell.</param>
    public BlindAnswer Answer(bool? a) =>
        a is not { } letter ? BlindAnswer.CantTell : HasChange(letter) ? BlindAnswer.Change : BlindAnswer.Original;
}

/// <summary>
/// Keeps the blind tests on this PC, so one can go on another day. Only these: what My Sound learns from and the choices made
/// for a song have their own files, so one kind of answer never counts as another. If a change can't be saved, it throws and nothing changes.
/// </summary>
public sealed class BlindTests
{
    /// <summary>The test of easing the preset.</summary>
    public const string Easing = "easing";

    /// <summary>The oldest make room for new ones.</summary>
    private const int Limit = 50;

    private readonly string? _path;
    private List<Entry> _tests = [];
    /// <summary>Songs that count but must not be written: the user doesn't want the app to remember songs.</summary>
    private readonly Dictionary<string, HashSet<string>> _unwritten = [];

    public BlindTests(string? path = null)
    {
        _path = path;
        if (path is null) return;
        foreach (var data in JsonFile.Load<List<Data?>>(path) ?? [])
            if (data?.Read() is { } entry && _tests.All(t => t.Of != entry.Of)) _tests.Add(entry);
    }

    public BlindTest For(string of) => new(Find(of)?.Answers ?? [], RulesFor(of));

    private static BlindRules RulesFor(string of) => of == Easing ? BlindRules.Automate : BlindRules.Recommend;

    /// <summary>The change won the last test that was finished.</summary>
    public bool Passed(string of) => Find(of)?.Passed == true;

    /// <summary>The song already had its round in this test.</summary>
    public bool Has(string of, string song) =>
        Find(of)?.Songs.Contains(song) == true || (_unwritten.TryGetValue(of, out var songs) && songs.Contains(song));

    /// <param name="song">The song of the round, if each one gets only one.</param>
    /// <param name="write">The song's name may be kept on this PC.</param>
    public void Add(string of, BlindAnswer answer, string? song = null, bool write = false)
    {
        var entry = Find(of) ?? new Entry(of, [], [], false);
        if (For(of).IsOver) return;
        var answers = entry.Answers.Append(answer).ToArray();
        var test = new BlindTest(answers, RulesFor(of));
        Save(entry with
        {
            Answers = answers,
            Songs = song is not null && write ? [.. entry.Songs, song] : entry.Songs,
            Passed = test.IsOver ? test.Passed : entry.Passed,
        });
        if (song is not null && !write) Unwritten(of).Add(song);
    }

    /// <summary>Starts over. What the last one proved stays until the new one ends.</summary>
    public void Restart(string of)
    {
        if (Find(of) is not { } entry) return;
        Save(entry with { Answers = [], Songs = [] });
        _unwritten.Remove(of);
    }

    /// <summary>Deletes the names of the songs, not the answers. Until the app closes, they still don't get another round.</summary>
    public void ForgetSongs()
    {
        var named = _tests.Where(t => t.Songs.Count > 0).ToList();
        if (named.Count == 0) return;
        Save(_tests.Select(t => t with { Songs = [] }).ToList());
        foreach (var test in named) Unwritten(test.Of).UnionWith(test.Songs);
    }

    private Entry? Find(string of) => _tests.Find(t => t.Of == of);

    private HashSet<string> Unwritten(string of) =>
        _unwritten.TryGetValue(of, out var songs) ? songs : _unwritten[of] = [];

    private void Save(Entry entry)
    {
        var tests = _tests.Where(t => t.Of != entry.Of).Append(entry).ToList();
        // The one about easing decides if the app may do it by itself, so it always stays.
        while (tests.Count > Limit) tests.RemoveAt(tests.FindIndex(t => t.Of != Easing));
        Save(tests);
    }

    private void Save(List<Entry> tests)
    {
        if (_path is not null) JsonFile.Save(_path, tests.Select(Data.From).ToList());
        _tests = tests;
    }

    private sealed record Entry(string Of, IReadOnlyList<BlindAnswer> Answers, IReadOnlyList<string> Songs, bool Passed);

    private sealed record Data(string? Of, string?[]? Answers, string?[]? Songs, bool Passed)
    {
        public static Data From(Entry entry) =>
            new(entry.Of, [.. entry.Answers.Select(a => a.ToString())], [.. entry.Songs], entry.Passed);

        /// <summary>Null if the file was damaged or edited into something that can't be used.</summary>
        public Entry? Read()
        {
            if (string.IsNullOrEmpty(Of) || Answers is not { Length: <= BlindRules.Longest }) return null;
            var answers = new List<BlindAnswer>();
            foreach (var text in Answers)
            {
                if (!Enum.TryParse<BlindAnswer>(text, out var answer) || !Enum.IsDefined(answer)) return null;
                answers.Add(answer);
            }
            var test = new BlindTest(answers, RulesFor(Of));
            return new Entry(Of, answers, [.. (Songs ?? []).OfType<string>().Take(BlindRules.Longest)], test.IsOver ? test.Passed : Passed);
        }
    }
}
