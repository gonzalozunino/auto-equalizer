using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutoEqualizer.Core.Personalization;

/// <summary>Linear softmax head fitted on the same normalized BGE vectors as SemanticMatcher.</summary>
internal static class ListenerClassifier
{
    private static readonly Lazy<Dictionary<string, float[]>> Weights = new(() =>
    {
        using var stream = typeof(ListenerClassifier).Assembly.GetManifestResourceStream("assistant.weights")!;
        return JsonSerializer.Deserialize<Dictionary<string, float[]>>(stream)!;
    });

    internal static (string Label, double Score, double Margin) Predict(float[] input)
    {
        var scores = new List<(string Label, double Score)>();
        foreach (var (label, weights) in Weights.Value)
        {
            double logit = weights[0];
            for (int i = 0; i < input.Length; i++) logit += input[i] * weights[i + 1];
            scores.Add((label, logit));
        }
        scores.Sort((a, b) => b.Score.CompareTo(a.Score));
        double top = scores[0].Score;
        double total = scores.Sum(x => Math.Exp(x.Score - top));
        return (scores[0].Label, 1 / total, (1 - Math.Exp(scores[1].Score - top)) / total);
    }

    // "Louder" by itself is a volume request. Accept it only if the entire phrase
    // describes one supported band. A leftover comparison or qualifier fails closed.
    internal static string? DirectedBand(string text)
    {
        bool wish = text.StartsWith("i wish ", StringComparison.Ordinal);
        var phrase = Regex.Replace(text.Replace('-', ' '), @"\s+", " ").Trim();
        phrase = Regex.Replace(phrase,
            @"^(?:(?:please|(?:can|could|would) (?:you|we)|i want|i need|i wish|make|give me) )+| please$", "");
        // Strip only neutral context. A destination like "in the left ear" must
        // still fail the full match because a ten-band EQ cannot pan a source.
        phrase = Regex.Replace(phrase, @" (?:on (?:my |these )?(?:headphones|speakers|earbuds)|" +
            @"(?:in|during) the (?:chorus|verse|intro|bridge)|when the (?:drums|guitars) start)$", "");
        phrase = Regex.Replace(phrase, @"\b(?:a little(?: bit)?|a bit|a touch|a notch|a couple (?:of )?notches|" +
            @"slightly|just|the|my|those|these|that)\b ?", "").Trim();
        phrase = Regex.Replace(phrase, @"\b(?:could be|should be|needs? to (?:be|come)|could use|on)\b ?", "").Trim();
        phrase = Regex.Replace(phrase, @" (?:some|than (?:it is|they are) now)$", "");
        if (Regex.IsMatch(phrase, @"^(?:(?:this )?(?:album|recording|track|music|mix|song) )?less (?:tinny|metallic)$"))
            return "Warmer tone";
        if (Regex.IsMatch(phrase, @"^(?:(?:this )?(?:album|recording|track|music|mix|song) )?less (?:muddy|boxy|muffled)$"))
            return "Less muddiness";

        // "Bring back" can mean restore, unlike "dial back" or "pull back".
        if (wish) phrase = Regex.Replace(phrase, @"\b(?:were|was) ", "");
        if (phrase.StartsWith("dial ") || phrase.StartsWith("pull "))
            phrase = Regex.Replace(phrase, @"\bback\b", "down");

        const string band = @"(?:(?<bass>bass|bassline|bass guitar|kick(?: drum)?|low end|bottom end|lows|sub(?: bass)?|low(?:er)? notes)" +
            @"|(?<voice>(?:lead )?(?:vocals?|singer|voices?)|singing|dialogue|lyrics|words)" +
            @"|(?<high>brightness|treble|highs|top end|high end|high notes|hi hats?|cymbals?))";
        const string direction = @"(?:(?<raise>louder|up|boost|lift|raise|increase|closer|forward)|quieter|down|reduce|lower|ease off|decrease)";
        const string action = @"(?:(?:turn|bring|dial|pull|nudge|push|move|crank) )?(?:" +
            band + " " + direction + "|" + direction + " " + band + ")";
        // "Move it forward" and "it is too far forward" have opposite meanings.
        const string complaint = band + @" (?:(?:is|are|sounds?|feels?|seems?) )?(?:(?:way|far|much|really) )?" +
            @"(?:(?<raise>too (?:quiet|faint|soft|weak|distant)|barely (?:there|audible)|(?:almost |practically )?inaudible|" +
            @"muted|(?:hard|difficult) to (?:hear|follow)|hidden behind (?:band|instruments))" +
            @"|too (?:loud|strong|prominent|close|sharp|bright|in (?:your )?face|(?:far )?forward))";
        // A comparison with the rest of the mix describes an imbalance. An
        // imperative like "make vocals louder than ..." is not a complaint.
        const string comparison = band + @" (?:is|are|sounds?) (?:louder|(?<raise>quieter)) than " +
            @"(?:everything else|rest of (?:song|track|mix)|instruments|band)";
        const string missing = @"(?<raise>i (?:can['’]?t|cannot|can (?:barely|hardly|scarcely)) (?:really )?" +
            @"(?:hear|feel|make out|pick out|catch) (?:(?:much of|any) )?" + band + @"(?: at all)?)";
        var match = Regex.Match(phrase, "^(?:" + action + "|" + complaint + "|" + comparison + "|" + missing + ")$");
        if (!match.Success) return null;
        bool raise = match.Groups["raise"].Success;
        if (match.Groups["bass"].Success) return raise ? "More bass" : "Less bass";
        if (match.Groups["voice"].Success) return raise ? "Clearer vocals" : "Softer vocals";
        return raise ? "More treble" : "Softer highs";
    }

