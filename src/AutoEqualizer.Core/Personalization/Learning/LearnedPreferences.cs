namespace AutoEqualizer.Core.Personalization.Learning;

/// <summary>A tone and the genre whose edits taught it.</summary>
public readonly record struct LearnedTone(Genre Genre, Tone Tone);

/// <summary>Something the edits of a genre have in common, and the question about it: only here, or everywhere?</summary>
/// <param name="Output">The output it was learned on. An answer only counts there.</param>
/// <param name="Replaces">
/// Opposite "all genres" answers, which answering "all genres" replaces. One from this same genre means the listener changed
/// their mind, and either answer ends it.
/// </param>
public sealed record LearningSuggestion(Guid Output, Genre Genre, IReadOnlyList<Tone> Tones, IReadOnlyList<LearnedTone> Replaces)
{
    /// <summary>For example "You seem to enjoy more bass and less treble in Rock."</summary>
    public string Text =>
        $"You {(Replaces.Any(r => r.Genre == Genre) ? "now " : "")}seem to enjoy {ToneText.Describe(Tones)} in {Genre.DisplayName()}.";

    /// <summary>For example "Apply it to other genres too?", or what that would replace.</summary>
    public string Question
    {
        get
        {
            var one = Tones.Count == 1;
            if (Replaces.Count == 0) return $"Apply {(one ? "it" : "them")} to other genres too?";
            var current = ToneText.Describe(Replaces.Select(r => r.Tone));
            if (Replaces.All(r => r.Genre == Genre)) return $"Your other genres still get {current}. Change them too?";
            var sources = ToneText.Join(Replaces.Select(r => r.Genre.DisplayName()).Distinct());
            return $"Your other genres get {current}, learned from {sources}. Apply {(one ? "this" : "these")} instead?";
        }
    }
}

/// <summary>One line in Settings.</summary>
/// <param name="Confirmed">False if the user hasn't answered, or closed the question. It applies to its own genre anyway.</param>
/// <param name="ShiftDb">
/// The change on the band that moves most, before the calibration's limits: in its genre, or in the others if it applies to
/// all of them. Null if it isn't in use because the genre's newer edits say the opposite.
/// </param>
public sealed record LearnedPreference(Genre Genre, Tone Tone, LearningScope Scope, bool Confirmed, double? ShiftDb);

/// <summary>
/// What each output has learned from saved EQ edits. A preference stays in its genre until the user says it applies
/// to all of them. It never reads or changes the calibration, which lives in its own file. Made for one thread.
/// </summary>
/// <param name="folder">Where to keep one file per output.</param>
/// <param name="profileFolder">Where sound profiles are, to carry over "learn from saved presets". Only read, never written.</param>
public sealed class LearnedPreferences(string folder, string profileFolder)
{
    private Guid? _output;
    private LearningState _state = LearningState.Off;
    private LearningState? _undo;
    private bool _fromProfile;
    internal int SavedChanges => _state.Changes.Length;

    // The original profile is about to be rewritten or removed.
    // A separate file, even a damaged one, means that nothing is left to carry over.
    internal bool PreserveLegacy(Guid id) => File.Exists(FileFor(id)) || (IsCurrent(id) && (!_fromProfile || Store(_state)));
    private bool _readable = true;

    /// <summary>True if this output learns from edits and uses what it learned.</summary>
    public bool Enabled => _state.Enabled;

    /// <summary>True right after an answer, a dismissal or a removal, until anything else changes.</summary>
    public bool CanUndo => _undo is not null;

    /// <summary>False if the output's data can't be read. See <see cref="Select"/>.</summary>
    public bool Readable => _readable;

    private string FileFor(Guid output) => Path.Combine(folder, output.ToString("N") + ".json");

