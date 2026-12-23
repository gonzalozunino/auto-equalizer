// Trains and evaluates the model in src/AutoEqualizer.Core/AdaptiveModel. See docs/adaptive-model.md.
using System.Diagnostics;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var root = Path.GetDirectoryName((string)AppContext.GetData("EntryPointFilePath")!)!;
var clock = Stopwatch.StartNew();
switch (args)
{
    case ["train"]:
        var model = Path.GetFullPath(Path.Combine(root, "../../src/AutoEqualizer.Core/AdaptiveModel/ToneModel.Learned.cs"));
        File.WriteAllText(model, Training.Run(perFamily: 10));
        Console.WriteLine($"Wrote {model}");
        break;
    case ["evaluate", ..]:
        // "evaluate validation" is for trying things out. The test families are for the final numbers only.
        var split = args.Length > 1 && args[1] == "validation" ? Split.Validation : Split.Test;
        var report = Evaluation.Run(split, perFamily: 8);
        Console.Write(report);
        if (split == Split.Test)
            File.WriteAllText(Path.Combine(root, "results.md"), report);
        break;
    case ["tracks", "tune"]:
        TrackExperiment.Tune(Path.Combine(root, "tracks.txt"));
        break;
    case ["tracks", "cost"]:
        TrackExperiment.Cost();
        break;
    case ["tracks", "evaluate", ..]:
        // "tuning" is for trying things out. "earlier" is the test set of the single-track experiment.
        var families = args.Length > 2 && args[2] == "tuning" ? Split.Validation : args.Length > 2 && args[2] == "earlier" ? Split.Test : Split.NewTest;
        var tracksReport = TrackExperiment.Evaluate(Path.Combine(root, "tracks.txt"), families);
        Console.Write(tracksReport);
        if (families != Split.Validation)
            File.WriteAllText(Path.Combine(root, families == Split.Test ? "results-tracks-earlier.md" : "results-tracks.md"), tracksReport);
        break;
    case ["search", var number]:
        var cache = Directory.CreateDirectory(Path.Combine(root, "out")).FullName;
        if (number == "compare")
            Search.Compare(cache);
        else if (number is "rehearse" or "final")
        {
            var settings = Path.Combine(root, "tracks.txt");
            if (number == "rehearse") // Development families, to try the report out.
            {
                Console.Write(SearchReport.Run("Rehearsal", settings, cache, Split.Train, Split.Validation, Split.Test, Split.NewTest, Split.Search).Text);
                break;
            }
            var written = SearchReport.Run("Sealed families written by hand", settings, cache, Split.SealedWritten);
            var generated = SearchReport.Run("Sealed generated families", settings, cache, Split.SealedGenerated);
            var both = $"# Search: final run on sealed families\n\nWritten by `tools/adaptive-model` (`search final`). The conditions are in [search.md](search.md).\n\n"
                + $"**{(written.Pass && generated.Pass ? "Both sets pass every condition." : "Not every condition is met.")}**\n\n{written.Text}{generated.Text}".TrimEnd() + "\n";
            Console.Write(both);
            File.WriteAllText(Path.Combine(root, "results-search.md"), both);
        }
        else
            Search.Run(int.Parse(number), cache);
        break;
    default:
        Console.Error.WriteLine("Usage: dotnet run --no-cache -c Release adaptive-model.cs -- train | evaluate | tracks tune | tracks evaluate | tracks cost | search 1..9 | search compare | search final");
        return 1;
}
Console.Error.WriteLine($"{clock.Elapsed.TotalSeconds:0} s");
return 0;
