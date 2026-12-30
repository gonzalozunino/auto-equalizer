using System.Text.RegularExpressions;

namespace AutoEqualizer.Core.Listening;

/// <summary>What the user wants to do with the change that an answer proposes.</summary>
public enum FollowUp
{
    /// <summary>It's about something else.</summary>
    None,
    /// <summary>Take more off.</summary>
    Stronger,
    /// <summary>Give some of it back.</summary>
    Weaker,
    /// <summary>It's about the change, but it doesn't say which way for sure.</summary>
    Unclear,
}

/// <summary>
/// Recognizes the questions that Sound Assistant can answer about a song, and what is asked of the answer. It takes only
/// phrases in which it knows every word: a word that it skipped could turn the meaning around.
/// </summary>
public static class SongQuestion
{
    // The words that say what is wrong, and those that only do it together with "too much" or "so loud".
    private static readonly (SongTopic Topic, string[] Wrong, string[] Parts)[] Topics =
    [
        (SongTopic.Boomy, ["boomy", "boomier", "booming", "bassy", "thumpy"], ["bass", "low end", "lows", "sub bass", "kick"]),
        (SongTopic.Muddy, ["muddy", "muddier", "boxy", "murky"], ["low mids"]),
        (SongTopic.Harsh, ["harsh", "harsher", "sharp", "sharper", "shrill", "piercing", "bright", "sibilant"], ["treble", "highs", "high end", "top end"]),
    ];

    private static readonly HashSet<string> Excess = ["heavy", "loud", "strong", "much", "overpowering", "prominent", "high"];

    private static readonly HashSet<string> Known =
    [
        "a", "again", "always", "are", "bit", "did", "do", "does", "feel", "feels", "headphones", "here", "how", "in", "is",
        "it", "it's", "kind", "little", "me", "music", "my", "now", "of", "on", "other", "quite", "really", "seem", "seems", "so", "song", "songs",
        "sound", "sounding", "sounds", "speaker", "speakers", "than", "that", "that's", "the", "there", "this", "to", "today", "too", "track", "very",
        "way", "why", "why's", "what", "what's", "makes", "making", "come",
    ];

    private static readonly HashSet<string> Voices = ["voice", "voices", "vocals", "singer", "singing", "s"];
    private static readonly HashSet<string> Verbs = ["is", "are", "sound", "sounds", "feels", "feel", "seems", "seem", "it's", "that's", "does"];

    private static string Clean(string text) =>
        string.Join(' ', Regex.Matches(text.ToLowerInvariant().Replace('’', '\''), @"[\p{L}\p{N}]+(?:'[\p{L}]+)*").Select(m => m.Value));

