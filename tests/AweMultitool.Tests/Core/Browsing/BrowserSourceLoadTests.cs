using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises same-source joining and actual BrowserSession lease retirement with deterministic pending callbacks.</summary>
public sealed class BrowserSourceLoadTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>Loaded, visibility and explicit-open callers join one publication, including synchronous reentry.</summary>
    [Fact]
    public async Task ReentrantAndExplicitCallersJoinOneCatalogLoad()
    {
        await using var session = new BrowserSession();
        var source = new BrowserSourceLoadTestSource();
        await session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        var snapshot = session.Current!;
        var owner = new BrowserSourceLoad();
        var publish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? reentered = null;
        var calls = 0;
        var applied = false;
        var first = owner.EnsureAsync(snapshot, async token =>
        {
            calls++;
            reentered = owner.EnsureAsync(snapshot, _ => throw new InvalidOperationException("Duplicate load."));
            await publish.Task;
            applied = true;
        });
        var explicitOpen = owner.EnsureAsync(snapshot, _ => throw new InvalidOperationException("Duplicate explicit load."));
        try
        {
            Assert.Same(first, reentered);
            Assert.Same(first, explicitOpen);
            Assert.False(first.IsCompleted);
            Assert.False(applied);
            Assert.Equal(1, calls);
        }
        finally { publish.TrySetResult(); }
        await first.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.True(applied);
        Assert.Same(first, owner.EnsureAsync(snapshot, _ => throw new InvalidOperationException("Successful generation reloaded.")));
        await session.DisposeAsync();
        Assert.Equal(1, source.DisposalCalls);
    }

    /// <summary>Equal numeric generations in separate sessions never share an unrelated load.</summary>
    [Fact]
    public async Task SnapshotIdentitySeparatesEqualGenerationNumbers()
    {
        await using var firstSession = new BrowserSession();
        await using var secondSession = new BrowserSession();
        await firstSession.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        await secondSession.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        Assert.Equal(firstSession.Current!.Generation, secondSession.Current!.Generation);
        var owner = new BrowserSourceLoad();
        var calls = 0;
        var first = owner.EnsureAsync(firstSession.Current, _ => { calls++; return Task.CompletedTask; });
        var second = owner.EnsureAsync(secondSession.Current, _ => { calls++; return Task.CompletedTask; });
        await Task.WhenAll(first, second);
        Assert.NotSame(first, second);
        Assert.Equal(2, calls);
    }

    /// <summary>Source replacement cancels joined work, but completion waits for the actual last source lease.</summary>
    [Fact]
    public async Task JoinedCompletionIncludesDelayedLeaseCleanup()
    {
        await using var session = new BrowserSession();
        var source = new BrowserSourceLoadTestSource(delayDisposal: true);
        await session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        var snapshot = session.Current!;
        var finishLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = new BrowserSourceLoad();
        var first = owner.EnsureAsync(snapshot, _ => finishLoad.Task);
        var joined = owner.EnsureAsync(snapshot, _ => throw new InvalidOperationException("Duplicate load."));
        await session.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        try
        {
            Assert.Equal(0, source.DisposalCalls);
            finishLoad.SetResult();
            await source.DisposalEntered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
            Assert.False(first.IsCompleted);
            Assert.False(joined.IsCompleted);
            Assert.Equal(1, source.DisposalCalls);
        }
        finally { finishLoad.TrySetResult(); source.ReleaseDisposal(); }
        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(snapshot.CancellationToken, canceled.CancellationToken);
        Assert.True(first.IsCanceled);
        Assert.Same(first, joined);
    }

    /// <summary>A failed attempt is observable and a subsequent request may load the same current snapshot again.</summary>
    [Fact]
    public async Task FailedLoadAllowsRetryForTheSameSnapshot()
    {
        await using var session = new BrowserSession();
        await session.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        var owner = new BrowserSourceLoad();
        var failure = new IOException("Catalog read failed.");
        var first = owner.EnsureAsync(session.Current!, _ => throw failure);
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => first));
        var retry = owner.EnsureAsync(session.Current!, _ => Task.CompletedTask);
        await retry;
        Assert.NotSame(first, retry);
        Assert.Same(retry, owner.EnsureAsync(session.Current!, _ => throw failure));
    }

    /// <summary>An obsolete load's late failure cannot discard the replacement source's pending or successful task.</summary>
    [Fact]
    public async Task OldFailureCannotEraseReplacementLoad()
    {
        await using var session = new BrowserSession();
        await session.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        var owner = new BrowserSourceLoad();
        var oldWork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = owner.EnsureAsync(session.Current!, _ => oldWork.Task);
        await session.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        var replacement = session.Current!;
        var newWork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = owner.EnsureAsync(replacement, _ => newWork.Task);
        var failure = new IOException("Obsolete read failed after replacement.");
        try
        {
            oldWork.SetException(failure);
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => old));
            Assert.Same(current, owner.EnsureAsync(replacement, _ => throw new InvalidOperationException("Replacement restarted.")));
            Assert.False(current.IsCompleted);
        }
        finally { oldWork.TrySetResult(); newWork.TrySetResult(); }
        await current;
        Assert.Same(current, owner.EnsureAsync(replacement, _ => throw failure));
    }

    /// <summary>An unrelated cancellation exception remains a fault, even when source replacement happens concurrently.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentCancellationRemainsObservable(bool replaceSource)
    {
        await using var session = new BrowserSession();
        await session.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        var owner = new BrowserSourceLoad();
        using var unrelated = new CancellationTokenSource();
        unrelated.Cancel();
        var failure = new OperationCanceledException(unrelated.Token);
        var work = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = owner.EnsureAsync(session.Current!, _ => work.Task);
        if (replaceSource) await session.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        work.SetException(failure);
        Assert.Same(failure, await Assert.ThrowsAsync<OperationCanceledException>(() => task));
        Assert.True(task.IsFaulted);
        Assert.False(task.IsCanceled);
    }

    /// <summary>A load failure and the source's last-owner cleanup failure are both retained.</summary>
    [Fact]
    public async Task CleanupFailureDoesNotReplaceLoadFailure()
    {
        await using var session = new BrowserSession();
        var source = new BrowserSourceLoadTestSource(delayDisposal: true);
        await session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        var owner = new BrowserSourceLoad();
        var work = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = owner.EnsureAsync(session.Current!, _ => work.Task);
        await session.ReplaceAsync(new BrowserSourceLoadTestSource(), TestContext.Current.CancellationToken);
        var primary = new IOException("Catalog failed.");
        var cleanup = new IOException("Source disposal failed.");
        work.SetException(primary);
        try { await source.DisposalEntered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken); }
        finally { source.FailDisposal(cleanup); }
        var failure = await Assert.ThrowsAsync<AggregateException>(() => task);
        Assert.Equal(new Exception[] { primary, cleanup }, failure.InnerExceptions);
        Assert.Equal(1, source.DisposalCalls);
    }
}
