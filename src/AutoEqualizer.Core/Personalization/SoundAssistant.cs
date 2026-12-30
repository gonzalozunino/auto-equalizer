using System.Text.RegularExpressions;

namespace AutoEqualizer.Core.Personalization;

public sealed class SoundSuggestion
{
    internal SoundSuggestion(string[] changes, double[] offsets, string? moment = null)
    {
        Moment = moment;
        Changes = Array.AsReadOnly(changes);
        Offsets = Array.AsReadOnly(offsets);
    }

    /// <summary>What it changes, such as "More bass".</summary>
    public IReadOnlyList<string> Changes { get; }

    public string Description => string.Join("  ·  ", Changes);

    /// <summary>What the listener is doing ("Dinner with friends"), or null for a request about the sound alone.</summary>
    public string? Moment { get; }
    public IReadOnlyList<double> Offsets { get; }

    public double[] Apply(IReadOnlyList<double> basis, double intensity)
    {
        if (basis.Count != EqBands.Count || basis.Any(x => !double.IsFinite(x)))
            throw new ArgumentException("Expected ten finite gains.", nameof(basis));
        if (!(intensity >= 0 && intensity <= 1)) throw new ArgumentOutOfRangeException(nameof(intensity));
        return basis.Select((db, i) => Math.Clamp(Math.Round(db + Offsets[i] * intensity, 1,
            MidpointRounding.AwayFromZero), EqPreset.MinGain, EqPreset.MaxGain)).ToArray();
    }
}

/// <summary>English phrase index with a local semantic fallback.
/// Unknown or contradictory clauses reject the whole suggestion rather than applying half a request.</summary>
public static class SoundAssistant
{
    private sealed record Intent(string Label, double[] Curve, string Examples);
    private static readonly Intent[] Intents =
    [
        new("More bass", [2,2,1.5,0.5,0,0,0,0,0,0],
            "more bass|deeper bass|deep bass|bass boost|boost bass|bass up|punchier bass|stronger bass|increase bass|heavier bass|fuller bass|richer bass|turn up bass"),
        new("Less bass", [-2,-2,-1.5,-0.5,0,0,0,0,0,0],
            "less bass|bass down|reduce bass|too much bass|softer bass|lower bass|turn down bass|cut bass|less boomy"),
        new("Clearer vocals", [0,0,-0.5,-1,0,1,2,1,0,0],
            "clearer vocals|clear vocals|clean vocals|more clear vocals|more vocal clarity|vocals clearer|vocals cleaner|vocals up|" +
            "more vocals|better vocals|improve vocals|enhance vocals|vocal clarity|better clarity vocals|bring out vocals|" +
            "more presence|boost vocals|louder vocals|cleaner vocals|crisper vocals|sharper vocals|vocals stand out|" +
            "vocals up front|vocals more prominent|clean up vocals|crisp vocals|vocals more clear|clear up vocals|vocals louder|" +
            "better vocal clarity|closer vocals|bring vocals forward|clearer lyrics|cleaner lyrics"),
        new("Softer vocals", [0,0,0,0,-0.5,-1,-1.5,-0.5,0,0],
            "less vocals|vocals down|softer vocals|less presence|quieter vocals|lower vocals|reduce vocals|vocals less prominent"),
        new("More treble", [0,0,0,0,0,0,0.5,1,1.5,2],
            "more treble|treble up|brighter|more sparkle|brighter highs|more highs|more detail|increase treble|boost treble|crisper highs|crisp highs|clearer highs|clear highs"),
        new("Softer highs", [0,0,0,0,0,0,0,-1,-2,-2],
            "less treble|treble down|less bright|less harsh|softer highs|reduce treble|lower treble|less highs|too bright|smoother highs|reduce harshness|less harsh highs|less sharp|less sharp highs|smooth highs|soft highs|softer treble"),
        new("Warmer tone", [0.5,1,1.5,1,0.5,0,0,-0.5,-1,-1],
            "warmer|warm sound|more warmth"),
        new("Less muddiness", [0,-0.5,-1,-2,-1,0,0.5,0.5,0,0],
            "less muddy|remove muddiness|reduce muddiness|less boxy")
    ];