    /// <summary>
    /// The topic of "Why does this sound boomy?" or "It sounds boomy", or null for anything else, such as "Make it sound
    /// boomy", which asks for the opposite.
    /// </summary>
    public static SongTopic? Parse(string request)
    {
        if (request.Length > Personalization.SoundAssistant.MaxLength) return null;
        var text = Clean(request);
        var why = Regex.IsMatch(text, @"^(?:why|why's|how come|what makes|what's making|what is making)\b");
        if (!why && Regex.IsMatch(text, @"\b(?:make|makes|making|how|what|what's)\b")) return null;

        foreach (var part in Topics.SelectMany(t => t.Parts).Where(p => p.Contains(' '))) text = text.Replace(part, part.Replace(' ', '-'));
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = new HashSet<SongTopic>();
        var at = -1;
        var rest = new List<string>();
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i].Replace('-', ' ');
            var topic = Topics.FirstOrDefault(t => t.Wrong.Contains(word) || t.Parts.Contains(word) && words.Any(Excess.Contains));
            if (topic.Wrong is null)
            {
                rest.Add(word);
                continue;
            }
            found.Add(topic.Topic);
            if (at < 0) at = i;
        }
        if (found.Count != 1) return null;
        var asked = found.Single();
        if (!rest.All(w => Known.Contains(w) || Excess.Contains(w) || asked == SongTopic.Harsh && Voices.Contains(w))) return null;
        if (why) return asked;
        // "The boomy song" says nothing about what's wrong.
        return words.Length > 1 && (words.Take(at).Any(Verbs.Contains) || words.Skip(at).Any(w => w is "is" or "are" or "sounds")) ? asked : null;
    }

    private const string Low = "bass|boom|boominess|low end|lows|sub bass|kick|mud|muddiness|rumble|thump|punch|body|warmth|weight|low mids";
    private const string High = "treble|highs|high end|top end|harshness|sharpness|brightness|sibilance|detail|details|sparkle|air|clarity|presence|bite|upper mids";

    private static readonly Regex Filler = new(@"\b(?:please|can|could|you|just|even|still|slightly|a|bit|little|lot|touch|of|the|this|that|it's|it|is|are|" +
        @"sounds|sound|feels|make|made|i'd|i|like|want|need|some|now|again|way|very|really|song|to|me|give me|there's|there|much)\b ?");

    private static readonly Dictionary<bool, (Regex Stronger, Regex Weaker, Regex About)> Words = new()
    {
        [true] = Build(Low, "boomy|muddy|bassy|heavy|boxy|thumpy", "thin|weak|light|empty|tinny"),
        [false] = Build(High, "harsh|bright|sharp|shrill|piercing|sibilant", "dull|dark|muffled|lifeless"),
    };

    private static (Regex, Regex, Regex) Build(string part, string excess, string lack) => (
        new($@"^(?:(?:less|lower|reduce|soften|cut|cut down|cut back|cut more|drop|tame|remove|remove more|take down|take off|take out|turn down|bring down|toomuch|softer|soft on) (?:{part})|" +
            $@"(?:take|turn|bring) (?:more )?(?:{part}) (?:off|down|away|out)|(?:{part}) (?:down|lower|softer)|" +
            $@"(?:{part}) (?:too (?:loud|strong|heavy|high|prominent)|toomuch)|(?:less|too) (?:{excess}))$"),
        new($@"^(?:(?:more|keep|keep more|add|add more|raise|increase|boost|bring back|bring back more|put back|give back|leave|leave more|restore|turn up|bring up|" +
            $@"notenough|lost|missing|louder|stronger) (?:{part})|(?:bring|put|give) (?:{part}) back|(?:bring|turn) (?:{part}) up|" +
            $@"(?:{part}) (?:up|back|louder|stronger|gone|missing|lost)|(?:{part}) too (?:quiet|soft|weak|low)|(?:less|too) (?:{lack}))$"),
        new($@"\b(?:{part}|{excess}|{lack})\b"));

    /// <summary>Which way to move the change that is on screen.</summary>
    public static FollowUp ParseFollowUp(SongTopic topic, string request)
    {
        var (stronger, weaker, about) = Words[topic.IsLow()];
        var text = Clean(request);
        if (text.Length == 0) return FollowUp.None;
        var bare = Regex.IsMatch(text, @"^(?:(?:a|bit|little|lot|much|even|still|too|not|enough|so|way|slightly|that's|it's|again) )*(?:less|more|much|enough|stronger|weaker|softer|louder|again)$");
        if (bare) return FollowUp.Unclear;
        if (!about.IsMatch(text)) return FollowUp.None;

        FollowUp? result = null;
        foreach (var clause in Regex.Split(text, @" (?:and|but) "))
        {
            var left = Regex.Replace(clause, @"\btoo much\b", "toomuch");
            left = Regex.Replace(left, @"\b(?:not enough|too little)\b", "notenough");
            left = Filler.Replace(left, "").Trim();
            // "It's still boomy" asks for more of the same.
            if (Regex.IsMatch(clause, @"\bstill\b")) left = Regex.Replace(left, @"^(?=(?:boomy|muddy|bassy|heavy|boxy|thumpy|harsh|bright|sharp|shrill|piercing|sibilant)$)", "too ");
            var (down, up) = (stronger.IsMatch(left), weaker.IsMatch(left));
            if (down == up) return FollowUp.Unclear;
            var way = down ? FollowUp.Stronger : FollowUp.Weaker;
            if (result is { } other && other != way) return FollowUp.Unclear;
            result = way;
        }
        return result ?? FollowUp.Unclear;
    }
}