    /// <summary>
    /// Switches to another output, or to none. Returns false if its data can't be read: nothing is learned or applied
    /// then, and the file is left as it is unless the user chooses to forget everything.
    /// </summary>
    public bool Select(Guid? output)
    {
        if (output == Guid.Empty) output = null;
        if (_output == output && _readable) return true;
        (_output, _state, _undo, _readable) = (output, LearningState.Off, null, true);
        _fromProfile = false;
        if (output is not { } id) return true;
        try
        {
            var profile = Path.Combine(profileFolder, id.ToString("N") + ".json");
            bool separate = File.Exists(FileFor(id));
            var loaded = separate ? LearningState.FromJson(File.ReadAllText(FileFor(id)))
                : File.Exists(profile) ? LearningState.FromProfileFile(File.ReadAllText(profile))
                : LearningState.Off;
            _readable = loaded is not null;
            _state = loaded ?? LearningState.Off;
            _fromProfile = !separate && (_state.Enabled || _state.Changes.Length > 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _readable = false;
        }
        return _readable;
    }

    /// <summary>Switching off keeps everything learned but stops using it, adding to it and asking about it.</summary>
    public bool SetEnabled(Guid output, bool enabled) =>
        IsCurrent(output) && (_state.Enabled == enabled || Store(_state with { Enabled = enabled }));

    /// <summary>
    /// Call it once, after a preset was saved. Returns false only if the change couldn't be stored. An edit of a preset
    /// that belongs to no genre teaches nothing.
    /// </summary>
    /// <param name="output">The output that was in use when editing began.</param>
    /// <param name="suggestion">What to ask now, or null. It is only about the genre just edited.</param>
    public bool Record(Guid output, Genre? genre, IReadOnlyList<double> before, IReadOnlyList<double> after,
        out LearningSuggestion? suggestion)
    {
        suggestion = null;
        if (!IsCurrent(output) || !Enabled || genre is not { } edited || !Enum.IsDefined(edited)) return true;
        if (PreferenceDetector.Measure(before, after) is not { } delta) return true;
        if (!Store(_state.With(new SavedChange(edited, delta)))) return false;
        suggestion = SuggestionFor(edited);
        return true;
    }

    /// <summary>The open question about a genre, if there is one.</summary>
    public LearningSuggestion? SuggestionFor(Genre genre)
    {
        if (_output is not { } output || !Enabled) return null;
        var shift = Detected(genre);
        var tones = PreferenceDetector.Regions
            .Select(region => new Tone(region, PreferenceDetector.Direction(shift, region)))
            .Where(tone => tone.Direction != 0 && !IsSettled(genre, tone)).ToArray();
        if (tones.Length == 0) return null;
        var replaced = tones.Select(tone => Everywhere(tone.Region)).OfType<Decision>()
            .Select(d => new LearnedTone(d.Genre, new Tone(d.Region, d.Direction)));
        return new LearningSuggestion(output, genre, tones, [.. replaced]);
    }

    /// <summary>Everything learned on this output, for Settings.</summary>
    public IReadOnlyList<LearnedPreference> Preferences
    {
        get
        {
            var list = new List<LearnedPreference>();
            foreach (var genre in GenreInfo.All)
            {
                var detected = Detected(genre);
                foreach (var region in PreferenceDetector.Regions)
                {
                    var decision = DecisionFor(genre, region);
                    var direction = PreferenceDetector.Direction(detected, region);
                    if (decision is not null)
                    {
                        var used = InUse(decision, detected);
                        list.Add(new(genre, new(region, decision.Direction), decision.Scope, true, used is null ? null : Peak(used, region)));
                    }
                    if (direction != 0 && direction != decision?.Direction)
                        list.Add(new(genre, new(region, direction), LearningScope.ThisGenre, false, Peak(detected, region)));
                }
            }
            return list;
        }
    }

    /// <summary>Answers a question. Returns false if it is out of date, such as after switching outputs, or can't be stored.</summary>
    public bool Answer(LearningSuggestion suggestion, LearningScope scope)
    {
        if (!Enum.IsDefined(scope) || !IsOpen(suggestion)) return false;
        var shift = Detected(suggestion.Genre);
        return Store(suggestion.Tones.Aggregate(_state, (state, tone) => Decide(state, suggestion.Genre, tone.Region, scope, shift)), undoable: true);
    }

    /// <summary>Closes a question for good. The preference keeps applying to its own genre, and can be changed in Settings.</summary>
    public bool Dismiss(LearningSuggestion suggestion)
    {
        if (!IsOpen(suggestion)) return false;
        var dismissals = suggestion.Tones.Select(tone => new Dismissal(suggestion.Genre, tone.Region, tone.Direction));
        return Store(_state with { Dismissals = [.. _state.Dismissals, .. dismissals] }, undoable: true);
    }

    /// <summary>Changes where a preference applies, from Settings. The amount stays the one Settings shows.</summary>
    public bool SetScope(Guid output, LearnedPreference preference, LearningScope scope)
    {
        if (!IsCurrent(output) || !Enum.IsDefined(scope) || !IsListed(preference)) return false;
        var (genre, region) = (preference.Genre, preference.Tone.Region);
        var detected = Detected(genre);
        var shift = preference.Confirmed && DecisionFor(genre, region) is { } decision
            ? InUse(decision, detected) ?? decision.ShiftDb : detected;
        return Store(Decide(_state, genre, region, scope, shift), undoable: true);
    }

    /// <summary>
    /// Forgets one preference: the answer and what the edits said about it. If the genre also has the opposite one, that
    /// one stays as it is.
    /// </summary>
    public bool Remove(Guid output, LearnedPreference preference)
    {
        if (!IsCurrent(output) || !IsListed(preference)) return false;
        var (genre, tone) = (preference.Genre, preference.Tone);
        var opposite = Preferences.Any(p => p.Genre == genre && p.Tone == tone with { Direction = -tone.Direction });

        // With an opposite one, the confirmed one is only the answer: the edits speak for the other. The one not confirmed
        // is only the edits that go its way.
        var next = _state with
        {
            Dismissals = [.. _state.Dismissals.Where(d => d.Genre != genre || d.Region != tone.Region || opposite && d.Direction != tone.Direction)],
        };
        if (!opposite || preference.Confirmed)
            next = next with { Decisions = [.. next.Decisions.Where(d => d.Genre != genre || d.Region != tone.Region)] };
        if (!opposite || !preference.Confirmed)
            next = next with { Changes = [.. WithoutTone(next.Changes, genre, tone, bothWays: !opposite)] };
        return Store(next, undoable: true);
    }

    /// <summary>Forgets everything learned on this output. The calibration stays. It also clears a file that can't be read.</summary>
    public bool ForgetAll(Guid output)
    {
        if (_output != output) return false;
        if (!Store(LearningState.Off with { Enabled = Enabled }, undoable: _readable)) return false;
        _readable = true;
        return true;
    }

    /// <summary>Takes back the last answer, dismissal or removal.</summary>
    public bool Undo(Guid output) => IsCurrent(output) && _undo is { } previous && Store(previous);

    /// <summary>
    /// The learned change in dB per band for a genre. What the genre itself taught comes first; an "all genres"
    /// answer fills in the parts of the EQ it says nothing about. They are never added up.
    /// </summary>
    public double[] ShiftFor(Genre genre)
    {
        var shift = new double[EqBands.Count];
        if (!Enabled) return shift;
        var detected = Detected(genre);
        foreach (var region in PreferenceDetector.Regions)
        {
            var source = PreferenceDetector.Direction(detected, region) != 0 ? detected
                : (DecisionFor(genre, region) ?? Everywhere(region))?.ShiftDb;
            foreach (var band in Enumerable.Range(0, EqBands.Count).Take(PreferenceDetector.Bands(region)))
                shift[band] = source?[band] ?? 0;
        }
        return shift;
    }

    /// <summary>
    /// The calibration plus what was learned for a genre, within the limits of a sound profile. Use it for playback and
    /// never save it as a calibration. Only for bands the user left as shipped: the others already have their changes in them.
    /// </summary>
    /// <param name="calibration">Null if the output isn't calibrated.</param>
    public SoundProfile Apply(SoundProfile? calibration, Genre genre)
    {
        calibration ??= new SoundProfile(SoundProfile.CurrentVersion, new double[EqBands.Count]);
        var shift = ShiftFor(genre);
        if (shift.All(x => x == 0)) return calibration;

        // A band can be held back by a neighbor that hasn't moved yet, so go over them until they settle.
        var offsets = calibration.OffsetsDb.ToArray();
        var goals = offsets.Zip(shift, (offset, change) => offset + change).ToArray();
        for (var pass = 0; pass < offsets.Length; pass++)
            for (var i = 0; i < offsets.Length; i++)
            {
                double min = -SoundProfile.MaxOffset, max = SoundProfile.MaxOffset;
                foreach (var neighbor in new[] { i - 1, i + 1 }.Where(n => n >= 0 && n < offsets.Length))
                {
                    min = Math.Max(min, offsets[neighbor] - SoundProfile.MaxNeighborJump);
                    max = Math.Min(max, offsets[neighbor] + SoundProfile.MaxNeighborJump);
                }
                // A calibration may exceed the neighbor limit by a rounding error, which can cross these.
                if (min <= max) offsets[i] = Math.Clamp(goals[i], min, max);
            }
        return new SoundProfile(calibration.Version, offsets);
    }

    /// <summary>What a confirmed preference changes now, or null if the genre's newer edits say the opposite.</summary>
    private static double[]? InUse(Decision decision, double[] detected)
    {
        var direction = PreferenceDetector.Direction(detected, decision.Region);
        return decision.Scope == LearningScope.AllGenres || direction == 0 ? decision.ShiftDb
            : direction == decision.Direction ? detected : null;
    }

    /// <summary>The amount may have moved on since the list was shown. That doesn't make it another preference.</summary>
    private bool IsListed(LearnedPreference preference) =>
        Preferences.Any(p => p with { ShiftDb = preference.ShiftDb } == preference);

    private static IEnumerable<SavedChange> WithoutTone(IEnumerable<SavedChange> changes, Genre genre, Tone tone, bool bothWays)
    {
        var (start, length) = PreferenceDetector.Bands(tone.Region).GetOffsetAndLength(EqBands.Count);
        return changes
            .Select(c => c.Genre != genre ? c : c with { DeltaDb = c.DeltaDb.Select((x, i) => IsForgotten(x, i) ? 0 : x).ToArray() })
            .Where(c => c.DeltaDb.Any(x => x != 0));

        bool IsForgotten(double change, int band) =>
            band >= start && band < start + length && (bothWays || Math.Sign(change) == tone.Direction);
    }

    /// <summary>The band that moves most, among those that go the way the region goes.</summary>
    private static double Peak(double[] shift, ToneRegion region)
    {
        var direction = PreferenceDetector.Direction(shift, region);
        return shift.Take(PreferenceDetector.Bands(region)).MaxBy(x => x * direction);
    }

    private double[] Detected(Genre genre) =>
        PreferenceDetector.Shift(_state.Changes.Where(c => c.Genre == genre).Select(c => c.DeltaDb).ToArray());

    private Decision? DecisionFor(Genre genre, ToneRegion region) =>
        _state.Decisions.FirstOrDefault(d => d.Genre == genre && d.Region == region);

    private Decision? Everywhere(ToneRegion region) =>
        _state.Decisions.FirstOrDefault(d => d.Region == region && d.Scope == LearningScope.AllGenres);

    /// <summary>Answered or closed already, or the same thing already applies to every genre.</summary>
    private bool IsSettled(Genre genre, Tone tone) =>
        DecisionFor(genre, tone.Region)?.Direction == tone.Direction ||
        _state.Dismissals.Contains(new Dismissal(genre, tone.Region, tone.Direction)) ||
        Everywhere(tone.Region) is { } everywhere && everywhere.Genre != genre && everywhere.Direction == tone.Direction;

    /// <summary>One answer per genre and region, and one genre per region that speaks for all: the latest.</summary>
    private static LearningState Decide(LearningState state, Genre genre, ToneRegion region, LearningScope scope, double[] shift)
    {
        var others = state.Decisions.Where(d => d.Genre != genre || d.Region != region)
            .Select(d => scope == LearningScope.AllGenres && d.Region == region ? d with { Scope = LearningScope.ThisGenre } : d);
        return state with
        {
            Decisions = [.. others, new Decision(genre, region, scope, PreferenceDetector.Only(shift, region))],
            Dismissals = [.. state.Dismissals.Where(d => d.Genre != genre || d.Region != region)],
        };
    }

    private bool IsCurrent(Guid output) => _readable && _output == output;

    private bool IsOpen(LearningSuggestion suggestion) =>
        IsCurrent(suggestion.Output) && SuggestionFor(suggestion.Genre) is { } now && now.Tones.SequenceEqual(suggestion.Tones)
        && now.Replaces.SequenceEqual(suggestion.Replaces);

    /// <summary>Nothing changes in memory unless it is on disk.</summary>
    private bool Store(LearningState next, bool undoable = false)
    {
        if (_output is not { } output) return false;
        try
        {
            Directory.CreateDirectory(folder);
            if (SafeFileWriter.Write(FileFor(output), next.ToJson()) is not null) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        _fromProfile = false;
        (_undo, _state) = (undoable ? _state : null, next);
        return true;
    }
}