    private static readonly (int Intent, HashSet<string> Words)[] Index =
        Intents.SelectMany((intent, i) => intent.Examples.Split('|').Select(s => (i, Words(s)))).ToArray();

    private static readonly HashSet<string> Vocabulary = Index.SelectMany(entry => entry.Words).ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> Words(string text) => Tokens(text).ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> Tokens(string text) => Regex.Matches(text, @"[\p{L}\p{N}]+").Select(m => m.Value switch
        {
            "voice" or "voices" or "vocal" or "speech" or "dialogue" or "dialog" or "singing" => "vocals",
            "lows" or "subbass" => "bass",
            "enhanced" or "improved" => "better",
            _ => m.Value
        })
        .Where(w => w is not ("a" or "the" or "please" or "make" or "it" or "i" or "want" or "sound"
            or "can" or "could" or "you" or "give" or "me" or "little" or "bit" or "my" or "music" or "some"));

    // Only split on complete, ordered examples. Fuzzy matching a substring can drop
    // a modifier or turn "cleaner vocals" into a whole-mix cleanup.
    private static readonly HashSet<string> Phrases = Intents
        .SelectMany(intent => intent.Examples.Split('|'))
        .Select(example => string.Join(' ', Tokens(example)))
        .ToHashSet(StringComparer.Ordinal);

    private static string[] SplitRequests(string clause, out string? unmatched)
    {
        unmatched = null;
        var words = clause.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || Regex.IsMatch(clause, @"[^\sa-z.!?\-]"))
            return [clause];

        // Each reachable boundary records a full parse of its prefix. Prefer the
        // fewest phrases. Earlier boundaries keep "a bit" with the following phrase.
        var paths = new string[]?[words.Length + 1];
        paths[0] = [];
        for (int start = 0; start < words.Length; start++)
        {
            if (paths[start] is not { } prefix) continue;
            for (int end = Math.Min(start + 12, words.Length); end > start; end--)
            {
                if (paths[end] is { } other && other.Length <= prefix.Length + 1) continue;
                var part = string.Join(" ", words, start, end - start);
                if (!Phrases.Contains(string.Join(' ', Tokens(part))) && Shorthand(part).Label == null)
                    continue;
                paths[end] = [.. prefix, part];
            }
        }
        if (paths[^1] is { } complete) return complete;