    private const string ToneWords = @"\b(?:sounds?|sounding|audio|mix|music|songs?|tracks?|recording|album|tone|instruments?|guitars?|piano|drums?|" +
        @"vocals?|voices?|singer|bass|mids?|midrange|cold\w*|thin\w*|tin|tinny|metal\w*|sterile|harsh|warm\w*|cozy|body|hollow|" +
        @"mud\w*|box\w*|muffled|blanket|cloud\w*|fog\w*|blur\w*|smear\w*|murky|congested|underwater|clear\w*|clean(?:er)?|clarity)\b";

    internal static string? Match(string text, float[]? embedding, bool up, bool down)
    {
        // Do not let a close paraphrase override a refusal, question or unsupported effect.
        if (text.Length < 4 || !text.Contains(' ') ||
            Regex.IsMatch(text, @"\b(what|why|how|who|when|which|unchanged|fine|perfect|already|love|like it|" +
                @"leave|mute|isolate|remove|delete|erase|cancel|background|noise|static|wider|louder|" +
                @"faster|slower|speed|skip|play|pause|playlist|genre|energy|vibe|preset)\b"))
            return null;
        // Require a recognizable target for generic requests like "make it more ...".
        if (Regex.IsMatch(text, @"\b(more|less|boost|lower|reduce|increase|decrease)\b") &&
            !Regex.IsMatch(text, @"\b(bass\w*|bas|kick|beat|drums?|low\w*|sub|boom|thump|punch|voice\w*|vocals?|" +
                @"sing\w*|lyrics|words|dialogue|treb\w*|high\w*|cymbals?|hats|bright\w*|sparkle|shimmer|" +
                @"warm\w*|mud\w*|clarity|detail|top end|bottom end|air|body)\b"))
            return null;
        var (label, score, margin) = Predict(embedding ?? SemanticMatcher.Encode(text));
        if (label == "Reject" || score < .75 || margin < .35) return null;
        // A specific instrument or band in the request must agree with the classifier.
        if (Regex.IsMatch(text, @"\b(bass|bassline|kick|subwoofer|sub|bottom end|low end|lows)\b")
            && label is not ("More bass" or "Less bass")) return null;
        if (Regex.IsMatch(text, @"\b(treble|highs|high notes|cymbals|hi hats|top end)\b")
            && label is not ("More treble" or "Softer highs")) return null;
        if (Regex.IsMatch(text, @"\b(vocal|vocals|voice|singer|lyrics|dialogue)\b")
            && label is not ("Clearer vocals" or "Softer vocals")) return null;
        // High softmax scores alone do not distinguish "buried" from "overpowering".
        // Require a directional clue independently of the predicted topic.
        bool raise = up || Regex.IsMatch(text,
            @"\b(miss|lack|lacking|lost|lose|vanish\w*|disappear\w*|faint|absent|invisible|weak|quiet|" +
            @"ghost|asleep|beef up|bring back|closer|cut through|shine through|hear|catch|brighter|" +
            @"up a|turn up|more|extra|muscle|stronger|bigger|punchier|bump|boost|lift|sparkle|shimmer)\b");
        bool lower = down || Regex.IsMatch(text,
            @"\b(too (?:big|heavy|bright|sharp|much|strong|close)|excessive|loud|painful\w*|brutal|sharp|boominess|rattl\w*|buzz\w*|wince|drilling|" +
            @"screech\w*|sizzl\w*|shrill|in my (?:face|lap)|steal\w*|tower\w*|owns|swallow\w*|" +
            @"stick\w* out|jump\w* out|eat\w* up|take\w* over|steamroll\w*|back off|back .+ off|" +
            @"further back|down a|dial down|soften|smooth out|reduce|tame|less|tone down|overwhelming)\b");
        return label switch
        {
            "Less bass" or "Softer vocals" or "Softer highs" when lower && !raise => label,
            "More bass" or "Clearer vocals" or "More treble" when raise && !lower => label,
            // Every sentence lands near some label. "Like a rainy Tuesday" isn't about muddiness.
            "Warmer tone" or "Less muddiness" when !Regex.IsMatch(text, ToneWords) => null,
            "Warmer tone" or "Less muddiness" when !Regex.IsMatch(text, @"\b(less warm|more muddy|less clear|colder)\b") => label,
            _ => null
        };
    }
}
