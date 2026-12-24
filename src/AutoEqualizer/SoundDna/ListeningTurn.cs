using AutoEqualizer.Core.Voice;

namespace AutoEqualizer.SoundDna;

/// <summary>One press of the microphone: what it has recorded so far. The microphone fills it from its own thread.</summary>
internal sealed class ListeningTurn : IDisposable
{
    private readonly List<float> _samples = [];
    private readonly SpeechEndDetector _speech = new();
    private readonly CancellationTokenSource _cancel = new();
    private volatile bool _stopped, _failed;

    public ListeningTurn() => Token = _cancel.Token;

    public CancellationToken Token { get; }
    public bool Stopped { get => _stopped; set => _stopped = value; }
    public bool Failed { get => _failed; set => _failed = value; }

    public bool Heard { get { lock (_samples) return _speech.Heard; } }
    public bool Finished { get { lock (_samples) return _speech.Finished; } }
    public double Level { get { lock (_samples) return _speech.Level; } }
    public int Length { get { lock (_samples) return _samples.Count; } }

    public void Hear(float[] samples)
    {
        lock (_samples)
        {
            _samples.AddRange(samples);
            _speech.Push(samples);
        }
    }

    public float[] Samples()
    {
        lock (_samples) return [.. _samples];
    }

    public void Cancel() => _cancel.Cancel();

    public void Dispose() => _cancel.Dispose();
}