        // A single-class prediction cannot represent multiple adjustments. Never
        // discard an unfinished request after a list of recognized changes.
        for (int end = words.Length - 1; end > 0; end--)
        {
            if (paths[end] is not { } prefix) continue;
            var rest = string.Join(" ", words, end, words.Length - end);
            if (prefix.Length > 1 ||
                Regex.IsMatch(rest, @"^(more|less|boost|reduce|lower|increase|decrease|softer|louder|clearer|cleaner|better)\b") ||
                Regex.IsMatch(rest, @"\b(vocals?|voices?|treble|highs|bass|lows|lyrics)\b"))
                unmatched = rest;
            break;
        }
        return [clause];
    }

    // Actions shared by all three targets, in either common word order.
    // Only accept whole phrases so "the bass is louder than the singer" is
    // never read as a request to boost bass.
    private static readonly Regex BandAction = new(
        @"^(?:(?<up>raise|increase|boost|louder|stronger|more|turn up|bring up)|" +
        @"(?<down>reduce|cut|lower|soften|quieter|softer|less|turn down|bring down)) (?:the |my )?(?<band>.+)$|" +
        @"^(?:turn |bring |make )?(?:the |my )?(?<band>.+) (?:(?<up>up|louder|stronger)|(?<down>down|quieter|softer))$");

    // Match the full shorthand so "cleaner vocals" still uses the vocal curve.
    // Keep intensity modifiers here, before Words removes "little" and "bit".
    private static (string? Label, int BassLevel) Shorthand(string clause)
    {
        var text = string.Join(" ", Regex.Matches(clause, @"[\p{L}\p{N}]+").Select(m => m.Value));
        text = Regex.Replace(text, @"^(?:(?:please|can you|could you|give me|i want|make it|make the|make my|sound) )+| please$", "");
        var action = BandAction.Match(text);
        if (action.Success)
        {
            bool up = action.Groups["up"].Success;
            switch (action.Groups["band"].Value)
            {
                case "bass" or "lows" or "low end" or "sub bass" or "kick":
                    return up ? ("More bass", 2) : ("Less bass", 0);
                case "vocals" or "voice" or "voices" or "vocal" or "singing" or "dialogue" or "vocal presence":
                    return (up ? "Clearer vocals" : "Softer vocals", 0);
                case "highs" or "treble" or "top end" or "high end" or "high notes":
                    return (up ? "More treble" : "Softer highs", 0);
            }
        }
        if (text is "more clean vocals" or "more clean voice") return ("Clearer vocals", 0);
        if (text is "smoother treble" or "less harsh treble") return ("Softer highs", 0);
        if (Regex.IsMatch(text, @"^(?:(?:mix|music|audio|sound) )?" +
            @"(?:cleaner|clearer|clean|clear|clarity|more clarity|more clean|more clear|clean it up)" +
            @"(?: (?:mix|music|audio|sound))?$"))
            return ("Less muddiness", 0);
        if (Regex.IsMatch(text, @"^(?:every|each|the) s(?: sound)? (?:is|sounds) (?:too )?(?:piercing|sharp|harsh)$"))
            return ("Softer highs", 0);
        if (text is "darker" or "more dark") return ("Softer highs", 0);
        if (text is "too dark" or "less dark") return ("More treble", 0);
        if (text is "tinny" or "too thin" or "it sounds too thin" or "sounds too thin") return ("Warmer tone", 0);
        if (Regex.IsMatch(text, @"^(?:the |my )?(?:bass|kick|low end) (?:has|have) no (?:punch|weight|thump)$"))
            return ("More bass", 2);
        if (text is "too boomy" or "too much boom" or "less boom" or "less thump") return ("Less bass", 0);
        if (text is "more thump" or "more oomph" or "give it some oomph" or "slap") return ("More bass", 2);
        if (text is "too tinny" or "cozy") return ("Warmer tone", 0);
        if (text is "less shrill" or "too shrill") return ("Softer highs", 0);
        if (text is "crisper" or "more crisp" or "more air" or "more shimmer") return ("More treble", 0);
        if (text is "smoother" or "less piercing" or "softer treble") return ("Softer highs", 0);

        text = Regex.Replace(text, @"\b(low end|sub bass|subbass|lows|bassy sound|bassy)\b", "bass");
        if (Regex.IsMatch(text, @"^(?:less|too|too much|reduce|cut|lower|less extreme) bass$"))
            return ("Less bass", 0);

        const string strength = @"^(?:(?<light>slightly|a little bit|a little|a bit|subtle|slight|a touch of) " +
            @"|(?<strong>extreme|extremely|massive|huge|maximum|max|insane|super|very|way|a lot|much|really) )?";
        const string bass = @"(?:(?:more|extra|deep|deeper|heavy|strong|stronger|punchy|punchier) )?" +
            @"(?:bass(?: boost)?|bassier|punch|punchier)$";
        var match = Regex.Match(text, strength + bass);
        if (!match.Success || text == "bass" && !Regex.IsMatch(clause, @"\bbassy\b"))
            return (null, 0);
        return ("More bass", match.Groups["strong"].Success ? 3 : match.Groups["light"].Success ? 1 : 2);
    }

    // Extend the boost across more low bands at maximum intensity, keeping the same peak.
    private static readonly Intent StrongBass = new("Extra bass", [2,2,2,1.5,0,0,0,0,0,0], "");
    private static readonly Intent LightBass = new("Light bass boost", [1,1,0.75,0.25,0,0,0,0,0,0], "");

    private static int Classify(HashSet<string> words)
    {
        if (words.Count == 0 || !words.IsSubsetOf(Vocabulary)
            || (words.Overlaps(["more","increase","boost"]) && words.Overlaps(["less","reduce","lower"]))) return -1;
        var scores = new double[Intents.Length];
        foreach (var (id, example) in Index)
        {
            var matches = example.Count(words.Contains);
            if (matches < example.Count || words.Except(example).Any(w =>
                w is "too" or "less" or "more" or "not" or "lower" or "increase" or "reduce" or "boost")) continue;
            var score = matches / Math.Sqrt(words.Count * example.Count);
            scores[id] = Math.Max(scores[id], score);
        }
        var best = scores.Max();
        if (best < 0.7 || scores.Count(x => x > 0) != 1) return -1;
        return Array.IndexOf(scores, best);
    }

    public static SoundSuggestion? Suggest(string request) => Suggest(request, out _);

    public static SoundSuggestion? Suggest(string request, out string feedback) =>
        Suggest(request, out feedback, useClassifier: true);

    /// <summary>Longest request, in characters.</summary>
    public const int MaxLength = 200;

    internal static SoundSuggestion? Suggest(string request, out string feedback, bool useClassifier)
    {
        feedback = NoMatch;
        if (string.IsNullOrWhiteSpace(request) || request.Length > MaxLength) return null;
        var text = request.Trim().ToLowerInvariant();
        if (Moment.Find(text) is not { } moment) return Build(Parse(request, out feedback, useClassifier));

        var ids = moment.Changes.Select(label => Array.FindIndex(Intents, intent => intent.Label == label)).ToHashSet();
        feedback = "";
        if (!Moment.MentionsSound(text)) return Build((ids, 0), moment.Name);
        // "The high end is harsh at night" is about the highs. The time of day adds nothing.
        if (Moment.IsOneClause(text) && Parse(request, out feedback, useClassifier) is { } whole) return Build(whole);
        // "Dinner, less bass" is both. What was asked for wins over what the moment would do.
        if (Parse(moment.SoundPart(text), out feedback, useClassifier) is not { } asked) return null;
        ids.RemoveWhere(id => id < 6 && asked.Ids.Contains(id ^ 1));
        ids.UnionWith(asked.Ids);
        return Build((ids, asked.BassLevel), moment.Name);
    }

    public const string NoMatch = "I couldn't match that to a sound. Which is closest?";

    private static SoundSuggestion? Build((IReadOnlySet<int> Ids, int BassLevel)? request, string? moment = null)
    {
        if (request is not { } changes) return null;
        var selected = changes.Ids.Order().Select(id => (id, changes.BassLevel) switch
        {
            (0, 1) => LightBass,
            (0, 3) => StrongBass,
            _ => Intents[id]
        }).ToArray();
        var offsets = Enumerable.Range(0, EqBands.Count)
            .Select(b => Math.Clamp(selected.Sum(intent => intent.Curve[b]), -2, 2)).ToArray();
        return new SoundSuggestion([.. selected.Select(intent => intent.Label)], offsets, moment);
    }

    private static (IReadOnlySet<int> Ids, int BassLevel)? Parse(string request, out string feedback, bool useClassifier)
    {
        feedback = NoMatch;
        // Correct only known spelling variants. Fuzzy substitution of arbitrary
        // words could change negation, direction or the requested intensity.
        var normalized = Regex.Replace(request.ToLowerInvariant(), @"\b[a-z]+\b", m => m.Value switch
        {
            "bas" or "basss" => "bass",
            "basssy" or "basy" => "bassy",
            "voclas" or "vocalz" or "voccals" => "vocals",
            "cleener" or "clener" or "cleanr" => "cleaner",
            "cleaer" => "clearer",
            "trebble" or "trebel" => "treble",
            "base" or "bases" => "bass",
            _ => m.Value
        });
        if (Regex.IsMatch(normalized, @"\b(plug(?:ged|ging)? in|unplug|cable|jack|crackl\w*|cutting out|dropouts?)\b"))
        {
            feedback = "Check the audio connection and output device first. EQ may not fix this.";
            return null;
        }
        normalized = Regex.Replace(normalized, @"^please\b[,\s]*|[,\s]*\bplease[.!\s]*$", "");
        // Reject unsupported inversions before splitting. A partial match could discard the modifier.
        if (SoundPolarity.IsNegated(normalized) ||
            Regex.IsMatch(normalized, @"\b(?:less|too|reduce|lower|cut)(?: much)? (?:warm(?:er|th)?|body|full(?:er|ness)?|clean(?:er)?|clear(?:er)?|clarity|vocal clarity)\b") ||
            Regex.IsMatch(normalized, @"\b(?:guitars?|piano|drums?) (?:is |are |sounds? )?too (?:loud|quiet)\b"))
            return null;
        normalized = Regex.Replace(normalized, @"\b(?:highs|treble) (?:are |is |sound |sounds )?too soft\b", "more treble");
        normalized = Regex.Replace(normalized, @"\b(?:too|less) (?:crisp(?:er)?|brighter)(?: highs)?\b", "softer highs");
        normalized = Regex.Replace(normalized, @"\b(?:too|less) deep(?:er)? bass\b", "less bass");
        normalized = Regex.Replace(normalized, @"\bkeep (?:the |my )?(vocals?|voices?|singing|bass|highs|treble) (?:soft|low|quiet|down|gentle|off)\b", "softer $1");
        var ids = new SortedSet<int>();
        var bassLevel = 0;
        var clauses = new List<string>();
        foreach (var clause in Regex.Split(normalized, @"(?:[,;]\s*)?\b(?:and|but|with|plus)\b|[,;+&]"))
        {
            clauses.AddRange(SplitRequests(clause, out var unmatched));
            if (unmatched != null)
            {
                feedback = $"I couldn't match “{unmatched}”. Rephrase that part or remove it to continue.";
                return null;
            }
        }
        for (var i = 0; i < clauses.Count; i++)
        {
            var (shortcut, level) = Shorthand(clauses[i]);
            var id = shortcut == null ? Classify(Words(clauses[i]))
                : Array.FindIndex(Intents, intent => intent.Label == shortcut);
            if (id < 0)
            {
                try
                {
                    var label = SemanticMatcher.Match(clauses[i].Trim().TrimEnd('.', '!', '?'), useClassifier);
                    id = Array.FindIndex(Intents, intent => intent.Label == label);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Native inference may be unavailable. Never log the user's request.
                    feedback = "Local model unavailable. Try “more bass” or “clearer vocals”.";
                    return null;
                }
            }
            if (id < 0)
            {
                if (clauses.Count > 1)
                    feedback = string.IsNullOrWhiteSpace(clauses[i])
                        ? "Add a change after the separator or remove it."
                        : $"I couldn't match part {i + 1} (“{clauses[i].Trim()}”). Rephrase that part or remove it.";
                return null;
            }
            // Neither a phrase nor a similar meaning may turn "cut the warmth" into more warmth.
            if (SoundPolarity.Contradicts(clauses[i], Intents[id].Label))
            {
                feedback = $"I couldn't tell which way to change “{clauses[i].Trim()}”. Try “more bass” or “softer highs”.";
                return null;
            }
            // The first three pairs describe opposite changes to bass, vocals and highs.
            if (id < 6 && ids.Contains(id ^ 1))
            {
                feedback = $"Choose one direction: “{Intents[id ^ 1].Label}” or “{Intents[id].Label}”.";
                return null;
            }
            if (id == 0) bassLevel = Math.Max(bassLevel, level == 0 ? 2 : level);
            ids.Add(id);
        }
        if (ids.Count > 3)
        {
            feedback = "Try up to three changes at a time.";
            return null;
        }
        feedback = "";
        return (ids, bassLevel);
    }
}
