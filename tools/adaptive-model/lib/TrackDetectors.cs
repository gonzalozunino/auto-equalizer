using AutoEqualizer.Core.AdaptiveModel;

/// <summary>Follows one session and says which bands the host should be cutting.</summary>
internal interface ISessionDetector
{
    Decision Now { get; }
    void UseDevice(string device);
    void Hear(SpectrumFrame frame);

    /// <param name="cut">Which cuts were on while the track played. They only change between tracks here.</param>
    void EndTrack(Track track, int cut);
}

/// <summary>A single-track detector: it decides every second and knows nothing about tracks.</summary>
internal sealed class EverySecond(Func<IDetector> create) : ISessionDetector
{
    private readonly SpectrumFrame[] _history = new SpectrumFrame[ToneWindow.MaxFrames];
    private IDetector _detector = create();
    private int _count;

    public Decision Now { get; private set; }

    public void UseDevice(string device) => (_detector, _count, Now) = (create(), 0, default);

    public void Hear(SpectrumFrame frame)
    {
        if (_count == _history.Length)
            Array.Copy(_history, 1, _history, 0, --_count);
        _history[_count++] = frame;
        Now = _detector.Next(_history.AsSpan(0, _count));
    }

    public void EndTrack(Track track, int cut) { }
}

/// <summary>What a multi-track detector turns the combined estimates into.</summary>
internal enum Evidence
{
    /// <summary>No learning: the shares themselves, as in the fixed rule.</summary>
    Rules,

    /// <summary>The scores of the single-track <see cref="TonePredictor"/>.</summary>
    Predictor,

    /// <summary>A regression of its own on the combined ratios and how much the tracks differ.</summary>
    Learned,
}

/// <summary>Weights for bias, own band, other band and spread of the own band.</summary>
internal sealed record TrackModel(double[] Bass, double[] High);

internal sealed record TrackMethod(Evidence Evidence, int Size, bool Trimmed)
{
    // With 3 tracks, leaving out the highest and the lowest is the median.
    public static readonly TrackMethod[] All = [.. Enum.GetValues<Evidence>().SelectMany(evidence =>
        new[] { (3, false), (5, false), (5, true), (10, false), (10, true) }.Select(x => new TrackMethod(evidence, x.Item1, x.Item2)))];

    public string Name => $"{Evidence}, {Size} tracks, {(Trimmed ? "trimmed mean" : "median")}";
}

/// <summary>Decides after each track from the last few different ones.</summary>
internal sealed class AfterTracks(TrackMethod method, TrackModel? model, double bassOn, double highOn) : ISessionDetector
{
    private readonly TrackWindow _window = new(method.Size, method.Trimmed);
    private readonly List<(int Track, ToneEstimate Estimate)> _recent = [];

    public Decision Now { get; private set; }

    public void UseDevice(string device)
    {
        if (!_window.UseDevice(device))
            return;
        _recent.Clear();
        Now = default;
    }

    public void Hear(SpectrumFrame frame) { }

    public void EndTrack(Track track, int cut)
    {
        var estimates = track.Estimates[cut];
        var estimate = method.Evidence switch { Evidence.Rules => estimates.Shares, Evidence.Predictor => estimates.Scores, _ => estimates.Ratios };
        if (estimate is not { } value)
            return;
        _window.Add(track.Source.Seed, value);
        _recent.RemoveAll(r => r.Track == track.Source.Seed);
        _recent.Add((track.Source.Seed, value));
        if (_recent.Count > method.Size)
            _recent.RemoveAt(0);
        if (Values is not { } values)
            return;
        Now = new(Follow(Now.Bass, values.Bass, bassOn, high: false), Follow(Now.High, values.High, highOn, high: true));
    }

    /// <summary>What is compared with the on levels, or null while there are too few tracks.</summary>
    public ToneEstimate? Values
    {
        get
        {
            if (_window.Combined is not { } combined || model == null)
                return _window.Combined;
            var inputs = Inputs(combined);
            return new ToneEstimate(Training.Dot(model.Bass, inputs.Bass), Training.Dot(model.High, inputs.High));
        }
    }

    public (double[] Bass, double[] High) Inputs(ToneEstimate combined) => (
        [1, combined.Bass, combined.High, _recent.Average(r => Math.Abs(r.Estimate.Bass - combined.Bass))],
        [1, combined.High, combined.Bass, _recent.Average(r => Math.Abs(r.Estimate.High - combined.High))]);

    /// <summary>
    /// The off level is 2.5 dB under the on level: more than the host's own 2 dB cut takes away. The single-track
    /// detectors need a wider gap, because one second or one song varies more than several songs do together.
    /// </summary>
    private bool Follow(bool isOn, double value, double on, bool high)
    {
        if (!isOn)
            return value >= on;
        var step = 2.5 * Math.Log(10) / 10;
        if (method.Evidence == Evidence.Rules)
        {
            var odds = on / Math.Max(1 - on, 1e-9) * Math.Exp(-step);
            return value >= odds / (1 + odds);
        }
        var weight = method.Evidence == Evidence.Predictor ? (high ? ToneModel.High : ToneModel.Bass).Weight
            : model == null ? 0 : Math.Max(high ? model.High[1] : model.Bass[1], 0.5);
        return value >= on - weight * step;
    }
}
