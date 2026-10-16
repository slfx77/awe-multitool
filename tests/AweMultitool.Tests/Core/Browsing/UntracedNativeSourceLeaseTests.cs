using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises ordinary native lease retirement without opening a developer trace.</summary>
public sealed class UntracedNativeSourceLeaseTests
{
    /// <summary>A replaced source shares active cleanup and retains failed cleanup for an explicit retry.</summary>
    /// <param name="failRelease">Whether the actual source owner reports an asynchronous disposal failure.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacementRetainsSourceAndSharesUntracedRelease(bool failRelease)
    {
        var token = TestContext.Current.CancellationToken;
        var failure = failRelease ? new IOException("Controlled native source retirement failure.") : null;
        var source = new NativeLeaseTestSource(failure);
        var replacement = new NativeLeaseTestSource();
        replacement.CompleteRelease();
        await using var session = new BrowserSession();
        await session.ReplaceAsync(source, token);
        var lease = session.AcquireCurrent()!;
        var owner = new ObservedNativeSourceLease(lease);
        try
        {
            await session.ReplaceAsync(replacement, token);
            Assert.True(lease.Snapshot.CancellationToken.IsCancellationRequested);
            Assert.Equal(0, source.DisposalCalls);

            var firstRelease = owner.DisposeAsync();
            var first = firstRelease.AsTask();
            var secondRelease = owner.DisposeAsync();
            var second = secondRelease.AsTask();
            Assert.Same(first, second);
            Assert.False(first.IsCompleted);
            Assert.Equal(1, source.DisposalCalls);
            source.CompleteRelease();

            if (failure is null)
            {
                await first.WaitAsync(TimeSpan.FromSeconds(10), token);
                await second.WaitAsync(TimeSpan.FromSeconds(10), token);
            }
            else
            {
                var observed = await Assert.ThrowsAsync<IOException>(() => first.WaitAsync(TimeSpan.FromSeconds(10), token));
                Assert.Same(failure, observed);
                var repeated = await Assert.ThrowsAsync<IOException>(() => second.WaitAsync(TimeSpan.FromSeconds(10), token));
                Assert.Same(failure, repeated);
            }

            if (failure is null)
            {
                var repeatedRelease = owner.DisposeAsync();
                var repeatedTask = repeatedRelease.AsTask();
                Assert.Same(first, repeatedTask);
                Assert.Equal(1, source.DisposalCalls);
            }
            else
            {
                var retry = owner.DisposeAsync().AsTask();
                Assert.NotSame(first, retry);
                var repeated = await Assert.ThrowsAsync<IOException>(() => retry.WaitAsync(TimeSpan.FromSeconds(10), token));
                Assert.Same(failure, repeated);
                Assert.Equal(2, source.DisposalCalls);
            }
        }
        finally
        {
            source.CompleteRelease();
            try { await owner.DisposeAsync(); }
            catch (IOException exception) when (ReferenceEquals(exception, failure))
            {
                Assert.Same(failure, exception);
            }
        }
    }

    /// <summary>Releasing an untraced native owner leaves the current browsing session's separate reference intact.</summary>
    [Fact]
    public async Task NativeReleaseDoesNotRetireCurrentSession()
    {
        var token = TestContext.Current.CancellationToken;
        var source = new NativeLeaseTestSource();
        source.CompleteRelease();
        await using var session = new BrowserSession();
        await session.ReplaceAsync(source, token);
        var lease = session.AcquireCurrent()!;
        await using var owner = new ObservedNativeSourceLease(lease, trace: null);
        await owner.DisposeAsync();
        Assert.False(lease.Snapshot.CancellationToken.IsCancellationRequested);
        Assert.Equal(0, source.DisposalCalls);
        await session.DisposeAsync();
        Assert.True(lease.Snapshot.CancellationToken.IsCancellationRequested);
        Assert.Equal(1, source.DisposalCalls);
    }
}
