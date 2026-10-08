using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Xunit;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Verifies source replacement, refresh, cancellation, and lease ownership independently of WinUI.</summary>
public sealed class ExploreWorkspaceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AweExplore-" + Guid.NewGuid().ToString("N"));

    public ExploreWorkspaceTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public async Task ReplacementCancelsPreviousGenerationAndRetainsItsLeasedReader()
    {
        var token = TestContext.Current.CancellationToken;
        var first = Directory.CreateDirectory(Path.Combine(_root, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(_root, "second")).FullName;
        await File.WriteAllTextAsync(Path.Combine(first, "asset.txt"), "first", token);
        await using var workspace = new ExploreWorkspace();
        var changes = 0;
        workspace.Changed += (_, _) => changes++;
        await workspace.OpenFolderAsync(first, cancellationToken: token);
        await using var lease = workspace.Session.AcquireCurrent();
        Assert.NotNull(lease);
        var previous = lease.Snapshot;
        await workspace.OpenFolderAsync(second, cancellationToken: token);
        Assert.Equal(2, changes);
        Assert.Equal(second, workspace.Folder);
        Assert.True(previous.CancellationToken.IsCancellationRequested);
        Assert.False(workspace.Session.IsCurrent(previous));
        await using var stream = await previous.Source.OpenReadAsync(new AssetReference(previous.Source.Id, "asset.txt"), token);
        using var reader = new StreamReader(stream);
        Assert.Equal("first", await reader.ReadToEndAsync(token));
    }

    [Fact]
    public async Task RetirementCallbackFailureDoesNotDisposeThePublishedSource()
    {
        var token = TestContext.Current.CancellationToken;
        var first = Directory.CreateDirectory(Path.Combine(_root, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(_root, "second")).FullName;
        await File.WriteAllTextAsync(Path.Combine(second, "asset.txt"), "second", token);
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenFolderAsync(first, cancellationToken: token);
        await using var lease = workspace.Session.AcquireCurrent();
        using var registration = lease!.Snapshot.CancellationToken.Register(() => throw new InvalidOperationException("retirement callback"));
        await Assert.ThrowsAsync<AggregateException>(() => workspace.OpenFolderAsync(second, cancellationToken: token));
        Assert.Equal(second, workspace.Folder);
        var current = workspace.Session.Current!;
        await using var stream = await current.Source.OpenReadAsync(new AssetReference(current.Source.Id, "asset.txt"), token);
        using var reader = new StreamReader(stream);
        Assert.Equal("second", await reader.ReadToEndAsync(token));
    }

    [Fact]
    public async Task ReopeningSamePathIsStableButRefreshCreatesNewGeneration()
    {
        var token = TestContext.Current.CancellationToken;
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenFolderAsync(_root, cancellationToken: token);
        var previous = workspace.Session.Current;
        await workspace.OpenFolderAsync(_root, cancellationToken: token);
        Assert.Same(previous, workspace.Session.Current);
        await workspace.OpenFolderAsync(_root, refresh: true, cancellationToken: token);
        Assert.NotSame(previous, workspace.Session.Current);
        Assert.True(previous!.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public async Task InvalidOrCanceledOpenPreservesTheExistingSource()
    {
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenFolderAsync(_root, cancellationToken: TestContext.Current.CancellationToken);
        var original = workspace.Session.Current;
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => workspace.OpenFolderAsync(Path.Combine(_root, "missing"), cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => workspace.OpenFolderAsync(_root, true, new CancellationToken(true)));
        Assert.Same(original, workspace.Session.Current);
        Assert.False(original!.CancellationToken.IsCancellationRequested);
    }

    /// <summary>Shares the active session cleanup and leaves failed or canceled cleanup available to an explicit retry.</summary>
    /// <param name="cancelCleanup">Whether the first underlying cleanup is canceled rather than faulted.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposalSharesAndRetriesUnfinishedSessionCleanup(bool cancelCleanup)
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new RetryableSource(_root, first.Task, retry.Task);
        await using var workspace = new ExploreWorkspace();
        await workspace.Session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        try
        {
            var cleanup = StartDisposal(workspace);
            var joined = StartDisposal(workspace);
            using var cancellation = new CancellationTokenSource();
            var failure = new IOException("Workspace source cleanup failed.");
            try
            {
                Assert.Same(cleanup, joined);
                Assert.False(workspace.IsRetired);
                Assert.False(cleanup.IsCompleted);
                Assert.Equal(1, source.DisposalCalls);
                await Assert.ThrowsAsync<ObjectDisposedException>(() => workspace.OpenFolderAsync(_root,
                    cancellationToken: TestContext.Current.CancellationToken));
            }
            finally
            {
                if (cancelCleanup)
                {
                    await cancellation.CancelAsync();
                    first.TrySetCanceled(cancellation.Token);
                }
                else first.TrySetException(failure);
            }
            var observed = await Record.ExceptionAsync(() => cleanup.WaitAsync(TimeSpan.FromSeconds(10),
                TestContext.Current.CancellationToken));
            if (cancelCleanup)
            {
                var canceled = Assert.IsAssignableFrom<OperationCanceledException>(observed);
                Assert.Equal(cancellation.Token, canceled.CancellationToken);
            }
            else Assert.Same(failure, observed);
            Assert.False(workspace.IsRetired);
            var second = StartDisposal(workspace);
            try
            {
                Assert.Same(second, StartDisposal(workspace));
                Assert.False(second.IsCompleted);
                Assert.Equal(2, source.DisposalCalls);
            }
            finally { retry.TrySetResult(); }
            await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.True(workspace.IsRetired);
            await workspace.DisposeAsync();
            Assert.Equal(2, source.DisposalCalls);
        }
        finally
        {
            first.TrySetResult();
            retry.TrySetResult();
        }
    }

    /// <summary>A prior cancellation callback error is observable once but cannot permanently block retired ownership.</summary>
    [Fact]
    public async Task CallbackFailureDoesNotPermanentlyBlockRetirement()
    {
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenFolderAsync(_root, cancellationToken: TestContext.Current.CancellationToken);
        var callbackFailure = new IOException("Cancellation callback failed.");
        var calls = 0;
        using var callback = workspace.Session.Current!.CancellationToken.Register(() =>
        {
            calls++;
            throw callbackFailure;
        });
        var failure = await Assert.ThrowsAsync<AggregateException>(async () => await workspace.DisposeAsync());
        Assert.Contains(callbackFailure, failure.Flatten().InnerExceptions);
        Assert.False(workspace.IsRetired);
        await workspace.DisposeAsync();
        Assert.True(workspace.IsRetired);
        Assert.Equal(1, calls);
    }

    /// <summary>A retired or replaced session leaves failed final catalog cleanup reachable through its retained loader.</summary>
    [Fact]
    public async Task CatalogCleanupRetryRemainsReachableAfterWorkspaceRetires()
    {
        var failure = new IOException("Catalog final-lease cleanup failed.");
        var source = new RetryableSource(_root, Task.FromException(failure), Task.FromException(failure));
        await using var workspace = new ExploreWorkspace();
        await workspace.Session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        await using var loader = new BrowserSourceLoad();
        var finishLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var load = loader.EnsureAsync(workspace.Session.Current!, _ => finishLoad.Task);
        try
        {
            await workspace.DisposeAsync();
            Assert.True(workspace.IsRetired);
            Assert.Equal(0, source.DisposalCalls);
        }
        finally { finishLoad.TrySetResult(); }
        Assert.NotNull(await Record.ExceptionAsync(() => load.WaitAsync(TimeSpan.FromSeconds(10),
            TestContext.Current.CancellationToken)));
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () => await loader.DisposeAsync()));
        Assert.False(loader.IsRetired);
        await loader.DisposeAsync();
        Assert.True(loader.IsRetired);
        Assert.True(workspace.IsRetired);
        Assert.Equal(3, source.DisposalCalls);
    }

    /// <summary>Consumes one disposal value task exactly once while exposing the task shared by overlapping callers.</summary>
    /// <param name="workspace">The owner whose next retirement attempt is requested.</param>
    /// <returns>The task for this individual disposal call.</returns>
    private static Task StartDisposal(ExploreWorkspace workspace)
    {
        var disposal = workspace.DisposeAsync();
        return disposal.AsTask();
    }

    /// <summary>Provides real folder payload behavior with independently controlled cleanup attempts.</summary>
    /// <param name="directory">The existing test folder.</param>
    /// <param name="attempts">Outcomes for initial cleanup attempts, followed by successful cleanup.</param>
    private sealed class RetryableSource(string directory, params Task[] attempts) : IAssetSource
    {
        private readonly FolderAssetSource _inner = new(directory);
        private int _disposalCalls;

        /// <summary>Counts actual cleanup calls rather than workspace callers.</summary>
        internal int DisposalCalls => Volatile.Read(ref _disposalCalls);

        /// <inheritdoc />
        public string Id => _inner.Id;

        /// <inheritdoc />
        public string DisplayName => _inner.DisplayName;

        /// <inheritdoc />
        public StringComparer PathComparer => _inner.PathComparer;

        /// <inheritdoc />
        public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null, CancellationToken cancellationToken = default) =>
            _inner.EnumerateAsync(prefix, cancellationToken);

        /// <inheritdoc />
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default) =>
            _inner.OpenReadAsync(reference, cancellationToken);

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            var attempt = Interlocked.Increment(ref _disposalCalls) - 1;
            if (attempt < attempts.Length) await attempts[attempt];
            await _inner.DisposeAsync();
        }
    }
}
