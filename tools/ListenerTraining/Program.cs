using AutoEqualizer.Core.Personalization;

if (args is ["encode"])
{
    using var file = new BinaryWriter(File.Create("obj/train.bin"));
    foreach (var line in File.ReadLines("train.tsv"))
        foreach (var value in SemanticMatcher.Encode(line.Split('\t')[2]))
            file.Write(value);
    return;
}

if (args is not ["evaluate", "development" or "unseen" or "direction-check"]) throw new ArgumentException("Use encode or evaluate development|unseen|direction-check.");
var training = File.ReadLines("train.tsv").Select(l => Key(l.Split('\t')[2])).ToHashSet();
var test = File.ReadAllLines(args[1]+".tsv").Select(l => l.Split('\t')).ToArray();
if (training.Count != 5000 || test.Length != (args[1] == "development" ? 100 : 50) || test.Select(t => Key(t[1])).Distinct().Count() != test.Length
    || test.Any(t => training.Contains(Key(t[1]))))
    throw new InvalidDataException("Invalid split or duplicate requests.");

var results = new List<string> { "expected\trequest\tprevious\tclassifier\tassistant\ttop_score" };
foreach (var parts in test)
{
    string text = parts[1];
    var raw = ListenerClassifier.Predict(SemanticMatcher.Encode(text));
    string previous = Label(SoundAssistant.Suggest(text, out _, useClassifier: false));
    string current = Label(SoundAssistant.Suggest(text));
    results.Add(FormattableString.Invariant($"{parts[0]}\t{text}\t{previous}\t{raw.Label}\t{current}\t{raw.Score:F4}"));
}
File.WriteAllLines(args[1]+"-results.tsv", results);
var rows = results.Skip(1).Select(l => l.Split('\t')).ToArray();
string[] pairs = ["More bass","Less bass","Clearer vocals","Softer vocals","More treble","Softer highs"];
for (int i = 2; i <= 4; i++)
{
    int correct = rows.Count(r => r[0] == r[i]);
    int missed = rows.Count(r => r[0] != "Reject" && r[i] == "Reject");
    int falseAccept = rows.Count(r => r[0] == "Reject" && r[i] != "Reject");
    int opposite = rows.Count(r => Array.IndexOf(pairs, r[0]) is int j && j >= 0 && pairs[j ^ 1] == r[i]);
    Console.WriteLine($"{results[0].Split('\t')[i]}: {correct} correct, {missed} missed, {falseAccept} false accepts, {opposite} opposite");
}

static string Key(string s) => string.Concat(s.ToLowerInvariant().Where(char.IsAsciiLetter));
static string Label(SoundSuggestion? suggestion) => suggestion?.Description switch
{
    null => "Reject",
    "Extra bass" or "Light bass boost" => "More bass",
    var label => label
};
