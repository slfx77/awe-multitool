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

    /// <summary>Context-bound preparation starts inline, returns while suspended, and publishes after controlled completion.</summary>
    [Fact]
    public async Task AsyncPreparationStartsOnTheCallingContextWithoutBlocking()
    {
        var token = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callingThread = Environment.CurrentManagedThreadId;
        var callingContext = SynchronizationContext.Current;
        var preparationThread = -1;
        SynchronizationContext? preparationContext = null;
        var applied = new ConcurrentQueue<int>();
        var run = job.RunOnContextAsync(async _ =>
        {
            preparationThread = Environment.CurrentManagedThreadId;
            preparationContext = SynchronizationContext.Current;
            return await release.Task;
        }, applied.Enqueue, token);
        try
        {
            Assert.Equal(callingThread, preparationThread);
            Assert.Same(callingContext, preparationContext);
            Assert.False(run.IsCompleted);
            Assert.Empty(applied);
            release.SetResult(7);
            await run.WaitAsync(WorkerStartTimeout, token);
            Assert.Equal([7], applied);
        }
        finally
        {
            release.TrySetResult(7);
            await run.WaitAsync(WorkerStartTimeout, CancellationToken.None);
        }
    }

    /// <summary>A folder scan admitted while direct-file preparation is suspended retains publication rights when the older clear completes.</summary>
    [Fact]
    public async Task NewerWorkerRequestSupersedesWaitingContextPreparation()
    {
        var token = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();
        var direct = job.RunOnContextAsync(_ => release.Task, applied.Enqueue, token);
        Task? folder = null;
        try
        {
            folder = job.RunAsync(_ => 2, applied.Enqueue, token);
            await folder.WaitAsync(WorkerStartTimeout, token);
            release.SetResult(1);
            await direct.WaitAsync(WorkerStartTimeout, token);
            Assert.Equal([2], applied);
        }
        finally
        {
            release.TrySetResult(1);
            await direct.WaitAsync(WorkerStartTimeout, CancellationToken.None);
            if (folder is not null) await folder.WaitAsync(WorkerStartTimeout, CancellationToken.None);
        }
    }

    /// <summary>A direct-file request supersedes a worker scan even when that scan ignores its replacement cancellation.</summary>
    [Fact]
    public async Task NewerContextPreparationSupersedesCancellationIgnoringWorker()
    {
        var token = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();
        var folder = job.RunAsync(_ =>
        {
            started.SetResult();
            release.Wait(token);
            return 1;
        }, applied.Enqueue);
        Task? direct = null;
        try
        {
            await started.Task.WaitAsync(WorkerStartTimeout, token);
            direct = job.RunOnContextAsync(_ => Task.FromResult(2), applied.Enqueue, token);
            await direct.WaitAsync(WorkerStartTimeout, token);
            release.Set();
            await folder.WaitAsync(WorkerStartTimeout, token);
            Assert.Equal([2], applied);
        }
        finally
        {
            release.Set();
            await folder.WaitAsync(WorkerStartTimeout, CancellationToken.None);
            if (direct is not null) await direct.WaitAsync(WorkerStartTimeout, CancellationToken.None);
        }
    }

    /// <summary>Two asynchronous preview clears may finish in reverse order without restoring the older direct catalog.</summary>
    [Fact]
    public async Task ContextPreparationsFinishingInReverseOrderPublishOnlyTheNewest()
    {
        var token = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        var releaseFirst = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();
        var first = job.RunOnContextAsync(_ => releaseFirst.Task, applied.Enqueue, token);
        var second = job.RunOnContextAsync(_ => releaseSecond.Task, applied.Enqueue, token);
        try
        {
            releaseSecond.SetResult(2);
            await second.WaitAsync(WorkerStartTimeout, token);
            releaseFirst.SetResult(1);
            await first.WaitAsync(WorkerStartTimeout, token);
            Assert.Equal([2], applied);
        }
        finally
        {
            releaseFirst.TrySetResult(1);
            releaseSecond.TrySetResult(2);
            await Task.WhenAll(first, second).WaitAsync(WorkerStartTimeout, CancellationToken.None);
        }
    }

    /// <summary>Cancellation or disposal suppresses a suspended preparation that ignores cancellation; only cancellation permits a later request.</summary>
    /// <param name="dispose">Whether to end the job lifetime instead of cancelling its current request.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelOrDisposePreventsWaitingContextPublication(bool dispose)
    {
        var token = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();
        var run = job.RunOnContextAsync(_ => release.Task, applied.Enqueue, token);
        Task? next = null;
        try
        {
            if (dispose) job.Dispose();
            else job.Cancel();
            release.SetResult(1);
            await run.WaitAsync(WorkerStartTimeout, token);
            Assert.Empty(applied);
            var nextStarted = false;
            next = job.RunOnContextAsync(_ =>
            {
                nextStarted = true;
                return Task.FromResult(2);
            }, applied.Enqueue, token);
            await next.WaitAsync(WorkerStartTimeout, token);
            Assert.Equal(!dispose, nextStarted);
            if (dispose) Assert.Empty(applied);
            else Assert.Equal([2], applied);
        }
        finally
        {
            release.TrySetResult(1);
            await run.WaitAsync(WorkerStartTimeout, CancellationToken.None);
            if (next is not null) await next.WaitAsync(WorkerStartTimeout, CancellationToken.None);
        }
    }

    /// <summary>An old asynchronous failure after cancellation cannot report an error or retire the still-waiting replacement.</summary>
    [Fact]
    public async Task LateContextFailureCannotRetireAReplacementRequest()
    {
        var token = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        var releaseOld = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseNew = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();
        var old = job.RunOnContextAsync(_ => releaseOld.Task, applied.Enqueue, token);
        job.Cancel();
        var current = job.RunOnContextAsync(_ => releaseNew.Task, applied.Enqueue, token);
        try
        {
            releaseOld.SetException(new IOException("Retired preview cleanup failed."));
            await old.WaitAsync(WorkerStartTimeout, token);
            Assert.Empty(applied);
            Assert.False(current.IsCompleted);
            releaseNew.SetResult(2);
            await current.WaitAsync(WorkerStartTimeout, token);
            Assert.Equal([2], applied);
        }
        finally
        {
            releaseOld.TrySetResult(1);
            releaseNew.TrySetResult(2);
            await Task.WhenAll(old, current).WaitAsync(WorkerStartTimeout, CancellationToken.None);
        }
    }

    /// <summary>The owning caller receives an asynchronous preparation failure while the request remains current.</summary>
    [Fact]
    public async Task CurrentContextPreparationFailureReachesTheCaller()
    {
        var token = TestContext.Current.CancellationToken;
        using var job = new LatestOnlyJob();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();
        var failure = new IOException("Current preview cleanup failed.");
        var run = job.RunOnContextAsync(_ => release.Task, applied.Enqueue, token);
        release.SetException(failure);
        var observed = await Assert.ThrowsAsync<IOException>(() => run.WaitAsync(WorkerStartTimeout, token));
        Assert.Same(failure, observed);
        Assert.Empty(applied);
    }

    /// <summary>A linked source lifetime can cancel context-bound preparation without relying on decoder or cleanup cooperation.</summary>
    [Fact]
    public async Task SourceCancellationPreventsWaitingContextPublication()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var job = new LatestOnlyJob();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new ConcurrentQueue<int>();
        var run = job.RunOnContextAsync(_ => release.Task, applied.Enqueue, source.Token);
        try
        {
            await source.CancelAsync();
            release.SetResult(1);
            await run.WaitAsync(WorkerStartTimeout, token);
            Assert.Empty(applied);
        }
        finally
        {
            release.TrySetResult(1);
            await run.WaitAsync(WorkerStartTimeout, CancellationToken.None);
        }
    }

    /// <summary>An already-canceled owning lifetime skips preparation and publication without preventing a subsequent independent request.</summary>
    [Fact]
    public async Task SourceCanceledBeforeAdmissionSkipsContextPreparation()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var job = new LatestOnlyJob();
        var prepared = false;
        var applied = new ConcurrentQueue<int>();
        await source.CancelAsync();
        var skipped = job.RunOnContextAsync(_ =>
        {
            prepared = true;
            return Task.FromResult(1);
        }, applied.Enqueue, source.Token);
        await skipped.WaitAsync(WorkerStartTimeout, token);
        Assert.False(prepared);
        Assert.Empty(applied);
        await job.RunOnContextAsync(_ => Task.FromResult(2), applied.Enqueue, token)
            .WaitAsync(WorkerStartTimeout, token);
        Assert.Equal([2], applied);
    }
}
