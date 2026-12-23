namespace AutoEqualizer.Core.Personalization.Learning;

/// <summary>What just happened, in words. Undo is offered only while it can still be undone.</summary>
public sealed record LearningNotice(string Text, bool CanUndo = false, bool IsError = false);

/// <summary>
/// What the learning card and the Settings section show, and what their buttons do. The host tells it about the output and
/// about saved presets, and plays the result: it never touches the sound itself. Use it from one thread.
/// </summary>
public sealed class LearningModel(LearnedPreferences learned)
{
    private Guid? _output;
    private Genre? _undoGenre; // Whose question comes back with Undo. Null if the last change was made in Settings.

    /// <summary>Something to show changed.</summary>
    public event EventHandler? Changed;

    /// <summary>What is learned may sound different now: apply <see cref="LearnedPreferences.Apply"/> again.</summary>
    public event EventHandler? SoundChanged;

    public bool HasOutput => _output is not null;

    /// <summary>The speakers or headphones in use, as shown to the user.</summary>
    public string OutputName { get; private set; } = "";

    /// <summary>False if what was learned on this output can't be read.</summary>
    public bool Readable => learned.Readable;

    public bool Enabled => learned.Enabled;

    public IReadOnlyList<LearnedPreference> Preferences => learned.Preferences;

    /// <summary>The question on the card, if any.</summary>
    public LearningSuggestion? Suggestion { get; private set; }

    /// <summary>What happened after pressing something on the card.</summary>
    public LearningNotice? CardNotice { get; private set; }

    /// <summary>What happened after pressing something in Settings.</summary>
    public LearningNotice? SettingsNotice { get; private set; }

    // ---- For the host ----

    /// <summary>
    /// Call it at start and whenever the output or its name changes. Null means there is no output.
    /// </summary>
    public void Select(Guid? output, string name)
    {
        if (output == Guid.Empty) output = null;
        var same = output == _output;
        var couldRead = Readable;
        learned.Select(output);
        (_output, OutputName) = (output, name);
        if (!same) ClearCard();
        if (!same || couldRead != Readable) SettingsNotice = null;
        Update(sound: !same || couldRead != Readable);
    }

    /// <summary>Call it once after a preset was saved. The question, if there is one, shows up on the card.</summary>
    /// <param name="output">The output that was in use when editing began.</param>
    /// <param name="genre">Null for a preset that belongs to no genre.</param>
    /// <returns>False if it couldn't be stored. The preset itself is saved, so there is no need to tell the user.</returns>
    public bool PresetSaved(Guid output, Genre? genre, IReadOnlyList<double> before, IReadOnlyList<double> after)
    {
        var old = genre is { } edited ? learned.ShiftFor(edited) : [];
        var stored = learned.Record(output, genre, before, after, out var suggestion);
        ClearCard();
        SettingsNotice = null;
        Suggestion = suggestion;
        Update(sound: genre is { } now && !learned.ShiftFor(now).SequenceEqual(old));
        return stored;
    }

    /// <summary>Takes the card away without answering, for example when another song starts. The question comes back with the next save.</summary>
    public void Hide()
    {
        if (Suggestion is null && CardNotice is null) return;
        ClearCard();
        Update(sound: false);
    }

    // ---- For the card ----

    public void Answer(LearningScope scope)
    {
        if (Suggestion is not { } asked) return;
        CloseCard(learned.Answer(asked, scope), Report(asked.Tones, asked.Genre, scope));
    }

    /// <summary>Closes the question for good.</summary>
    public void Dismiss()
    {
        if (Suggestion is not { } asked) return;
        CloseCard(learned.Dismiss(asked), $"OK, only in {asked.Genre.DisplayName()} for now. You can change it in Settings.");
    }

    // ---- For Settings ----

    public void SetEnabled(bool enabled)
    {
        if (_output is not { } output || enabled == Enabled) return;
        AfterSettings(learned.SetEnabled(output, enabled), null);
    }

    public void SetScope(LearnedPreference preference, LearningScope scope)
    {
        if (_output is not { } output || preference.Confirmed && preference.Scope == scope) return;
        AfterSettings(learned.SetScope(output, preference, scope), Report([preference.Tone], preference.Genre, scope));
    }

    public void Remove(LearnedPreference preference)
    {
        if (_output is not { } output) return;
        AfterSettings(learned.Remove(output, preference.Genre, preference.Tone.Region),
            $"Forgot {ToneText.Describe(preference.Tone)} in {preference.Genre.DisplayName()}.");
    }

    /// <summary>Reads data again that couldn't be read.</summary>
    public void Retry()
    {
        Select(_output, OutputName);
        if (Readable) return;
        SettingsNotice = new LearningNotice("It still can't be read.", IsError: true);
        Update(sound: false);
    }

    /// <summary>Forgets everything learned on this output, also when it can't be read. Only the latter can't be undone.</summary>
    public void ForgetAll()
    {
        if (_output is not { } output) return;
        AfterSettings(learned.ForgetAll(output), $"Forgot everything learned on {OutputName}.");
    }

    // ---- For both ----

    /// <summary>Takes back what the last notice says. If that was an answer on the card, the question returns.</summary>
    public void Undo()
    {
        if (_output is not { } output || !learned.CanUndo) return;
        var genre = _undoGenre;
        if (!learned.Undo(output))
        {
            var failed = new LearningNotice("Couldn't undo it. Try again.", CanUndo: true, IsError: true);
            if (genre is null) SettingsNotice = failed;
            else CardNotice = failed;
            Update(sound: false);
            return;
        }
        ClearCard();
        SettingsNotice = null;
        if (genre is { } asked) Suggestion = learned.SuggestionFor(asked);
        Update(sound: true);
    }

    private void CloseCard(bool done, string text)
    {
        if (!done)
        {
            CardNotice = new LearningNotice("Couldn't save your answer. Try again.", IsError: true);
            Update(sound: false);
            return;
        }
        _undoGenre = Suggestion?.Genre;
        (Suggestion, CardNotice, SettingsNotice) = (null, new LearningNotice(text, learned.CanUndo), null);
        Update(sound: true);
    }

    private void AfterSettings(bool done, string? text)
    {
        if (!done)
        {
            SettingsNotice = new LearningNotice("Couldn't save the change. Try again.", IsError: true);
            Update(sound: false);
            return;
        }
        _undoGenre = null;
        CardNotice = null;
        // The question may have been answered here.
        if (Suggestion is { } open) Suggestion = learned.SuggestionFor(open.Genre);
        SettingsNotice = text is null ? null : new LearningNotice(text, learned.CanUndo);
        Update(sound: true);
    }

    private void ClearCard() => (Suggestion, CardNotice, _undoGenre) = (null, null, null);

    private void Update(bool sound)
    {
        Changed?.Invoke(this, EventArgs.Empty);
        if (sound) SoundChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string Report(IReadOnlyList<Tone> tones, Genre genre, LearningScope scope)
    {
        var one = tones.Count == 1;
        var text = ToneText.Capital(ToneText.Describe(tones));
        return scope == LearningScope.AllGenres ? $"{text} now {(one ? "applies" : "apply")} to all genres."
            : $"{text} {(one ? "stays" : "stay")} in {genre.DisplayName()} only.";
    }
}
