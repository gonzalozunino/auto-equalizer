namespace AutoEqualizer.Core.Voice;

/// <summary>
/// Tells when someone started and finished talking, by how far the microphone rises above the room. Music that keeps
/// playing counts as part of the room.
/// </summary>
public sealed class SpeechEndDetector
{
    private const int Block = SpeechToText.SampleRate / 20; // 50 ms
    private const int RoomBlocks = 60, MinSpeech = 4, EndSilence = 22;
    private const double Quietest = -65;

    private readonly Queue<double> _recent = new();
    private double _sum, _previous;
    private int _count, _speech, _silence, _run;
    private double _voice = double.NegativeInfinity;

    /// <summary>Someone has said something.</summary>
    public bool Heard => _speech >= MinSpeech;

    /// <summary>They said something and then stopped for about a second.</summary>
    public bool Finished { get; private set; }

    /// <summary>How loud it is now, from 0 to 1, for the bars on screen.</summary>
    public double Level { get; private set; }

    public void Push(ReadOnlySpan<float> samples)
    {
        foreach (var sample in samples)
        {
            // The difference between samples weighs the voice above the bass of the music.
            var change = sample - _previous;
            _previous = sample;
            _sum += change * change;
            if (++_count < Block) continue;
            Next(10 * Math.Log10(_sum / Block + 1e-12));
            _sum = _count = 0;
        }
    }

    private void Next(double db)
    {
        _recent.Enqueue(db);
        if (_recent.Count > RoomBlocks) _recent.Dequeue();
        var room = Math.Max(Quietest, _recent.Min());
        Level = Math.Clamp((db - room) / 30, 0, 1);

        // Once there is a voice, whatever is well below it is a pause, even if the music moves a lot.
        var talking = db > room + 9 && db > _voice - 14;
        if (talking)
        {
            _speech++;
            // A single drum hit isn't a word.
            if (++_run >= 2) _silence = 0;
            _voice = Math.Max(db, _voice);
        }
        else _run = 0;
        if (_run < 2 && Heard && ++_silence >= EndSilence) Finished = true;
    }
}
