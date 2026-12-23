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
    default:
        Console.Error.WriteLine("Usage: dotnet run -c Release adaptive-model.cs -- train|evaluate");
        return 1;
}
Console.Error.WriteLine($"{clock.Elapsed.TotalSeconds:0} s");
return 0;
