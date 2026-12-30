using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core.Personalization.Learning;

/// <summary>One line in Settings: how strong the user usually takes a change.</summary>
/// <param name="Change">What Sound Assistant calls it, such as "More bass".</param>
/// <param name="Genre">The genre it was learned in.</param>
/// <param name="Percent">Where the intensity starts, from 10 to 100.</param>
/// <param name="Choices">How many choices it comes from.</param>
public sealed record UsualStrength(string Change, Genre Genre, LearningScope Scope, int Percent, int Choices);

/// <summary>
/// How strong the user usually takes each change that Sound Assistant suggests, per genre and output, so the next suggestion
/// starts there. It changes no preset and no calibration. Nothing is learned until the user turns it on. Use it from one thread.
/// </summary>
/// <param name="path">The one file with everything.</param>
public sealed class UsualStrengths(string path)
{
    /// <summary>Choices of the same change in the same genre before it's used.</summary>
    public const int MinChoices = 3;

    /// <summary>Choices kept for each change and genre. Tastes move, so the oldest go.</summary>
    internal const int Window = 12;

    private const int CurrentVersion = 1, Lowest = 10, Step = 5;

    /// <param name="Percent">What was used, or half of what was turned down.</param>
    private sealed record Choice(string Change, Genre Genre, int Percent);

    private sealed record Everywhere(string Change, Genre Genre);

    private sealed record Learned(Choice[] Choices, Everywhere[] Everywhere)
    {
        public static readonly Learned Nothing = new([], []);
    }

    /// <param name="Enabled">Null until the user answers.</param>
    private sealed record State(int Version, bool? Enabled, Dictionary<Guid, Learned> Outputs);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static State New => new(CurrentVersion, null, []);

    private State? _state = Load(path); // Null if it can't be read.
    private Learned? _undo;

    /// <summary>Something to show changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The output in use, or null.</summary>
    public Guid? Output { get; private set; }

    public string OutputName { get; private set; } = "";

    /// <summary>False if the file can't be read. Nothing is learned or used then, and the file is left alone.</summary>
    public bool Readable => _state is not null;

    public bool Enabled => _state?.Enabled == true;

    /// <summary>The user hasn't turned it on or said no yet.</summary>
    public bool CanOffer => Output is not null && _state is { Enabled: null };

    /// <summary>What just happened in Settings.</summary>
    public LearningNotice? Notice { get; private set; }

    private Learned Here => Output is { } output && _state?.Outputs.GetValueOrDefault(output) is { } learned ? learned : Learned.Nothing;

