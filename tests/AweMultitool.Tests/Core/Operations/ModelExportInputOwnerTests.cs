// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks model export dependency retention through the actual shared job and explicit cleanup retries.</summary>
public sealed class ModelExportInputOwnerTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    /// <summary>A failed reader keeps caches and source owners alive, including when the completion observer also fails.</summary>
    /// <param name="observerFails">Whether the confirmed-result observer throws after ownership capture.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JobReturnsFailedOwnerAndRetriesOnlyUnfinishedDependencies(bool observerFails)
    {
        var events = new List<string>();
        var attempts = 0;
        var sourceReleases = 0;
        var cleanupFailure = new IOException("Reader retirement failed.");
        var observerFailure = new InvalidOperationException("Completion observer failed.");
        var completed = new ArchiveImagePreviewTestOwner(() => events.Add("completed"));
        var input = new ArchiveImagePreviewTestOwner(() =>
        {
            events.Add("input");
            Assert.Equal(0, sourceReleases);
            if (++attempts <= 2) throw cleanupFailure;
        });
        var cache = new ArchiveImagePreviewTestOwner(() => events.Add("cache"));
        var adapter = new ArchiveImagePreviewTestOwner(() => events.Add("adapter"));
        var source = new ArchiveImagePreviewTestOwner(() =>
        {
            sourceReleases++;
            events.Add("source");
        });
        var owner = new ModelExportInputOwner(adapter, source);
        await using var job = new OwnedSequentialJob<Action, bool>(new CaptureOperation());
        var request = new SequentialOperationRequest<Action, bool>(
            [() => owner.CaptureReturnedResources([completed, input, cache])],
            completed: _ =>
            {
                Assert.Throws<InvalidOperationException>(() => owner.CaptureReturnedResources([]));
                if (observerFails) throw observerFailure;
            });

        var result = await job.RunAsync(request, owner, TestContext.Current.CancellationToken);

        Assert.Equal(OperationJobOutcome.Faulted, result.Outcome);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Same(cleanupFailure, result.CleanupFailure);
        Assert.Same(observerFails ? observerFailure : null, result.ExecutionFailure);
        Assert.Same(owner, result.FailedInputOwner);
        Assert.Equal(["completed", "input"], events);
        Assert.Equal(0, sourceReleases);
        await job.DisposeAsync();
        Assert.Equal(1, attempts);
        var retained = Assert.IsType<ModelExportInputOwner>(result.FailedInputOwner);
        Assert.Same(cleanupFailure, await Assert.ThrowsAsync<IOException>(() => retained.DisposeAsync().AsTask()));
        Assert.Equal(["completed", "input", "input"], events);
        Assert.Equal(0, sourceReleases);
        Assert.Throws<ObjectDisposedException>(() => retained.CaptureReturnedResources([]));

        await retained.DisposeAsync();
        await retained.DisposeAsync();

        Assert.Equal(["completed", "input", "input", "input", "cache", "adapter", "source"], events);
        Assert.Equal(3, attempts);
        Assert.Equal(1, sourceReleases);
    }

    /// <summary>Empty, canceled and failed jobs release original prerequisites even when no conversion result was captured.</summary>
    /// <param name="scenario">Empty plan, pre-canceled job, handler failure, or a successfully captured empty result.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task JobWithoutReturnedResourcesStillReleasesSource(int scenario)
    {
        var events = new List<string>();
        var owner = new ModelExportInputOwner(new ArchiveImagePreviewTestOwner(() => events.Add("adapter")),
            new ArchiveImagePreviewTestOwner(() => events.Add("source")));
        var failure = new InvalidDataException("Conversion failed before returning a result.");
        var calls = 0;
        Action execute = () =>
        {
            calls++;
            if (scenario == 2) throw failure;
            owner.CaptureReturnedResources([]);
        };
        await using var job = new OwnedSequentialJob<Action, bool>(new CaptureOperation());
        var request = new SequentialOperationRequest<Action, bool>(scenario == 0 ? [] : [execute]);
        var token = scenario == 1 ? new CancellationToken(true) : TestContext.Current.CancellationToken;

        var result = await job.RunAsync(request, owner, token);

        Assert.Equal(scenario switch
        {
            1 => OperationJobOutcome.Canceled,
            2 => OperationJobOutcome.Faulted,
            _ => OperationJobOutcome.Completed
        }, result.Outcome);
        Assert.Equal(scenario is 0 or 1 ? 0 : 1, calls);
        Assert.Equal(scenario == 3 ? 1 : 0, result.Results.Count);
        Assert.Same(scenario == 2 ? failure : null, result.ExecutionFailure);
        Assert.Null(result.CleanupFailure);
        Assert.Null(result.FailedInputOwner);
        Assert.Equal(["adapter", "source"], events);
        await owner.DisposeAsync();
        Assert.Equal(["adapter", "source"], events);
    }

    /// <summary>Rejected admission leaves the original owner with the caller, whose disposal releases the source once.</summary>
    [Fact]
    public async Task RejectedAdmissionDoesNotConsumeTheCallersSourceOwner()
    {
        var releases = 0;
        var owner = new ModelExportInputOwner(new ArchiveImagePreviewTestOwner(() => releases++));
        await using var job = new OwnedSequentialJob<Action, bool>(new CaptureOperation());
        await job.DisposeAsync();
        var request = new SequentialOperationRequest<Action, bool>([() => throw new InvalidOperationException("Must not run.")]);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => job.RunAsync(request, owner, TestContext.Current.CancellationToken));

        Assert.Equal(0, releases);
        await owner.DisposeAsync();
        Assert.Equal(1, releases);
    }

    /// <summary>Concurrent disposal shares one pending prerequisite attempt and cannot release the original source early.</summary>
    [Fact]
    public async Task ConcurrentDisposalSharesTheActiveRetirementAttempt()
    {
        var sourceReleases = 0;
        var input = new BlockingOwner();
        var owner = new ModelExportInputOwner(new ArchiveImagePreviewTestOwner(() => sourceReleases++));
        owner.CaptureReturnedResources([input]);
        var firstRetirement = owner.DisposeAsync();
        var first = firstRetirement.AsTask();
        Task? second = null;
        try
        {
            await input.Entered.Task.WaitAsync(Deadline, TestContext.Current.CancellationToken);
            var secondRetirement = owner.DisposeAsync();
            second = secondRetirement.AsTask();
            Assert.Same(first, second);
            Assert.False(second.IsCompleted);
            Assert.Equal(1, input.Attempts);
            Assert.Equal(0, sourceReleases);
        }
        finally
        {
            input.Release.TrySetResult();
            await first.WaitAsync(Deadline, TestContext.Current.CancellationToken);
            if (second is not null) await second.WaitAsync(Deadline, TestContext.Current.CancellationToken);
        }
        await owner.DisposeAsync();
        Assert.Equal(1, input.Attempts);
        Assert.Equal(1, sourceReleases);
    }

    /// <summary>Runs only the captured conversion boundary while using the production shared job for ownership and observers.</summary>
    private sealed class CaptureOperation : IExecutableOperation<Action, bool>
    {
        /// <summary>Executes the supplied boundary under the original job cancellation token.</summary>
        /// <param name="request">The controlled conversion/capture action.</param><param name="cancellationToken">The actual job token.</param>
        /// <returns>A confirmed result only when the action returned normally.</returns>
        public Task<bool> ExecuteAsync(Action request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request();
            return Task.FromResult(true);
        }
    }

    /// <summary>Exposes a deterministic pending prerequisite without sleeps or another disposal implementation.</summary>
    private sealed class BlockingOwner : IAsyncDisposable
    {
        /// <summary>Signals entry into the actual ordered disposal call.</summary>
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Allows the test to release the pending prerequisite.</summary>
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Counts calls before the pending task is returned.</summary>
        internal int Attempts { get; private set; }

        /// <summary>Waits for explicit test release so concurrent owner disposal can be observed.</summary>
        /// <returns>The same pending completion gate for this prerequisite.</returns>
        public ValueTask DisposeAsync()
        {
            Attempts++;
            Entered.TrySetResult();
            return new ValueTask(Release.Task);
        }
    }
}
