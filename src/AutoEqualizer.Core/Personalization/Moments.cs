using System.Text.RegularExpressions;

namespace AutoEqualizer.Core.Personalization;

/// <summary>
/// What people are doing while a playlist runs, and the tone changes that suit it. A moment only picks from the
/// assistant's own changes, so its curves have the same limits.
/// </summary>
internal sealed record Moment(string Name, string[] Changes, Regex Phrases)
{
    private const RegexOptions Options = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    // Order matters: "working out" is a workout and "dinner party" is a dinner.
    public static readonly Moment[] All =
    [
        new("Dinner with friends", ["Softer vocals", "Softer highs"], new(
            @"\b(?:dinner|supper|lunch|brunch|breakfast|dining|dine|barbecue|barbeque|bbq|cookout|picnic|date night|tea time|" +
            @"(?:friends|family|guests|people|company|parents) (?:are |is )?(?:coming |all )?(?:over|round|around|visiting)|" +
            @"having (?:some |a few )?(?:friends|family|guests|people|company)|hosting|" +
            @"(?:while|as|so) we (?:can )?(?:talk|chat|eat)|(?:talking|chatting|catching up) with|conversation|" +
            @"cooking|relax(?:ing|ed)?|unwind(?:ing)?|chill(?:ing)?(?: out)?|calm|yoga|meditat(?:e|ing|ion)|romantic|coffee shop|cocktails|wine)\b", Options)),
        new("House party", ["More bass", "More treble"], new(
            @"\b(?:party|parties|partying|pre-?game|dancing|dance floor|dance|birthday|celebrat(?:e|ing|ion)|" +
            @"work(?:ing)? ?out|workout|gym|exercis(?:e|ing)|jogging|running|going for a run|cardio|lifting weights|pump(?:ed)? up|energetic)\b", Options)),
        new("Late at night", ["Less bass", "Softer highs"], new(
            @"\b(?:late at night|late[- ]night|(?:it['’]?s|its|it is) (?:so |very |really |getting )?late|night[- ]?time|midnight|at night|tonight|" +
            @"bed ?time|(?:before|in|to) bed|sleep(?:ing|y)?|asleep|fall(?:ing)? asleep|nap(?:ping)?|baby|" +
            @"neighbou?rs?|(?:don['’]?t|not) (?:want to )?wake|roommates?)\b", Options)),
        new("Working", ["Less bass", "Softer vocals"], new(
            @"\b(?:working|(?:at|for|to|from|while i|when i|i) work|(?:deep|home) ?work|work (?:session|day|time|mode|music|call)|" +
            @"study(?:ing)?|studies|exams?|focus(?:ed|ing)?|concentrat(?:e|ing|ion)|reading|read a book|coding|programming|" +
            @"writing|homework|at the office|on a deadline)\b", Options)),
    ];

    private static readonly Regex Question = new(@"^(?:what|why|how|who|which|where|is|are|does|do|did|can you tell)\b", Options);
    private static readonly Regex Denied = new(@"\b(?:not|never|stop|skip|no|cancel|isn['’]?t|aren['’]?t|doesn['’]?t|without)(?: \w+)?$", Options);

    /// <summary>The moment a lower-case request describes, or null. Questions and denials describe none.</summary>
    public static Moment? Find(string text)
    {
        if (Question.IsMatch(text)) return null;
        foreach (var moment in All)
        {
            var match = moment.Phrases.Match(text);
            if (match.Success) return Denied.IsMatch(text[..match.Index].TrimEnd()) ? null : moment;
        }
        return null;
    }

    private static readonly Regex SoundWords = new(
        @"\b(?:bass\w*|kick|sub(?:woofer)?|low end|bottom end|lows|vocals?|voices?|singer|singing|lyrics|words|dialogue|treble|highs|" +
        @"high (?:end|notes)|top end|cymbals?|bright\w*|dark\w*|harsh\w*|sharp\w*|shrill|piercing|warm\w*|mudd\w*|boom\w*|boxy|tinny|crisp\w*|" +
        @"clear\w*|clarity|clean(?:er)?|punch\w*|thump\w*|oomph|sparkle|detail\w*|" +
        // Things a ten-band equalizer can't do for one instrument: they must be refused, not ignored.
        @"guitars?|piano|drums?|volume|echo|reverb|stereo|mono|pitch|tempo|speed|faster|slower)\b", Options);

    /// <summary>True if part of the request is about the sound itself, so it can't be left out.</summary>
    public static bool MentionsSound(string text) => SoundWords.IsMatch(text);

    private static readonly Regex Separator = new(@"[,;.!]+|\b(?:and|but|with|plus|so|because)\b", Options);

    public static bool IsOneClause(string text) => Separator.Split(text).Count(part => part.Trim().Length > 0) == 1;

    /// <summary>The parts of a request about the sound, without the moment: "less bass for the party" is "less bass".</summary>
    public string SoundPart(string text) => string.Join(" and ",
        Separator.Split(text)
            .Where(MentionsSound)
            .Select(part => Regex.Replace(part, @"\b(?:(?:for|during|at|on|in|while) )?(?:(?:a|the|my|our|this) )?(?:" + Phrases + ")", " ").Trim()));
}