    /// <summary>Call it at start and whenever the output or its name changes.</summary>
    public void Select(Guid? output, string name)
    {
        if (output == Guid.Empty) output = null;
        _state ??= Load(path);
        if (output != Output) (_undo, Notice) = (null, null);
        (Output, OutputName) = (output, name);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Off keeps what was learned, but doesn't use it or add to it. Also how the user says no to the offer.</summary>
    public bool SetEnabled(bool enabled)
    {
        if (_state is not { } state) return false;
        return state.Enabled == enabled || Finish(Store(state with { Enabled = enabled }), null);
    }

    /// <summary>What was learned on this output, also while it's off.</summary>
    public IReadOnlyList<UsualStrength> Usual =>
        [.. Here.Choices.GroupBy(c => (c.Change, c.Genre)).Where(g => g.Count() >= MinChoices)
            .Select(g => new UsualStrength(g.Key.Change, g.Key.Genre,
                Here.Everywhere.Contains(new(g.Key.Change, g.Key.Genre)) ? LearningScope.AllGenres : LearningScope.ThisGenre, Middle(g), g.Count()))
            .OrderBy(u => u.Change, StringComparer.Ordinal).ThenBy(u => u.Genre)];

    /// <summary>
    /// Where the intensity of a suggestion starts, in percent, or null if nothing was learned about it. With several changes
    /// it's halfway between them, and one that nothing is known about counts as 100. A moment isn't a taste, so it has none.
    /// </summary>
    public int? StartFor(SoundSuggestion suggestion, Genre? genre)
    {
        if (!Enabled || suggestion.Moment is not null) return null;
        var usual = Usual;
        var starts = suggestion.Changes.Select(change =>
            (usual.FirstOrDefault(u => u.Change == change && u.Genre == genre)
             ?? usual.FirstOrDefault(u => u.Change == change && u.Scope == LearningScope.AllGenres))?.Percent).ToArray();
        return starts.All(s => s is null) ? null : Rounded(starts.Average(s => s ?? 100));
    }

    /// <summary>True if a choice about it teaches something: one change, not a moment, on music with a genre.</summary>
    public static bool Teaches(SoundSuggestion suggestion, Genre? genre) =>
        suggestion.Moment is null && suggestion.Changes.Count == 1 && genre is { } known && known != Genre.Flat && Enum.IsDefined(known);

    /// <summary>The user kept a suggestion for the session.</summary>
    /// <param name="output">The output that was in use when it was suggested.</param>
    /// <param name="percent">The intensity it was kept with.</param>
    /// <param name="insteadOf">The intensity it had, if this only adjusts the session in use. It's one choice, not two.</param>
    /// <returns>False only if it couldn't be stored.</returns>
    public bool Used(Guid? output, SoundSuggestion suggestion, Genre? genre, int percent, int? insteadOf = null) =>
        percent <= 0 || Add(output, suggestion, genre, percent, insteadOf);

    /// <summary>The user preferred the sound without it, not knowing which was which, and didn't use it. Counts as wanting half.</summary>
    public bool TurnedDown(Guid? output, SoundSuggestion suggestion, Genre? genre, int percent) =>
        percent <= 0 || Add(output, suggestion, genre, percent / 2, null);

    private bool Add(Guid? output, SoundSuggestion suggestion, Genre? genre, int percent, int? insteadOf)
    {
        if (!Enabled || Output is null || output != Output || !Teaches(suggestion, genre)) return true;
        var choice = new Choice(suggestion.Changes[0], genre!.Value, Math.Clamp(percent, 0, 100));
        var choices = Here.Choices.ToList();
        var last = choices.FindLastIndex(c => c.Change == choice.Change && c.Genre == choice.Genre);
        if (last >= 0 && choices[last].Percent == insteadOf) choices.RemoveAt(last);
        choices.Add(choice);
        if (choices.Count(c => c.Change == choice.Change && c.Genre == choice.Genre) > Window)
            choices.RemoveAt(choices.FindIndex(c => c.Change == choice.Change && c.Genre == choice.Genre));
        if (!Store(Here with { Choices = [.. choices] })) return false;
        (_undo, Notice) = (null, null);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    // ---- For Settings ----

    /// <summary>One genre at a time speaks for all of them about each change: the latest.</summary>
    public bool SetScope(UsualStrength usual, LearningScope scope)
    {
        if (!IsListed(usual) || usual.Scope == scope) return false;
        var others = Here.Everywhere.Where(e => e.Change != usual.Change);
        return Change(Here with { Everywhere = scope == LearningScope.AllGenres ? [.. others, new(usual.Change, usual.Genre)] : [.. others] },
            scope == LearningScope.AllGenres ? $"{usual.Change} now starts at {usual.Percent}% in all genres."
                : $"{usual.Change} starts at {usual.Percent}% only in {usual.Genre.DisplayName()}.");
    }

    public bool Remove(UsualStrength usual) => IsListed(usual) && Change(new Learned(
        [.. Here.Choices.Where(c => c.Change != usual.Change || c.Genre != usual.Genre)],
        [.. Here.Everywhere.Where(e => e.Change != usual.Change || e.Genre != usual.Genre)]),
        $"Forgot {usual.Change.ToLowerInvariant()} in {usual.Genre.DisplayName()}.");

    /// <summary>Forgets what was learned on this output, also what isn't enough to be used yet.</summary>
    public bool ForgetAll() => Output is not null && Change(Learned.Nothing, $"Forgot everything learned on {OutputName}.");

    /// <summary>True if there is something to forget.</summary>
    public bool HasChoices => Here.Choices.Length > 0;

    /// <summary>Takes back what the last notice says.</summary>
    public bool Undo() => _undo is { } previous && Finish(Store(previous), null, "Couldn't undo it. Try again.");

    /// <summary>Erases a file that can't be read, on every output. If it can be read by now, it's used instead.</summary>
    public bool StartOver()
    {
        if (_state is not null) return false;
        _state = Load(path);
        return Finish(_state is not null || Store(New with { Enabled = false }), null);
    }

    private bool IsListed(UsualStrength usual) => Usual.Contains(usual);

    private bool Change(Learned next, string notice)
    {
        var previous = Here;
        if (!Store(next)) return Finish(false, null);
        _undo = previous;
        Notice = new LearningNotice(notice, CanUndo: true);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool Finish(bool done, LearningNotice? notice, string failed = "Couldn't save the change. Try again.")
    {
        if (done) _undo = null;
        Notice = done ? notice : new LearningNotice(failed, CanUndo: _undo is not null, IsError: true);
        Changed?.Invoke(this, EventArgs.Empty);
        return done;
    }

    /// <summary>The middle one, so a single odd choice doesn't move it.</summary>
    private static int Middle(IEnumerable<Choice> choices)
    {
        var sorted = choices.Select(c => c.Percent).Order().ToArray();
        return Rounded((sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2.0);
    }

    private static int Rounded(double percent) =>
        Math.Clamp((int)Math.Round(percent / Step, MidpointRounding.AwayFromZero) * Step, Lowest, 100);

    private bool Store(Learned next)
    {
        if (_state is not { } state || Output is not { } output) return false;
        var outputs = new Dictionary<Guid, Learned>(state.Outputs);
        if (next.Choices.Length == 0) outputs.Remove(output);
        else outputs[output] = next;
        return Store(state with { Outputs = outputs });
    }

    /// <summary>Nothing changes in memory unless it is on disk.</summary>
    private bool Store(State next)
    {
        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            if (SafeFileWriter.Write(path, JsonSerializer.Serialize(next, Json)) is not null) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        _state = next;
        return true;
    }

    private static State? Load(string path)
    {
        try
        {
            var state = JsonSerializer.Deserialize<State>(File.ReadAllText(path), Json);
            return IsValid(state) ? state : null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return New;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool IsValid(State? state) => state is { Version: CurrentVersion, Outputs: not null } && state.Outputs.Values.All(learned =>
        learned is { Choices: not null, Everywhere: not null } &&
        learned.Choices.All(c => c is { Change: not null, Percent: >= 0 and <= 100 } && Enum.IsDefined(c.Genre)) &&
        learned.Everywhere.All(e => e is { Change: not null } && Enum.IsDefined(e.Genre)) &&
        learned.Everywhere.DistinctBy(e => e.Change).Count() == learned.Everywhere.Length);
}
