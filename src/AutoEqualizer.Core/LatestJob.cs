namespace AutoEqualizer.Core;

/// <summary>
/// Runs background work where only the newest request matters. Starting one cancels the one before, and they never
/// overlap, so a slow old one can't finish after a newer one. Starting never waits.
/// </summary>
public sealed class LatestJob
{
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private Task _last = Task.CompletedTask;

    /// <summary>The job must check its token before publishing a result. Its exceptions are swallowed.</summary>
    public Task Start(Func<CancellationToken, Task> job)
    {
        lock (_gate)
        {
            _current?.Cancel();
            _current = new CancellationTokenSource();
            var (previous, token) = (_last, _current.Token);
            return _last = Task.Run(() => RunAsync(previous, job, token));
        }
    }

    public void Cancel()
    {
        lock (_gate) _current?.Cancel();
    }

    private static async Task RunAsync(Task previous, Func<CancellationToken, Task> job, CancellationToken ct)
    {
        await previous.ConfigureAwait(false);
        if (ct.IsCancellationRequested) return;
        try
        {
            await job(ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Cancelled or failed; the next request starts clean.
        }
    }
}
