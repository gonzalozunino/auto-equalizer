using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace AutoEqualizer.Core.Voice;

/// <summary>
/// Turns a short English recording into text on this computer, with OpenAI's Whisper tiny.en model.
/// Nothing is stored or sent. Loading takes a moment and memory, so create it when the microphone is used and dispose it after.
/// </summary>
public sealed class SpeechToText : IDisposable
{
    public const int SampleRate = LogMel.SampleRate;

    private const int EndOfText = 50256, Start = 50257, Previous = 50360, NoTimestamps = 50362;
    private const int Space = 220;
    private const int MaxTokens = 48; // About 30 words.

    // "More bass, clearer vocals, softer highs, warmer. Turn the voices down. Dinner with friends. I'm working, I need to focus. Late at night. House party."
    // Whisper takes this as what was said before, so it expects these words: "bass", not "base".
    private static readonly long[] Context =
    [
        3125, 12702, 11, 22363, 25355, 11, 32359, 28227, 11, 23254, 13, 6756, 262, 10839, 866, 13, 34584, 351, 2460, 13,
        314, 1101, 1762, 11, 314, 761, 284, 2962, 13, 18319, 379, 1755, 13, 2097, 2151, 13
    ];

    // Symbols and sound effects like "[music]" that nobody dictates. The list comes with the model.
    private static readonly int[] Suppressed =
    [
        1, 2, 7, 8, 9, 10, 14, 25, 26, 27, 28, 29, 31, 58, 59, 60, 61, 62, 63, 90,
        91, 92, 93, 357, 366, 438, 532, 685, 705, 796, 930, 1058, 1220, 1267, 1279, 1303, 1343, 1377, 1391, 1635,
        1782, 1875, 2162, 2361, 2488, 3467, 4008, 4211, 4600, 4808, 5299, 5855, 6329, 7203, 9609, 9959, 10563, 10786, 11420, 11709,
        11907, 13163, 13697, 13700, 14808, 15306, 16410, 16791, 17992, 19203, 19510, 20724, 22305, 22935, 27007, 30109, 30420, 33409, 34949, 40283,
        40493, 40549, 47282, 49146
    ];

    private static readonly Lazy<string[]> Vocabulary = new(() =>
    {
        using var stream = Resource("vocab.json");
        var words = JsonSerializer.Deserialize<Dictionary<string, int>>(stream)!;
        var byId = new string[EndOfText];
        foreach (var (word, id) in words) if (id < EndOfText) byId[id] = word;
        return byId;
    });

    private readonly InferenceSession _encoder;
    private readonly InferenceSession _decoder;

    public SpeechToText()
    {
        using var options = new SessionOptions
        {
            // Leave room for the player and the window.
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
        };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        _encoder = Load("encoder.onnx", options);
        try { _decoder = Load("decoder.onnx", options); }
        catch { _encoder.Dispose(); throw; }
    }

    private static Stream Resource(string name) =>
        typeof(SpeechToText).Assembly.GetManifestResourceStream("voice." + name) ?? throw new FileNotFoundException(name);

    private static InferenceSession Load(string name, SessionOptions options)
    {
        using var stream = Resource(name);
        var model = new byte[stream.Length];
        stream.ReadExactly(model);
        return new InferenceSession(model, options);
    }

    /// <summary>What was said, or "" if nothing could be made out. Takes mono sound at <see cref="SampleRate"/>.</summary>
    public string Transcribe(ReadOnlySpan<float> samples, CancellationToken ct = default)
    {
        var mel = new DenseTensor<float>(LogMel.Compute(samples), [1, LogMel.Bands, LogMel.Frames]);
        using var encoded = _encoder.Run([NamedOnnxValue.CreateFromTensor("input_features", mel)]);
        var heard = encoded[0].AsTensor<float>();

        List<long> ids = [Previous, .. Context, Start, NoTimestamps];
        var prompt = ids.Count;
        while (ids.Count < prompt + MaxTokens)
        {
            ct.ThrowIfCancellationRequested();
            using var output = _decoder.Run(
            [
                NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids.ToArray(), [1, ids.Count])),
                NamedOnnxValue.CreateFromTensor("encoder_hidden_states", heard),
            ], ["logits"]);
            var logits = (DenseTensor<float>)output[0].AsTensor<float>();
            var last = logits.Buffer.Span[^logits.Dimensions[2]..];
            var best = -1;
            for (var i = 0; i <= EndOfText; i++)
            {
                if (ids.Count == prompt && i is (Space or EndOfText)) continue;
                if ((best < 0 || last[i] > last[best]) && Array.BinarySearch(Suppressed, i) < 0) best = i;
            }
            if (best == EndOfText) break;
            ids.Add(best);
        }
        return Tidy(Decode(ids.Skip(prompt)));
    }

    // The vocabulary writes each byte as a printable character: "Ġ" is a space.
    private static readonly Dictionary<char, byte> Bytes = BuildBytes();

    private static Dictionary<char, byte> BuildBytes()
    {
        var map = new Dictionary<char, byte>();
        var next = 256;
        for (var b = 0; b < 256; b++)
            map[b is >= 33 and <= 126 or >= 161 and <= 172 or >= 174 ? (char)b : (char)next++] = (byte)b;
        return map;
    }

    private static string Decode(IEnumerable<long> ids) =>
        Encoding.UTF8.GetString([.. ids.SelectMany(id => Vocabulary.Value[id]).Select(c => Bytes[c])]);

    /// <summary>Fixes the few sound words Whisper mishears most, and drops the final full stop.</summary>
    internal static string Tidy(string text)
    {
        text = Regex.Replace(text.Trim(), @"\bbase\b", "bass", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\b(s)oft(?:a| or| to| the| that|et) (?=highs|vocals|voices|treble|bass)", "$1ofter ", RegexOptions.IgnoreCase);
        return text.EndsWith("...", StringComparison.Ordinal) ? text[..^3] : text.TrimEnd('.', ',', ' ');
    }

    public void Dispose()
    {
        _encoder.Dispose();
        _decoder.Dispose();
    }
}
