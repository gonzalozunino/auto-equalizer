using AutoEqualizer.Core;
using Xunit;

public class LatestJobTests
{
    [Fact]
    public async Task ASlowOldJobNeverPublishesAfterANewerOne()
    {
        var job = new LatestJob();
        var published = new List<string>();
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        _ = job.Start(async ct =>
        {
            started.SetResult();
            await release.Task; // A player that ignores cancellation.
            if (!ct.IsCancellationRequested) published.Add("old");
        });
        await started.Task;
        var newest = job.Start(_ => { published.Add("new"); return Task.CompletedTask; });
        release.SetResult();
        await newest;
        Assert.Equal(["new"], published);
    }

    [Fact]
    public void StartingNeverWaitsForTheJob()
    {
        using var never = new ManualResetEventSlim();
        var start = new LatestJob().Start(_ => { never.Wait(TimeSpan.FromSeconds(10)); return Task.CompletedTask; });
        Assert.False(start.IsCompleted);
        never.Set();
    }

    [Fact]
    public async Task AFailedJobDoesNotStopTheNext()
    {
        var job = new LatestJob();
        await job.Start(_ => throw new IOException("no picture"));
        var ran = false;
        await job.Start(_ => { ran = true; return Task.CompletedTask; });
        Assert.True(ran);
    }
}
