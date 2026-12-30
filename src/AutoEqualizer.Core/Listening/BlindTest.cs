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

/// <summary>The answers so far to a blind comparison between a sound with a change and the same sound without it.</summary>
public sealed record BlindTest(IReadOnlyList<BlindAnswer> Answers)
{
    /// <summary>
    /// Fixed beforehand, with the result shown only at the end: stopping when it looks good would let chance win more often.
    /// </summary>
    public const int Rounds = 20;

    /// <summary>The rounds that one side has to win. Guessing gets this far about 1 time in 48.</summary>
    public const int Needed = 15;

    public static BlindTest Empty { get; } = new([]);

    public int Done => Answers.Count;
    public bool IsOver => Done >= Rounds;

    /// <summary>"Can't tell" isn't a win for any side.</summary>
    public int Won => Answers.Count(a => a == BlindAnswer.Change);
    public int Lost => Answers.Count(a => a == BlindAnswer.Original);

    public bool Passed => IsOver && Won >= Needed;

    /// <summary>Guessing every round wins this many or more only one time in this many, rounded to two figures.</summary>
    public static int OneIn(int wins)
    {
        double ways = 1, total = 0;
        for (var k = 0; k <= Rounds; k++)
        {
            if (k >= wins) total += ways;
            ways = ways * (Rounds - k) / (k + 1);
        }
        var odds = Math.Pow(2, Rounds) / total;
        var step = Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(odds)) - 1));
        return (int)(Math.Round(odds / step) * step);
    }
}

/// <summary>One round: which letter has the change, and what the user has listened to.</summary>
public sealed class BlindRound(bool changeIsA)
{
    private bool _heardA, _heardB;

    public BlindRound(Random random) : this(random.Next(2) == 0) { }

    public bool CanAnswer => _heardA && _heardB;

    public bool Heard(bool a) => a ? _heardA : _heardB;

    public bool HasChange(bool a) => a == changeIsA;

    /// <summary>The user listened to one letter.</summary>
    public void Listen(bool a)
    {
        if (a) _heardA = true;
        else _heardB = true;
    }

    /// <param name="a">The letter that sounded better, or null if the user can't tell.</param>
    public BlindAnswer Answer(bool? a) =>
        a is not { } letter ? BlindAnswer.CantTell : HasChange(letter) ? BlindAnswer.Change : BlindAnswer.Original;
}

/// <summary>
/// Keeps the blind tests on this PC, so one can go on another day. If a change can't be saved, it throws and nothing changes.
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

    public BlindTest For(string of) => new(Find(of)?.Answers ?? []);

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
        if (entry.Answers.Count >= BlindTest.Rounds) return;
        var answers = entry.Answers.Append(answer).ToArray();
        var test = new BlindTest(answers);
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
            if (string.IsNullOrEmpty(Of) || Answers is not { Length: <= BlindTest.Rounds }) return null;
            var answers = new List<BlindAnswer>();
            foreach (var text in Answers)
            {
                if (!Enum.TryParse<BlindAnswer>(text, out var answer) || !Enum.IsDefined(answer)) return null;
                answers.Add(answer);
            }
            var test = new BlindTest(answers);
            return new Entry(Of, answers, [.. (Songs ?? []).OfType<string>().Take(BlindTest.Rounds)], test.IsOver ? test.Passed : Passed);
        }
    }
}
