using System.Collections.Concurrent;

namespace AweMultitool.Tests.Core.Concurrency;

public sealed class LatestOnlyJobTests
{
    [Fact]
    public async Task ThreeOverlappingRunsApplyOnlyTheNewestResult()
    {
        var testToken = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        using var releaseFirst = new ManualResetEventSlim();
        using var releaseSecond = new ManualResetEventSlim();
        var firstStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();

        var first = job.RunAsync(
            _ =>
            {
                firstStarted.SetResult();
                releaseFirst.Wait(CancellationToken.None);
                return 1;
            },
            applied.Enqueue);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), testToken);

        var second = job.RunAsync(
            _ =>
            {
                secondStarted.SetResult();
                releaseSecond.Wait(CancellationToken.None);
                return 2;
            },
            applied.Enqueue);
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), testToken);

        var third = job.RunAsync(_ => 3, applied.Enqueue);
        await third;
        releaseFirst.Set();
        releaseSecond.Set();
        await Task.WhenAll(first, second);

        Assert.Equal([3], applied);
    }

    [Fact]
    public async Task CancelledWorkCannotApplyAfterIgnoringItsToken()
    {
        var testToken = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = false;

        var run = job.RunAsync(
            _ =>
            {
                started.SetResult();
                release.Wait(CancellationToken.None);
                return true;
            },
            value => applied = value);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), testToken);

        job.Cancel();
        release.Set();
        await run;

        Assert.False(applied);
    }
}
