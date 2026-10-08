// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks that a public model cleanup failure carries the actual unfinished dependency chain into explicit retries.</summary>
public sealed class ModelSourceRetirementExceptionTests
{
    /// <summary>The returned failure preserves original exceptions and releases the source only after its failed reader succeeds.</summary>
    /// <param name="executionFailed">Whether the operation also failed before input retirement began.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainedOwnerRetriesDependenciesBeforeReleasingSource(bool executionFailed)
    {
        var events = new List<string>();
        var attempts = 0;
        var cleanup = new IOException("Original reader retirement failed.");
        var execution = executionFailed ? new InvalidDataException("Original conversion failed.") : null;
        var source = new ArchiveImagePreviewTestOwner(() => events.Add("source"));
        var reader = new ArchiveImagePreviewTestOwner(() =>
        {
            Assert.DoesNotContain("source", events);
            events.Add("reader");
            if (++attempts <= 2) throw cleanup;
        });
        var owner = new ModelExportInputOwner(source);
        owner.CaptureReturnedResources([reader, new ArchiveImagePreviewTestOwner(() => events.Add("cache"))]);
        var originalFailure = await Assert.ThrowsAsync<IOException>(() => owner.DisposeAsync().AsTask());
        var failure = new ModelSourceRetirementException("Archive source retirement remains unfinished.",
            owner, originalFailure, execution);

        Assert.Same(owner, failure.RetainedInputOwner);
        Assert.Same(cleanup, originalFailure);
        Assert.Equal(["reader"], events);
        var retainedCause = failure.InnerException;
        if (executionFailed)
            Assert.Collection(Assert.IsType<AggregateException>(retainedCause).InnerExceptions,
                value => Assert.Same(execution, value), value => Assert.Same(cleanup, value));
        else Assert.Same(cleanup, retainedCause);

        Assert.Same(cleanup, await Assert.ThrowsAsync<IOException>(() => failure.RetainedInputOwner.DisposeAsync().AsTask()));
        Assert.Equal(["reader", "reader"], events);
        await failure.RetainedInputOwner.DisposeAsync();
        await failure.RetainedInputOwner.DisposeAsync();

        Assert.Equal(["reader", "reader", "reader", "cache", "source"], events);
        Assert.Same(retainedCause, failure.InnerException);
        Assert.Equal(3, attempts);
    }
}
