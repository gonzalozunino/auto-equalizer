using System.Runtime.InteropServices;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Voice;
using Xunit;

namespace AutoEqualizer.Core.Tests.Voice;

public class VoiceTests
{
    private const int Second = SpeechToText.SampleRate;

    private static float[] Speech()
    {
        using var stream = typeof(VoiceTests).Assembly.GetManifestResourceStream("dinner.wav")!;
        var wav = new byte[stream.Length];
        stream.ReadExactly(wav);
        return [.. MemoryMarshal.Cast<byte, short>(wav.AsSpan(44)).ToArray().Select(s => s / 32768f)];
    }

    private static float[] Noise(int samples, double level, int seed = 1)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, samples).Select(_ => (float)((random.NextDouble() - 0.5) * level))];
    }

    [Fact]
    public void Speech_becomes_a_suggestion()
    {
        using var model = new SpeechToText();
        var text = model.Transcribe(Speech());
        Assert.StartsWith("Dinner with friends", text);
        Assert.Equal("Dinner with friends", SoundAssistant.Suggest(text)?.Moment);
        Assert.Throws<OperationCanceledException>(() => model.Transcribe(Speech(), new CancellationToken(true)));
    }

    [Theory]
    [InlineData(" More base, clearer vocals.", "More bass, clearer vocals")]
    [InlineData("Soft or highs please.", "Softer highs please")]
    [InlineData("Based on dinner", "Based on dinner")]
    [InlineData("Keep it soft", "Keep it soft")]
    public void Misheard_sound_words_are_fixed(string heard, string text) => Assert.Equal(text, SpeechToText.Tidy(heard));

    [Theory]
    [InlineData(0)]
    [InlineData(0.02)] // Music still playing, turned down.
    public void It_waits_for_the_end_of_the_sentence(double music)
    {
        var speech = Speech();
        float[] all = [.. new float[Second], .. speech, .. new float[4 * Second]];
        var room = Noise(all.Length, 0.002 + music);
        for (var i = 0; i < all.Length; i++) all[i] += room[i];

        var detector = new SpeechEndDetector();
        var end = 0;
        while (end < all.Length && !detector.Finished)
        {
            detector.Push(all.AsSpan(end, 160));
            end += 160;
            if (end < Second) Assert.False(detector.Heard);
        }
        Assert.True(detector.Finished);
        Assert.InRange((end - Second - speech.Length) / (double)Second, 0, 2.5);
    }

    [Fact]
    public void A_quiet_room_is_not_speech()
    {
        var detector = new SpeechEndDetector();
        detector.Push(Noise(6 * Second, 0.002));
        Assert.False(detector.Heard);
        Assert.False(detector.Finished);
    }

    [Fact]
    public void Silence_is_flat()
    {
        var mel = LogMel.Compute(new float[Second]);
        Assert.Equal(LogMel.Bands * LogMel.Frames, mel.Length);
        Assert.All(mel, x => Assert.Equal(-1.5f, x));
    }

    [Fact]
    public void A_tone_lights_up_its_own_band()
    {
        var tone = Enumerable.Range(0, Second).Select(i => (float)Math.Sin(2 * Math.PI * 1000 * i / Second)).ToArray();
        var mel = LogMel.Compute(tone);
        var loudest = Enumerable.Range(0, LogMel.Bands).MaxBy(b => mel[b * LogMel.Frames + 50]);
        Assert.InRange(loudest, 26, 28); // 1 kHz is a third of the way up the scale.
    }

    [Fact]
    public void A_session_goes_on_top_of_any_preset()
    {
        var session = new SoundSession("House party", SoundAssistant.Suggest("House party")!, 0.5);
        Assert.Equal([1, 1, 0.8, 0.3, 0, 0, 0.3, 0.5, 0.8, 1], session.Apply(new double[10]));
        Assert.Equal(12, session.Apply(Enumerable.Repeat(12d, 10).ToArray())[0]);
    }
}
