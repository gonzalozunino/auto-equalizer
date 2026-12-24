using System.Diagnostics;
using System.Windows.Threading;

namespace AutoEqualizer.SoundDna;

/// <summary>
/// Runs an action at most ten times a second however often it is requested, and always once more after the last request.
/// For the UI thread.
/// </summary>
internal sealed class PreviewThrottle
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private readonly Action _action;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Normal);
    private readonly Stopwatch _sinceLast = new();

    public PreviewThrottle(Action action)
    {
        _action = action;
        _timer.Tick += (_, _) =>
        {
            // WPF can tick just before the deadline. Re-arm for the remainder, not another full interval.
            _timer.Stop();
            Request();
        };
    }

    public void Request()
    {
        if (_sinceLast.IsRunning && _sinceLast.Elapsed < Interval) RunLater();
        else RunNow();
    }

    /// <summary>For an explicit click: doesn't wait, and replaces whatever was waiting.</summary>
    public void RunNow()
    {
        _timer.Stop();
        _sinceLast.Restart();
        _action();
        _sinceLast.Restart(); // A slow action gets its rest too.
    }

    public void RunLater()
    {
        if (_timer.IsEnabled) return;
        var wait = Interval - _sinceLast.Elapsed;
        _timer.Interval = wait > TimeSpan.Zero ? TimeSpan.FromMilliseconds(Math.Ceiling(wait.TotalMilliseconds)) : Interval;
        _timer.Start();
    }

    /// <summary>Drops the waiting run. True if there was one.</summary>
    public bool Cancel()
    {
        var waiting = _timer.IsEnabled;
        _timer.Stop();
        return waiting;
    }
}
