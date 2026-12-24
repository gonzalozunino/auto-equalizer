using System.Text.RegularExpressions;

namespace AutoEqualizer.Core.Personalization;

/// <summary>
/// The last check before the assistant suggests a change: it must never do the opposite of what was asked. When in doubt
/// the request is refused, and the user can write it another way.
/// </summary>
internal static class SoundPolarity
{
    // The apostrophe is often left out or typed as a space. "I can't hear the bass" is a complaint, not a denial.
    private static readonly Regex Negation = new(
        @"\b(?:is|are|was|were|does|do|did|could|would|should|has|have|had|wo|ai|must|need|might)\s?n['’\s]?t\b|" +
        @"\b(?:can['’\s]?t|cannot|can not)\b(?! (?:(?:really|even|quite|properly|clearly|fully) )?(?:hear|feel|make out|pick out|catch|stand)\b)|" +
        @"\b(?:hardly|scarcely|barely|never|no longer|not|far from) (?:[a-z]+ )?too\b");

    private const string Filler = @"(?:(?:the|my|this|that|some|of|all|any|a|an|bit|vocal|little|much|more|so|very|really|extra|excess|overall|sound|is|are) ){0,4}";

    private const string Reduce = @"\b(?:less|fewer|reduc\w+|lower(?:ing)?|cut(?:ting)?|remov\w+|decreas\w+|minus|drop|lose|tame|soften|" +
        @"kill|ditch|strip|mute|limit|weaken|diminish|excessive(?:ly)?|overly|too|ease off|back off|get rid of|" +
        @"(?:turn|tone|bring|tune) down|(?:dial|pull|scale) (?:down|back|off)|take (?:down|back|off|away|out)) ";

    // Reductions in the other word order: "turn the warmth down", "the warmth is too much".
    private const string ReducedAfter = @" (?:(?:is|are|sounds?|feels?|seems?) )?(?:(?:way|far|just|a bit|a little) )?" +
        @"(?:down|lower|reduced|too (?:much|strong|high|loud|forward|prominent)|excessive|overwhelming)\b";

    private const string Increase = @"\b(?:more|add|increase|boost|raise|extra|turn up|bring up) ";

    private const string Bass = @"bass\w*|lows|low end|kick|punch\w*|thump\w*|oomph|deep\w*";
    private const string Vocals = @"vocals?|voices?|singer|singing|lyrics|dialogue|presence";
    private const string Clear = @"clean\w*|clear\w*|clarity|crisp\w*";
    private const string Highs = @"treble|highs|top end|high end|bright\w*|spark\w*|air|airy|shimmer\w*|detail\w*";
    private const string Warm = @"warm\w*|body|full\w*|rich\w*|coz\w+";
    private const string Loud = @"(?:far )?forward|loud|prominent|upfront|up front|strong";
    private const string Quiet = @"soft|softness|quiet|quietness|low|weak\w*|thin\w*|distant|buried|faint";
    private const string Dark = @"dark\w*|dull\w*|smooth\w*|muffled|lifeless";

    // What each suggestion raises, and what it takes away.
    private static readonly Dictionary<string, (Regex? Raised, Regex? Lowered)> Checks = new()
    {
        ["More bass"] = (Reduced($"{Bass}|{Loud}"), null),
        ["Less bass"] = (Reduced($"{Quiet}|light"), Increased(@"boom\w*")),
        ["Clearer vocals"] = (Reduced($"{Vocals}|{Clear}|{Loud}"), null),
        ["Softer vocals"] = (Reduced(Quiet), null),
        ["More treble"] = (Reduced($"{Highs}|{Clear}|{Loud}"), Increased(@"dark\w*|dull\w*")),
        ["Softer highs"] = (Reduced($"{Quiet}|{Dark}"), Increased(@"harsh\w*|sharp\w*|shrill\w*|piercing|sibilan\w*")),
        ["Warmer tone"] = (Reduced(Warm), Increased(@"tinny|tinniness|cold\w*|thin\w*|metallic")),
        ["Less muddiness"] = (Reduced($@"{Clear}|detail\w*"), Increased(@"mud\w*|box\w+|muffled")),
    };

    private static Regex Reduced(string qualities) =>
        new($@"{Reduce}{Filler}(?:{qualities})\b|\b(?:{qualities}){ReducedAfter}|" +
            $@"\b(?:(?:dial|pull|scale) {Filler}(?:{qualities}) back|(?:take|cut|strip|filter|roll) {Filler}(?:{qualities}) (?:out|off|away|back))\b",
            RegexOptions.Compiled);

    private static Regex Increased(string qualities) => new($@"{Increase}{Filler}(?:{qualities})\b", RegexOptions.Compiled);

    // Two words, but one quality. Read apart, "reduce the vocal clarity" would ask for softer vocals and more clarity.
    private static readonly Regex VocalClarity = new($@"{Reduce}{Filler}clarity\b", RegexOptions.Compiled);

    public static bool IsNegated(string request) => Negation.IsMatch(request) || VocalClarity.IsMatch(request);

    /// <summary>True if the words ask for the opposite of the suggestion.</summary>
    public static bool Contradicts(string clause, string suggestion)
    {
        if (!Checks.TryGetValue(suggestion, out var check)) return false;
        var text = Regex.Replace(clause, @"[^a-z]+", " ").Trim();
        return check.Raised?.IsMatch(text) == true || check.Lowered?.IsMatch(text) == true;
    }
}
