using System.Collections.Concurrent;

namespace AweMultitool.Tests.Core.Concurrency;

public sealed class LatestOnlyJobTests
{
    [Fact]
    public async Task SourceCancellationPreventsAnObsoleteResultFromApplying()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var job = new LatestOnlyJob();
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = false;
        var work = job.RunAsync(_ => { started.SetResult(); release.Wait(token); return true; }, value => applied = value, source.Token);
        await started.Task.WaitAsync(WorkerStartTimeout, token);
        await source.CancelAsync();
        release.Set();
        await work;
        Assert.False(applied);
    }

    // This is a worker-start guard, not a scheduling-performance assertion. The complete corpus
    // suite can legitimately keep the shared pool busy for longer than five seconds.
    private static readonly TimeSpan WorkerStartTimeout = TimeSpan.FromSeconds(30);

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
        await firstStarted.Task.WaitAsync(WorkerStartTimeout, testToken);

        var second = job.RunAsync(
            _ =>
            {
                secondStarted.SetResult();
                releaseSecond.Wait(CancellationToken.None);
                return 2;
            },
            applied.Enqueue);
        await secondStarted.Task.WaitAsync(WorkerStartTimeout, testToken);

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
        await started.Task.WaitAsync(WorkerStartTimeout, testToken);

        job.Cancel();
        release.Set();
        await run;

        Assert.False(applied);
    }

    /// <summary>A stopped preview can start new work while a cancellation-ignoring predecessor still owns its cleanup.</summary>
    [Fact]
    public async Task CancelThenRestartDoesNotLetAnOldFailureRetireTheNewRequest()
    {
        var token = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        using var releaseOld = new ManualResetEventSlim();
        using var releaseNew = new ManualResetEventSlim();
        var oldStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var newStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();
        var old = job.RunAsync<int>(_ =>
        {
            oldStarted.SetResult();
            releaseOld.Wait(token);
            throw new IOException("A retired read failed after cancellation.");
        }, applied.Enqueue, token);
        Task? current = null;
        try
        {
            await oldStarted.Task.WaitAsync(WorkerStartTimeout, token);
            job.Cancel();
            current = job.RunAsync(_ =>
            {
                newStarted.SetResult();
                releaseNew.Wait(token);
                return 2;
            }, applied.Enqueue, token);
            await newStarted.Task.WaitAsync(WorkerStartTimeout, token);
            releaseOld.Set();
            await old;
            Assert.Empty(applied);
            releaseNew.Set();
            await current;
            Assert.Equal([2], applied);
        }
        finally
        {
            releaseOld.Set();
            releaseNew.Set();
            await old;
            if (current is not null) await current;
        }
    }
}
