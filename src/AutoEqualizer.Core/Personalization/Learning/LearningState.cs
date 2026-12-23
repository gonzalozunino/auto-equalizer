using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core.Personalization.Learning;

/// <summary>Where a learned preference applies.</summary>
public enum LearningScope
{
    ThisGenre,
    AllGenres,
}

/// <summary>One save: the genre whose preset was edited and the change per band. No preset name, song or audio.</summary>
internal sealed record SavedChange(Genre Genre, double[] DeltaDb);

/// <summary>An answer from the user. The shift is kept so the preference stays after the edits behind it are gone.</summary>
internal sealed record Decision(Genre Genre, ToneRegion Region, LearningScope Scope, double[] ShiftDb)
{
    [JsonIgnore]
    public int Direction => PreferenceDetector.Direction(ShiftDb, Region);
}

/// <summary>A question the user closed. It isn't asked again unless the preference turns around.</summary>
internal sealed record Dismissal(Genre Genre, ToneRegion Region, int Direction);

/// <summary>Everything learned on one output. It never changes: each step makes a new one, so undoing is going back to the last.</summary>
internal sealed record LearningState(int Version, bool Enabled, SavedChange[] Changes, Decision[] Decisions, Dismissal[] Dismissals)
{
    public const int CurrentVersion = 1;

    /// <summary>Edits kept per genre, so one that is edited a lot can't push out another.</summary>
    public const int Window = 12;

    public static LearningState Off { get; } = new(CurrentVersion, false, [], [], []);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null if the text isn't a state this version wrote or could have written.</summary>
    public static LearningState? FromJson(string text)
    {
        try
        {
            var state = JsonSerializer.Deserialize<LearningState>(text, Json);
            return state?.IsValid() == true ? state : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads "learn from saved presets" out of a sound profile file from before there were questions. Its edits become
    /// evidence, never decisions, because nobody was asked. Edits without a genre are left out: they can't belong to one.
    /// Anything invalid starts over switched off, as the app did when it read those files.
    /// </summary>
    public static LearningState FromProfileFile(string text)
    {
        try
        {
            if (JsonSerializer.Deserialize<ProfileFile>(text, Json) is not { } file) return Off;
            var history = file.History ?? [];
            if (history.Any(edit => edit is null || (edit.Source is { } genre && !Enum.IsDefined(genre)) || !IsDelta(edit.Delta))) return Off;
            var changes = history.Where(edit => edit!.Source is not null).Select(edit => new SavedChange(edit!.Source!.Value, edit.Delta!));
            return changes.Aggregate(Off with { Enabled = file.Learning }, (state, change) => state.With(change));
        }
        catch (JsonException)
        {
            return Off;
        }
    }

    public LearningState With(SavedChange change)
    {
        var excess = Changes.Count(c => c.Genre == change.Genre) + 1 - Window;
        var kept = Changes.Where(c => c.Genre != change.Genre || excess-- <= 0);
        return this with { Changes = [.. kept, change] };
    }

    private bool IsValid() =>
        Version == CurrentVersion && Changes is not null && Decisions is not null && Dismissals is not null &&
        Changes.All(c => c is not null && Enum.IsDefined(c.Genre) && IsDelta(c.DeltaDb)) &&
        Changes.GroupBy(c => c.Genre).All(genre => genre.Count() <= Window) &&
        Decisions.All(d => d is not null && Enum.IsDefined(d.Genre) && Enum.IsDefined(d.Region) && Enum.IsDefined(d.Scope) && IsShift(d)) &&
        Decisions.DistinctBy(d => (d.Genre, d.Region)).Count() == Decisions.Length &&
        Decisions.Where(d => d.Scope == LearningScope.AllGenres).GroupBy(d => d.Region).All(region => region.Count() == 1) &&
        Dismissals.All(d => d is not null && Enum.IsDefined(d.Genre) && Enum.IsDefined(d.Region) && d.Direction is 1 or -1);

    private static bool IsDelta(double[]? delta) =>
        delta?.Length == EqBands.Count && delta.All(x => x is >= -PreferenceDetector.MaxDelta and <= PreferenceDetector.MaxDelta);

    private static bool IsShift(Decision decision) =>
        decision.ShiftDb?.Length == EqBands.Count &&
        decision.ShiftDb.All(x => x is >= -PreferenceDetector.MaxShift and <= PreferenceDetector.MaxShift) &&
        decision.Direction != 0 && decision.ShiftDb.SequenceEqual(PreferenceDetector.Only(decision.ShiftDb, decision.Region));

    /// <summary>The two fields that matter here, out of everything in a sound profile file.</summary>
    private sealed record ProfileFile(bool Learning = false, ProfileEdit?[]? History = null);

    private sealed record ProfileEdit(Genre? Source = null, double[]? Delta = null);
}
