// SPDX-License-Identifier: 0BSD
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises real companion reads whose stream cleanup fails independently of reading.</summary>
public sealed class AseModelReadCacheRetirementTests
{
    /// <summary>Failed companion cleanup stays owned across failed retries without replacing the primary outcome.</summary>
    /// <param name="failureKind">Whether reading succeeds, fails, or reports cancellation before cleanup fails.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("read")]
    [InlineData("cancel")]
    public async Task FailedCleanupRemainsReachableUntilSuccessfulRetry(string failureKind)
    {
        Exception? readFailure = failureKind switch
        {
            "none" => null,
            "read" => new InvalidDataException("companion read failed"),
            "cancel" => new OperationCanceledException("companion read canceled"),
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind))
        };
        await using var source = new FaultingSource(readFailure, 2);
        await using var cache = new AseModelReadCache();
        var item = source.Item;

        var actual = Record.Exception(() => cache.ReadImage(item, SceneImageOrigin.SourceReference,
            TestContext.Current.CancellationToken));

        Assert.Same(readFailure ?? source.Input.CleanupFailure, actual);
        Assert.Equal(1, source.Input.DisposeAttempts);
        Assert.False(source.Input.Disposed);
        Assert.False(source.Disposed);
        var retryFailure = await Assert.ThrowsAsync<IOException>(() => cache.DisposeAsync().AsTask());
        Assert.Same(source.Input.CleanupFailure, retryFailure);
        Assert.Equal(2, source.Input.DisposeAttempts);
        Assert.False(source.Input.Disposed);
        await cache.DisposeAsync();
        Assert.Equal(3, source.Input.DisposeAttempts);
        Assert.True(source.Input.Disposed);
        await cache.DisposeAsync();
        Assert.Equal(3, source.Input.DisposeAttempts);
        Assert.Throws<ObjectDisposedException>(() => cache.ReadImage(item, SceneImageOrigin.SourceReference,
            TestContext.Current.CancellationToken));
        Assert.Equal(1, source.OpenCount);
        Assert.False(source.Disposed);
    }

    /// <summary>A read failure with healthy cleanup closes once and does not leave an unnecessary retry owner.</summary>
    [Fact]
    public async Task ReadFailureWithHealthyCleanupRetainsOnlyTheOriginalFailure()
    {
        var readFailure = new InvalidDataException("original companion failure");
        await using var source = new FaultingSource(readFailure, 0);
        await using var cache = new AseModelReadCache();

        Assert.Same(readFailure, Assert.Throws<InvalidDataException>(() => cache.ReadImage(source.Item,
            SceneImageOrigin.SourceReference, TestContext.Current.CancellationToken)));

        Assert.True(source.Input.Disposed);
        Assert.Equal(1, source.Input.DisposeAttempts);
        await cache.DisposeAsync();
        Assert.Equal(1, source.Input.DisposeAttempts);
        Assert.False(source.Disposed);
    }

    /// <summary>A successful equal-valued cursor must not remove a different cursor still awaiting cleanup.</summary>
    [Fact]
    public async Task SuccessfulCleanupRemovesOnlyTheSameStreamInstance()
    {
        await using var pending = new FaultingSource(null, 1, "pending.png");
        await using var healthy = new FaultingSource(null, 0, "healthy.png");
        await using var cache = new AseModelReadCache();
        Assert.NotSame(pending.Input, healthy.Input);
        Assert.Equal(pending.Input, healthy.Input);

        Assert.Same(pending.Input.CleanupFailure, Assert.Throws<IOException>(() => cache.ReadImage(
            pending.Item, SceneImageOrigin.SourceReference, TestContext.Current.CancellationToken)));
        cache.ReadImage(healthy.Item, SceneImageOrigin.SourceReference, TestContext.Current.CancellationToken);

        Assert.False(pending.Input.Disposed);
        Assert.True(healthy.Input.Disposed);
        Assert.Equal(1, pending.Input.DisposeAttempts);
        Assert.Equal(1, healthy.Input.DisposeAttempts);
        await cache.DisposeAsync();
        Assert.True(pending.Input.Disposed);
        Assert.Equal(2, pending.Input.DisposeAttempts);
        Assert.Equal(1, healthy.Input.DisposeAttempts);
        await cache.DisposeAsync();
        Assert.Equal(2, pending.Input.DisposeAttempts);
        Assert.Equal(1, healthy.Input.DisposeAttempts);
        Assert.False(pending.Disposed);
        Assert.False(healthy.Disposed);
    }

    /// <summary>Provides one exact companion occurrence while leaving the source lifetime with the test.</summary>
    private sealed class FaultingSource : IAssetSource
    {
        /// <summary>Creates a fresh fault-injected cursor without sharing it with another operation.</summary>
        internal FaultingSource(Exception? readFailure, int disposalFailures, string path = "companion.png")
        {
            Input = new FaultingStream(readFailure, disposalFailures);
            Item = new ModelSourceItem(this, new AssetEntry(new AssetReference(Id, path), 3));
        }

        /// <inheritdoc />
        public string Id => "ase-cleanup-fixture";
        /// <inheritdoc />
        public string DisplayName => "ASE companion cleanup fixture";
        /// <inheritdoc />
        public StringComparer PathComparer => StringComparer.Ordinal;
        /// <summary>The original exact source occurrence.</summary>
        internal ModelSourceItem Item { get; }
        /// <summary>The independently observable cursor owned by the cache after opening.</summary>
        internal FaultingStream Input { get; }
        /// <summary>Counts actual opens so retirement cannot silently reopen or reread the source.</summary>
        internal int OpenCount { get; private set; }
        /// <summary>Tracks whether the cache improperly retires its borrowed source owner.</summary>
        internal bool Disposed { get; private set; }

        /// <inheritdoc />
        public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            await Task.CompletedTask;
            yield return Item.Entry;
        }

        /// <inheritdoc />
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(Item.Reference, reference);
            OpenCount++;
            return ValueTask.FromResult<Stream>(Input);
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Supplies real encoded bytes and independently injected read and cleanup failures.</summary>
    private sealed class FaultingStream(Exception? readFailure, int disposalFailures) : MemoryStream(new byte[] { 7, 8, 9 })
    {
        /// <summary>Makes distinct fixture cursors value-equal so ownership cannot accidentally depend on Equals.</summary>
        public override bool Equals(object? obj) => obj is FaultingStream;

        /// <summary>Preserves the equality/hash contract for the deliberately equal fixture cursors.</summary>
        public override int GetHashCode() => 0;

        /// <summary>The exact exception used for each failed cleanup attempt.</summary>
        internal IOException CleanupFailure { get; } = new("companion cleanup failed");
        /// <summary>Counts synchronous and asynchronous retirement attempts.</summary>
        internal int DisposeAttempts { get; private set; }
        /// <summary>Records successful underlying retirement rather than merely an attempted call.</summary>
        internal bool Disposed { get; private set; }

        /// <inheritdoc />
        public override int Read(Span<byte> buffer)
        {
            ThrowReadFailure();
            return base.Read(buffer);
        }

        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count)
        {
            ThrowReadFailure();
            return base.Read(buffer, offset, count);
        }

        /// <summary>Preserves the injected read or cancellation exception identity through the actual stream API.</summary>
        private void ThrowReadFailure()
        {
            if (readFailure is not null)
            {
                ExceptionDispatchInfo.Capture(readFailure).Throw();
            }
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeAttempts++;
                if (DisposeAttempts <= disposalFailures)
                {
                    throw CleanupFailure;
                }
                Disposed = true;
            }
            base.Dispose(disposing);
        }
    }
}
